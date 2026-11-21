// <copyright file="PatternDb.cs" company="FewShot">
// Copyright (c) FewShot. All rights reserved.
// </copyright>

using System.Data;
using System.Text.RegularExpressions;
using FewShot.Core.Models;
using Microsoft.Data.Sqlite;

namespace FewShot.Core.Database;

/// <summary>
/// Provides SQLite FTS5 database management and full-text search capabilities for .NET 10 patterns.
/// </summary>
public sealed class PatternDb : IAsyncDisposable, IDisposable
{
    private static readonly Regex SafeTableNameRegex = new("^[A-Za-z0-9_]+$", RegexOptions.Compiled);
    private static readonly Regex WordTokenRegex = new(@"[\w]+", RegexOptions.Compiled);

    private static readonly Regex TemplateVariantRegex = new(
        @"\b(?:case|scenario|variant)\s*[-_]?\s*\d+\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SurfaceDomainRegex = new(
        @"\b(?:orders|documents|telemetry|profiles|inbox|payments|reports|settings|search|devices)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ViewModelNumberRegex = new(
        @"ViewModel\d+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CaseNumberRegex = new(
        @"Case\d+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private readonly string _connectionString;
    private readonly string _tableName;
    private readonly string _dbPath;
    private SqliteConnection? _connection;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PatternDb"/> class.
    /// </summary>
    /// <param name="dbPath">File path to SQLite database.</param>
    /// <param name="tableName">Table name for FTS5 virtual table (defaults to "dotnet_patterns").</param>
    public PatternDb(string dbPath, string tableName = "dotnet_patterns")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);

        if (!SafeTableNameRegex.IsMatch(tableName))
        {
            throw new ArgumentException($"Invalid table name '{tableName}'. Only alphanumeric characters and underscores are allowed.", nameof(tableName));
        }

