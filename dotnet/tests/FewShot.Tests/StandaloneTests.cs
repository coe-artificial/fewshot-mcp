namespace FewShot.Tests;

using Xunit;
using FewShot.Core.Database;
using FewShot.Core.Models;
using FewShot.Standalone;
using Microsoft.Data.Sqlite;

public sealed class StandaloneTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _tableName = "standalone_test_patterns";

    public StandaloneTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"standalone_test_{Guid.NewGuid():N}.db");
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }

    [Fact]
    public void TryParse_PositionalKeywords_Succeeds()
    {
        string[] args = ["span", "trytohexstring", "net10"];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out bool isHelp);

        Assert.True(ok);
        Assert.False(isHelp);
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.Equal(3, options.Keywords.Count);
        Assert.Equal("span", options.Keywords[0]);
        Assert.Equal("trytohexstring", options.Keywords[1]);
        Assert.Equal("net10", options.Keywords[2]);
        Assert.Equal(StandaloneOptions.DefaultLimit, options.Limit);
    }

    [Fact]
    public void TryParse_ExplicitKeywordsFlag_Succeeds()
    {
        string[] args = ["-k", "frozen", "dictionary", "-l", "4"];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out bool isHelp);

        Assert.True(ok);
        Assert.False(isHelp);
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.Equal(2, options.Keywords.Count);
        Assert.Equal("frozen", options.Keywords[0]);
        Assert.Equal("dictionary", options.Keywords[1]);
        Assert.Equal(4, options.Limit);
    }

    [Fact]
    public void TryParse_KeywordsWithCommasAndQuotes_SplitsCorrectly()
    {
        string[] args = ["--keywords=span, trytohexstring; net10"];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out bool isHelp);

        Assert.True(ok);
        Assert.NotNull(options);
        Assert.Equal(3, options.Keywords.Count);
        Assert.Contains("span", options.Keywords);
        Assert.Contains("trytohexstring", options.Keywords);
        Assert.Contains("net10", options.Keywords);
    }

    [Fact]
    public void TryParse_CustomDbAndTableAndLimit_ParsesCorrectly()
    {
        string[] args = ["--db-path", "./custom.db", "--table-name", "custom_table", "--limit", "15", "async", "await"];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out bool isHelp);

        Assert.True(ok);
        Assert.NotNull(options);
        Assert.Equal("./custom.db", options.DbPath);
        Assert.Equal("custom_table", options.TableName);
        Assert.Equal(15, options.Limit);
        Assert.Equal(2, options.Keywords.Count);
    }

    [Fact]
    public void TryParse_JsonPayloadWithLanguage_SelectsKnowledgeBase()
    {
        string[] args = ["--json", """{"keywords":["asyncio","await"],"language":"python"}"""];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out _);

        Assert.True(ok);
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.Equal("python", options.Language);
        Assert.Equal("python_patterns", options.TableName);
        Assert.Equal("python.db", Path.GetFileName(options.DbPath));
        Assert.Equal(new[] { "asyncio", "await" }, options.Keywords);
    }

    [Fact]
    public void TryParse_JsonPayloadWithParamsEnvelope_IsUnwrapped()
    {
        string[] args = ["--json", """{"name":"get_dotnet_patterns","arguments":{"keywords":["signals"],"language":"typescript"}}"""];
        bool ok = StandaloneOptions.TryParse(args, out var options, out _, out _);

        Assert.True(ok);
        Assert.NotNull(options);
        Assert.Equal("typescript", options.Language);
        Assert.Equal("typescript_patterns", options.TableName);
        Assert.Equal(new[] { "signals" }, options.Keywords);
    }

    [Fact]
    public void TryParse_JsonPayloadWithoutLanguage_UsesKeywordToken()
    {
        string[] args = ["--json", """{"keywords":["python","asyncio"]}"""];
        bool ok = StandaloneOptions.TryParse(args, out var options, out _, out _);

        Assert.True(ok);
        Assert.NotNull(options);
        Assert.Null(options.Language);
        Assert.Equal("python_patterns", options.TableName);
    }

    [Fact]
    public void TryParse_JsonPayloadUnrecognizedLanguage_FallsBackToKeywordToken()
    {
        string[] args = ["--json", """{"keywords":["rust","trait"],"language":"java"}"""];
        bool ok = StandaloneOptions.TryParse(args, out var options, out _, out _);

        Assert.True(ok);
        Assert.NotNull(options);
        Assert.Equal("java", options.Language);
        Assert.Equal("rust_patterns", options.TableName);
    }

    [Fact]
    public void TryParse_JsonPayloadMergedWithCliKeywords()
    {
        string[] args = ["span", "-k", "hex", "--json", """{"keywords":["utf8"],"language":"dotnet"}"""];
        bool ok = StandaloneOptions.TryParse(args, out var options, out _, out _);

        Assert.True(ok);
        Assert.NotNull(options);
        Assert.Equal("dotnet", options.Language);
        Assert.Equal(new[] { "span", "hex", "utf8" }, options.Keywords);
    }

    [Fact]
    public void TryParse_JsonPayloadInvalidJson_ReturnsFalseWithError()
    {
        string[] args = ["--json", """{"keywords": [}"""];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out _);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Contains("Invalid --json payload", error);
    }

    [Fact]
    public void TryParse_JsonPayloadNonStringKeywords_ReturnsFalseWithError()
    {
        string[] args = ["--json", """{"keywords": 5}"""];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out _);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Contains("'keywords' must be an array of strings or a string", error);
    }

    [Fact]
    public void TryParse_HelpFlag_Identified()
    {
        string[] args = ["--help"];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out bool isHelp);

        Assert.False(ok);
        Assert.True(isHelp);
        Assert.Null(options);
        Assert.NotNull(error);
    }

    [Fact]
    public void TryParse_MissingKeywords_ReturnsFalseWithError()
    {
        string[] args = ["--db-path", "./test.db"];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out bool isHelp);

        Assert.False(ok);
        Assert.False(isHelp);
        Assert.Null(options);
        Assert.Equal("No search keywords provided.", error);
    }

    [Fact]
    public void TryParse_InvalidLimit_ReturnsFalseWithError()
    {
        string[] args = ["-l", "not-a-number", "keyword"];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out bool isHelp);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Contains("positive integer limit", error);
    }

    [Fact]
    public void TryParse_UnrecognizedOption_ReturnsFalseWithError()
    {
        string[] args = ["--invalid-flag", "keyword"];
        bool ok = StandaloneOptions.TryParse(args, out var options, out var error, out bool isHelp);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Contains("Unrecognized option", error);
    }

    [Fact]
    public async Task RunAsync_ValidQuery_WritesMatchesToOutput()
    {
        await using (var db = new PatternDb(_dbPath, _tableName))
        {
            await db.InitializeAsync(overwrite: true);
            var records = new[]
            {
                new PatternRecord("span trytohexstring utf8", "Output for span hex pattern."),
                new PatternRecord("linq query filter", "Output for linq pattern.")
            };
            await db.BulkInsertAsync(ToAsyncEnumerable(records));
        }

        var options = new StandaloneOptions(
            Keywords: ["span", "trytohexstring"],
            DbPath: _dbPath,
            TableName: _tableName,
            Limit: 5);

        using var sw = new StringWriter();
        await StandaloneQueryRunner.RunAsync(options, sw);
        string output = sw.ToString();

        Assert.Contains("## Reference Pattern [Match 1]", output);
        Assert.Contains("Output for span hex pattern.", output);
        Assert.DoesNotContain("Output for linq pattern.", output);
    }

    [Fact]
    public async Task RunAsync_ExplicitLanguage_ReadsThatLanguageDatabase()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"manual_lang_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string pythonDbPath = Path.Combine(dir, "python.db");

        await using (var db = new PatternDb(pythonDbPath, "python_patterns"))
        {
            await db.InitializeAsync(overwrite: true);
            await db.BulkInsertAsync(ToAsyncEnumerable(new[] { new PatternRecord("asyncio await", "PYTHON-ASYNC-OUTPUT") }));
        }

        try
        {
            // No language token in the keywords: only the explicit language selects the python table.
            var options = new StandaloneOptions(
                Keywords: ["asyncio", "await"],
                Language: "python",
                DbPath: pythonDbPath,
                TableName: "python_patterns",
                Limit: 5);

            using var sw = new StringWriter();
            await StandaloneQueryRunner.RunAsync(options, sw);

            Assert.Contains("PYTHON-ASYNC-OUTPUT", sw.ToString());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                    break;
                }
                catch (IOException)
                {
                    await Task.Delay(50);
                }
            }
        }
    }

    private static async IAsyncEnumerable<T> ToAsyncEnumerable<T>(IEnumerable<T> items)
    {
        foreach (var item in items)
        {
            yield return item;
        }
        await Task.CompletedTask;
    }
}
