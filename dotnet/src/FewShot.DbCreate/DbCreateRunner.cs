// <copyright file="DbCreateRunner.cs" company="FewShot">
// Copyright (c) FewShot. All rights reserved.
// </copyright>

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using FewShot.Core.Database;
using FewShot.Core.Models;

namespace FewShot.DbCreate;

/// <summary>
/// Streams JSONL pattern definitions, parses records, and bulk-inserts them into SQLite FTS5 database.
/// </summary>
public static class DbCreateRunner
{
    /// <summary>
    /// Creates an SQLite FTS5 table from a JSONL input file.
    /// </summary>
    /// <param name="inputFile">Path to the raw JSONL input file.</param>
    /// <param name="dbPath">Path to the target SQLite database file.</param>
    /// <param name="tableName">Target FTS5 virtual table name (defaults to "dotnet_patterns").</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The number of rows successfully inserted.</returns>
    /// <exception cref="FileNotFoundException">Thrown when <paramref name="inputFile"/> does not exist.</exception>
    public static async Task<int> RunAsync(
        string inputFile,
        string dbPath,
        string tableName = "dotnet_patterns",
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(dbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);

        if (!File.Exists(inputFile))
        {
            throw new FileNotFoundException($"Input file not found: {inputFile}", inputFile);
        }

        var dbDir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dbDir) && !Directory.Exists(dbDir))
        {
            Directory.CreateDirectory(dbDir);
        }

        await using var db = new PatternDb(dbPath, tableName);
        await db.InitializeAsync(overwrite: true, ct).ConfigureAwait(false);

        var counter = new ParseCounter();
        var records = StreamRecordsAsync(inputFile, counter, ct);

        int insertedCount = await db.BulkInsertAsync(records, ct).ConfigureAwait(false);

        Console.Error.WriteLine($"Parsed {counter.ParsedCount} records from {inputFile}");
        Console.Error.WriteLine($"Wrote {insertedCount} rows to table '{tableName}' at {dbPath} (FTS5 index on keywords)");

        return insertedCount;
    }

    private static async IAsyncEnumerable<PatternRecord> StreamRecordsAsync(
        string inputFile,
        ParseCounter counter,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var stream = File.OpenRead(inputFile);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        int lineNo = 0;
        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } rawLine)
        {
            lineNo++;
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(line);
            }
            catch (JsonException ex)
            {
                Console.Error.WriteLine($"Skipping malformed line {lineNo}: {ex.Message}");
                continue;
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("keywords", out var kwElem) || kwElem.ValueKind != JsonValueKind.String ||
                    !root.TryGetProperty("output", out var outElem) || outElem.ValueKind != JsonValueKind.String)
                {
                    Console.Error.WriteLine($"Skipping line {lineNo}: missing string `keywords`/`output`");
                    continue;
                }

                var keywords = kwElem.GetString()!;
                var output = outElem.GetString()!;

                counter.ParsedCount++;
                yield return new PatternRecord(keywords.Replace(",", " "), output);
            }
        }
    }

    private sealed class ParseCounter
    {
        public int ParsedCount;
    }
}