        _dbPath = dbPath;
        _tableName = tableName;

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true
        };

        _connectionString = builder.ConnectionString;
    }

    /// <summary>
    /// Gets the target database table name.
    /// </summary>
    public string TableName => _tableName;

    /// <summary>
    /// Gets the database file path.
    /// </summary>
    public string DbPath => _dbPath;

    /// <summary>
    /// Initializes the database and FTS5 virtual table.
    /// </summary>
    /// <param name="overwrite">If true, drops the existing table before recreation.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task InitializeAsync(bool overwrite = false, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var directory = Path.GetDirectoryName(_dbPath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var conn = await GetOpenConnectionAsync(ct).ConfigureAwait(false);

        await using var cmd = conn.CreateCommand();

        if (overwrite)
        {
            cmd.CommandText = $"DROP TABLE IF EXISTS \"{_tableName}\";";
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        cmd.CommandText = $"CREATE VIRTUAL TABLE IF NOT EXISTS \"{_tableName}\" USING fts5(keywords, output, tokenize='porter');";
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Bulk inserts records using a single transaction for maximum performance.
    /// </summary>
    /// <param name="records">Stream of pattern records to insert.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Total number of inserted rows.</returns>
    public async Task<int> BulkInsertAsync(IAsyncEnumerable<PatternRecord> records, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(records);
        ThrowIfDisposed();

        var conn = await GetOpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

        await using var insertCmd = conn.CreateCommand();
        insertCmd.Transaction = tx;
        insertCmd.CommandText = $"INSERT INTO \"{_tableName}\"(keywords, output) VALUES ($k, $o);";

        var kParam = insertCmd.CreateParameter();
        kParam.ParameterName = "$k";
        insertCmd.Parameters.Add(kParam);

        var oParam = insertCmd.CreateParameter();
        oParam.ParameterName = "$o";
        insertCmd.Parameters.Add(oParam);

        int count = 0;
        try
        {
            await foreach (var record in records.WithCancellation(ct).ConfigureAwait(false))
            {
                kParam.Value = record.Keywords;
                oParam.Value = record.Output;
                await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                count++;
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return count;
        }
        catch
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Performs an optimal multi-tiered, dual-column FTS5 search with BM25 column weighting and template deduplication.
    /// </summary>
    /// <param name="keywords">The search terms.</param>
    /// <param name="limit">Maximum number of results to return.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>List of matching pattern records ordered by BM25 rank and deduplicated by template.</returns>
    public async Task<IReadOnlyList<PatternRecord>> SearchKeywordsAsync(
        IReadOnlyList<string> keywords,
        int limit = 8,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (keywords is null || keywords.Count == 0 || limit <= 0)
        {
            return [];
        }

        var conn = await GetOpenConnectionAsync(ct).ConfigureAwait(false);

        var results = new List<PatternRecord>();
        var seenSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Tier 1: Try high-precision AND query on distinctive content terms
        var tier1Query = FewShot.Core.Search.QueryFormatter.BuildTier1AndQuery(keywords);
        if (!string.IsNullOrWhiteSpace(tier1Query))
        {
            try
            {
                var tier1Hits = await ExecuteSearchInternalAsync(conn, tier1Query, limit * 3, ct).ConfigureAwait(false);
                foreach (var hit in tier1Hits)
                {
                    var sig = NormalizeTemplateSignature(hit.Output);
                    if (seenSignatures.Add(sig))
                    {
                        results.Add(hit);
                        if (results.Count >= limit)
                        {
                            return results;
                        }
                    }
                }
            }
            catch (SqliteException ex) when (IsFtsSyntaxError(ex))
            {
                // Fall through to Tier 2 on syntax issues
            }
        }

        // Tier 2: Weighted OR query across both columns (keywords 10x, output 1x)
        var tier2Query = FewShot.Core.Search.QueryFormatter.BuildFts5Query(keywords);
        if (!string.IsNullOrWhiteSpace(tier2Query))
        {
            try
            {
                var tier2Hits = await ExecuteSearchInternalAsync(conn, tier2Query, limit * 4, ct).ConfigureAwait(false);
                foreach (var hit in tier2Hits)
                {
                    var sig = NormalizeTemplateSignature(hit.Output);
                    if (seenSignatures.Add(sig))
                    {
                        results.Add(hit);
                        if (results.Count >= limit)
                        {
                            break;
                        }
                    }
                }
            }
            catch (SqliteException ex) when (IsFtsSyntaxError(ex))
            {
                var fallbackQuery = BuildFallbackQuery(tier2Query);
                if (!string.IsNullOrWhiteSpace(fallbackQuery))
                {
                    try
                    {
                        var fallbackHits = await ExecuteSearchInternalAsync(conn, fallbackQuery, limit * 4, ct).ConfigureAwait(false);
                        foreach (var hit in fallbackHits)
                        {
                            var sig = NormalizeTemplateSignature(hit.Output);
                            if (seenSignatures.Add(sig))
                            {
                                results.Add(hit);
                                if (results.Count >= limit)
                                {
                                    break;
                                }
                            }
                        }
                    }
                    catch (SqliteException)
                    {
                        // Ignore
                    }
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Performs an FTS5 BM25 ranked full-text search against the pattern database.
    /// </summary>
    /// <param name="ftsQuery">The FTS5 query string.</param>
    /// <param name="limit">Maximum number of results to return.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>List of matching pattern records ordered by BM25 rank.</returns>
    public async Task<IReadOnlyList<PatternRecord>> SearchAsync(string ftsQuery, int limit = 10, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (string.IsNullOrWhiteSpace(ftsQuery) || limit <= 0)
        {
            return [];
        }

        var conn = await GetOpenConnectionAsync(ct).ConfigureAwait(false);

        try
        {
            var rawHits = await ExecuteSearchInternalAsync(conn, ftsQuery, Math.Max(limit * 3, 20), ct).ConfigureAwait(false);
            var deduplicated = new List<PatternRecord>(limit);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var hit in rawHits)
            {
                var sig = NormalizeTemplateSignature(hit.Output);
                if (seen.Add(sig))
                {
                    deduplicated.Add(hit);
                    if (deduplicated.Count >= limit)
                    {
                        break;
                    }
                }
            }
            return deduplicated;
        }
        catch (SqliteException ex) when (IsFtsSyntaxError(ex))
        {
            var fallbackQuery = BuildFallbackQuery(ftsQuery);
            if (string.IsNullOrWhiteSpace(fallbackQuery))
            {
                return [];
            }

            try
            {
                var rawHits = await ExecuteSearchInternalAsync(conn, fallbackQuery, Math.Max(limit * 3, 20), ct).ConfigureAwait(false);
                var deduplicated = new List<PatternRecord>(limit);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var hit in rawHits)
                {
                    var sig = NormalizeTemplateSignature(hit.Output);
                    if (seen.Add(sig))
                    {
                        deduplicated.Add(hit);
                        if (deduplicated.Count >= limit)
                        {
                            break;
                        }
                    }
                }
                return deduplicated;
            }
            catch (SqliteException)
            {
                return [];
            }
        }
    }

    private async Task<IReadOnlyList<PatternRecord>> ExecuteSearchInternalAsync(
        SqliteConnection conn,
        string query,
        int limit,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT keywords, output
            FROM "{_tableName}"
            WHERE "{_tableName}" MATCH $query
            ORDER BY bm25("{_tableName}", 10.0, 1.0)
            LIMIT {limit};
            """;

        var param = cmd.CreateParameter();
        param.ParameterName = "$query";
        param.Value = query;
        cmd.Parameters.Add(param);

        var results = new List<PatternRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var keywords = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            var output = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            results.Add(new PatternRecord(keywords, output));
        }

        return results;
    }

    /// <summary>
    /// Normalizes output text into a template signature to detect and deduplicate synthetic template clones.
    /// </summary>
    public static string NormalizeTemplateSignature(string output)
    {
        if (string.IsNullOrWhiteSpace(output) || output.Length < 60)
        {
            return output ?? string.Empty;
        }

        var firstLine = output.AsSpan();
        int newlineIdx = output.IndexOf('\n');
        if (newlineIdx >= 0)
        {
            firstLine = firstLine[..newlineIdx];
        }

        string text = firstLine.Trim().ToString();
        text = TemplateVariantRegex.Replace(text, "*");
        text = SurfaceDomainRegex.Replace(text, "*");
        text = ViewModelNumberRegex.Replace(text, "ViewModel");
        text = CaseNumberRegex.Replace(text, "Case");

        return text.Length > 100 ? text[..100].ToLowerInvariant() : text.ToLowerInvariant();
    }

    private static bool IsFtsSyntaxError(SqliteException ex)
    {
        return ex.SqliteErrorCode == 1 ||
               ex.Message.Contains("syntax error", StringComparison.OrdinalIgnoreCase) ||
               ex.Message.Contains("fts5", StringComparison.OrdinalIgnoreCase) ||
               ex.Message.Contains("parse error", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildFallbackQuery(string rawQuery)
    {
        var matches = WordTokenRegex.Matches(rawQuery);
        if (matches.Count == 0)
        {
            return string.Empty;
        }

        var tokens = new List<string>(matches.Count);
        foreach (Match match in matches)
        {
            var val = match.Value.Trim();
            if (val.Length > 0)
            {
                tokens.Add($"\"{val.Replace("\"", "\"\"")}\"");
            }
        }

        return string.Join(" OR ", tokens);
    }

    private async Task<SqliteConnection> GetOpenConnectionAsync(CancellationToken ct)
    {
        if (_connection is { State: ConnectionState.Open })
        {
            return _connection;
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }

        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);

        await using (var pragmaCmd = conn.CreateCommand())
        {
            pragmaCmd.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                PRAGMA temp_store = MEMORY;
                PRAGMA cache_size = -64000;
                """;
            await pragmaCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        _connection = conn;
        return _connection;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_connection is not null)
        {
            _connection.Dispose();
            _connection = null;
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }
    }
}
