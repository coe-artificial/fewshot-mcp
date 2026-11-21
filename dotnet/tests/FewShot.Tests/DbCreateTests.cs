using FewShot.Core.Database;
using FewShot.DbCreate;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FewShot.Tests;

public sealed class DbCreateTests : IAsyncDisposable
{
    private readonly string _tempDirectory;
    private readonly string _jsonlPath;
    private readonly string _dbPath;
    private readonly string _tableName = "dotnet_patterns";

    public DbCreateTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"dbcreate_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDirectory);
        _jsonlPath = Path.Combine(_tempDirectory, "sample_patterns.jsonl");
        _dbPath = Path.Combine(_tempDirectory, "test_created.db");
    }

    public async ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (Directory.Exists(_tempDirectory))
                {
                    Directory.Delete(_tempDirectory, recursive: true);
                }
                break;
            }
            catch (IOException)
            {
                await Task.Delay(50);
            }
        }
    }

    [Fact]
    public async Task RunAsync_ValidJsonl_CreatesTableInsertsRecordsAndStripsCommas()
    {
        var sampleLines = new[]
        {
            """{"keywords": "trytohexstring, span, net10", "output": "Use Convert.TryToHexString for zero allocation hex output."}""",
            """{"keywords": "valuetask, async, performance", "output": "Use ValueTask<T> for high throughput hot paths."}""",
            """{"keywords": "binary16, ieee754, half", "output": "Use Half for 16-bit floating point storage."}"""
        };

        await File.WriteAllLinesAsync(_jsonlPath, sampleLines);

        int inserted = await DbCreateRunner.RunAsync(_jsonlPath, _dbPath, _tableName);
        Assert.Equal(3, inserted);

        // Verify database and FTS5 search
        await using var db = new PatternDb(_dbPath, _tableName);

        // Test that comma-stripped keywords match individual search terms
        var spanResults = await db.SearchAsync("trytohexstring");
        Assert.Single(spanResults);
        Assert.Contains("Convert.TryToHexString", spanResults[0].Output);
        // Verify keywords do not contain commas
        Assert.DoesNotContain(",", spanResults[0].Keywords);

        var valueTaskResults = await db.SearchAsync("valuetask");
        Assert.Single(valueTaskResults);
        Assert.Contains("ValueTask<T>", valueTaskResults[0].Output);
    }

    [Fact]
    public async Task RunAsync_SkipsMalformedOrEmptyLines_GracefullyInsertsValidRows()
    {
        var lines = new[]
        {
            "", // empty line
            """{"invalid_json": true}""", // missing required keywords/output properties
            """{"keywords": "aes, cryptography", "output": "Use Aes.Create()"}""",
            "not a json line", // malformed line
            """{"keywords": "channels, threading", "output": "Use Channel.CreateUnbounded<T>()"}"""
        };

        await File.WriteAllLinesAsync(_jsonlPath, lines);

        int inserted = await DbCreateRunner.RunAsync(_jsonlPath, _dbPath, _tableName);
        Assert.Equal(2, inserted);

        await using var db = new PatternDb(_dbPath, _tableName);
        var aesResult = await db.SearchAsync("cryptography");
        Assert.Single(aesResult);

        var channelResult = await db.SearchAsync("channels");
        Assert.Single(channelResult);
    }

    [Fact]
    public async Task RunAsync_NonExistentInputFile_ThrowsFileNotFoundException()
    {
        string nonExistent = Path.Combine(_tempDirectory, "non_existent.jsonl");

        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            DbCreateRunner.RunAsync(nonExistent, _dbPath, _tableName));
    }
}
