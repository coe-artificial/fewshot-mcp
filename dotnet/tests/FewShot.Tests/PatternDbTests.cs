using FewShot.Core.Database;
using FewShot.Core.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FewShot.Tests;

public sealed class PatternDbTests : IAsyncDisposable
{
    private readonly string _dbPath;
    private readonly string _tableName = "test_patterns";

    public PatternDbTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"test_patterns_{Guid.NewGuid():N}.db");
    }

    public async ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (File.Exists(_dbPath))
                {
                    File.Delete(_dbPath);
                }
                break;
            }
            catch (IOException)
            {
                await Task.Delay(50);
            }
        }
    }

    private static async IAsyncEnumerable<PatternRecord> ToAsyncEnumerable(IEnumerable<PatternRecord> items)
    {
        foreach (var item in items)
        {
            yield return item;
        }
        await Task.CompletedTask;
    }

    [Fact]
    public async Task InitializeAsync_CreatesVirtualFts5Table()
    {
        await using var db = new PatternDb(_dbPath, _tableName);
        await db.InitializeAsync();

        // Check if table can be queried without error
        var results = await db.SearchAsync("test");
        Assert.NotNull(results);
        Assert.Empty(results);
    }

    [Fact]
    public async Task InitializeAsync_WithOverwrite_RecreatesEmptyTable()
    {
        await using (var db = new PatternDb(_dbPath, _tableName))
        {
            await db.InitializeAsync();
            var items = new[] { new PatternRecord("initial term", "Initial Output") };
            await db.BulkInsertAsync(ToAsyncEnumerable(items));

            var beforeOverwrite = await db.SearchAsync("initial");
            Assert.Single(beforeOverwrite);
        }

        await using (var db = new PatternDb(_dbPath, _tableName))
        {
            await db.InitializeAsync(overwrite: true);
            var afterOverwrite = await db.SearchAsync("initial");
            Assert.Empty(afterOverwrite);
        }
    }

    [Fact]
    public async Task BulkInsertAsync_InsertsRecordsAndReturnsAccurateCount()
    {
        await using var db = new PatternDb(_dbPath, _tableName);
        await db.InitializeAsync(overwrite: true);

        var sampleRecords = new List<PatternRecord>
        {
            new("span memory", "Pattern 1"),
            new("utf8 json", "Pattern 2"),
            new("threading channel", "Pattern 3")
        };

        int count = await db.BulkInsertAsync(ToAsyncEnumerable(sampleRecords));
        Assert.Equal(3, count);

        var results = await db.SearchAsync("span");
        Assert.Single(results);
        Assert.Equal("Pattern 1", results[0].Output);
    }

    [Fact]
    public async Task SearchAsync_EmptyOrWhitespaceQuery_ReturnsEmptyList()
    {
        await using var db = new PatternDb(_dbPath, _tableName);
        await db.InitializeAsync(overwrite: true);

        Assert.Empty(await db.SearchAsync(string.Empty));
        Assert.Empty(await db.SearchAsync("   "));
        Assert.Empty(await db.SearchAsync("test", limit: 0));
    }

    [Fact]
    public async Task SearchAsync_RespectsResultLimit()
    {
        await using var db = new PatternDb(_dbPath, _tableName);
        await db.InitializeAsync(overwrite: true);

        var records = Enumerable.Range(1, 10)
            .Select(i => new PatternRecord($"commonkey item{i}", $"Output {i}"))
            .ToList();

        await db.BulkInsertAsync(ToAsyncEnumerable(records));

        var results = await db.SearchAsync("commonkey", limit: 3);
        Assert.Equal(3, results.Count);
    }

    [Fact]
    public async Task SearchAsync_BM25Ranking_DocumentMatchingMoreTermsRanksHigher()
    {
        await using var db = new PatternDb(_dbPath, _tableName);
        await db.InitializeAsync(overwrite: true);

        var records = new List<PatternRecord>
        {
            new("span", "Document matching single term"),
            new("span utf8 net10 zero allocation memory", "Document matching multiple terms")
        };

        await db.BulkInsertAsync(ToAsyncEnumerable(records));

        // Query matching multiple terms
        string query = "\"span\" OR \"utf8\" OR \"net10\"";
        var results = await db.SearchAsync(query);

        Assert.True(results.Count >= 2);
        // The document with more matching terms should rank first (BM25)
        Assert.Equal("Document matching multiple terms", results[0].Output);
        Assert.Equal("Document matching single term", results[1].Output);
    }

    [Fact]
    public async Task SearchAsync_PorterStemming_MatchesInflectedWordForms()
    {
        await using var db = new PatternDb(_dbPath, _tableName);
        await db.InitializeAsync(overwrite: true);

        var records = new List<PatternRecord>
        {
            new("convert string to hex", "Convert Pattern")
        };

        await db.BulkInsertAsync(ToAsyncEnumerable(records));

        // Searching for inflected form 'converting' should match 'convert' via Porter stemmer
        var results = await db.SearchAsync("converting");
        Assert.Single(results);
        Assert.Equal("Convert Pattern", results[0].Output);
    }

    [Fact]
    public async Task SearchAsync_MalformedSyntaxQuery_FallsBackGracefullyWithoutThrowing()
    {
        await using var db = new PatternDb(_dbPath, _tableName);
        await db.InitializeAsync(overwrite: true);

        var records = new List<PatternRecord>
        {
            new("resilience retry backoff", "Resilience Pattern")
        };

        await db.BulkInsertAsync(ToAsyncEnumerable(records));

        // Malformed syntax: unclosed quotes or invalid FTS5 syntax
        var results = await db.SearchAsync("\"resilience retry*");
        Assert.NotNull(results);
        Assert.NotEmpty(results);
        Assert.Equal("Resilience Pattern", results[0].Output);
    }

    [Fact]
    public async Task SearchKeywordsAsync_MatchesTermsInOutputColumnEvenWhenAbsentFromKeywords()
    {
        await using var db = new PatternDb(_dbPath, _tableName);
        await db.InitializeAsync(overwrite: true);

        var records = new List<PatternRecord>
        {
            new("mvvm binding viewmodel", "This sample demonstrates CommunityToolkit.Mvvm RelayCommand with CanExecute in a production UI.")
        };

        await db.BulkInsertAsync(ToAsyncEnumerable(records));

        // CommunityToolkit is only in 'output', not 'keywords'
        var results = await db.SearchKeywordsAsync(["CommunityToolkit.Mvvm", "RelayCommand"]);
        Assert.Single(results);
        Assert.Contains("CommunityToolkit.Mvvm", results[0].Output);
    }

    [Fact]
    public async Task SearchKeywordsAsync_DeduplicatesSyntheticClones()
    {
        await using var db = new PatternDb(_dbPath, _tableName);
        await db.InitializeAsync(overwrite: true);

        var records = new List<PatternRecord>
        {
            new("commands relaycommand winui mvvm", "The orders surface uses commands scenario 2 to enforce a concrete WinUI invariant. CanExecute is derived from busy state."),
            new("commands relaycommand winui mvvm", "The documents surface uses commands scenario 2 to enforce a concrete WinUI invariant. CanExecute is derived from busy state."),
            new("commands relaycommand winui mvvm", "The telemetry surface uses commands scenario 2 to enforce a concrete WinUI invariant. CanExecute is derived from busy state."),
            new("mvvm observableobject winui", "An ObservableObject provides INotifyPropertyChanged code generation with zero boilerplate.")
        };

        await db.BulkInsertAsync(ToAsyncEnumerable(records));

        var results = await db.SearchKeywordsAsync(["RelayCommand", "WinUI"]);
        // Should collapse the 3 'scenario 2' clone variants into 1, yielding 2 distinct patterns
        Assert.Equal(2, results.Count);
    }
}
