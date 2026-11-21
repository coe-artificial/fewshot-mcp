// <copyright file="LanguagePatternSource.cs" company="FewShot">
// Copyright (c) FewShot. All rights reserved.
// </copyright>

using System.Collections.Concurrent;
using FewShot.Core.Database;
using FewShot.Core.Models;
using FewShot.Core.Search;

namespace FewShot.Core.Routing;

/// <summary>
/// A pattern source that routes each query to a per-language SQLite database
/// named <c>{language}.db</c> inside a base directory (e.g. <c>python.db</c>,
/// table <c>python_patterns</c>). Databases are opened lazily and cached.
/// </summary>
public sealed class LanguagePatternSource : IPatternSource
{
    private readonly string _baseDirectory;

    // Coalesces concurrent opens so each language database is initialized at most once.
    private readonly ConcurrentDictionary<string, Task<PatternDb>> _databases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="LanguagePatternSource"/> class.
    /// </summary>
    /// <param name="baseDirectory">Directory containing the static per-language <c>{language}.db</c> files.</param>
    public LanguagePatternSource(string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        _baseDirectory = baseDirectory;
    }

    /// <inheritdoc/>
    public async ValueTask<PatternSearchResult> SearchAsync(
        IReadOnlyList<string> keywords,
        string? language = null,
        int limit = 10,
        CancellationToken ct = default)
    {
        string routed = LanguageRouter.Resolve(language, keywords);
        string dbPath = Path.Combine(_baseDirectory, LanguageRouter.DatabaseFile(routed));

        // A language whose database has not been ingested yet yields a clean no-match
        // rather than creating a stray empty file or throwing on a missing table.
        if (!File.Exists(dbPath))
        {
            return new PatternSearchResult([], routed, LanguageRouter.Label(routed));
        }

        PatternDb db;
        Task<PatternDb> openTask = _databases.GetOrAdd(routed, lang => OpenAsync(lang));
        try
        {
            db = await openTask.ConfigureAwait(false);
        }
        catch
        {
            // Never cache a failed open; drop the entry so a later call can retry.
            _databases.TryRemove(new KeyValuePair<string, Task<PatternDb>>(routed, openTask));
            throw;
        }

        IReadOnlyList<string> terms = LanguageRouter.SearchTerms(keywords);
        IReadOnlyList<PatternRecord> matches = terms.Count == 0
            ? []
            : await db.SearchKeywordsAsync(terms, limit, ct).ConfigureAwait(false);

        return new PatternSearchResult(matches, routed, LanguageRouter.Label(routed));
    }

    private async Task<PatternDb> OpenAsync(string language)
    {
        string dbPath = Path.Combine(_baseDirectory, LanguageRouter.DatabaseFile(language));
        var db = new PatternDb(dbPath, LanguageRouter.TableName(language));

        // File existence is guaranteed by the caller; this only materializes the FTS5
        // table if the database predates the expected table name.
        await db.InitializeAsync(overwrite: false).ConfigureAwait(false);
        return db;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        foreach (var task in _databases.Values)
        {
            if (task.Status != TaskStatus.RanToCompletion)
            {
                continue;
            }

            PatternDb db = await task.ConfigureAwait(false);
            await db.DisposeAsync().ConfigureAwait(false);
        }

        _databases.Clear();
    }
}
