// <copyright file="SinglePatternSource.cs" company="FewShot">
// Copyright (c) FewShot. All rights reserved.
// </copyright>

using FewShot.Core.Database;
using FewShot.Core.Models;
using FewShot.Core.Search;

namespace FewShot.Core.Routing;

/// <summary>
/// A pattern source backed by exactly one database, always labeled as the default
/// (dotnet) language. Used by the single-database server mode and by tests that seed
/// a single <see cref="PatternDb"/> directly.
/// </summary>
public sealed class SinglePatternSource : IPatternSource
{
    private readonly PatternDb _db;
    private readonly bool _ownsDb;

    /// <summary>
    /// Initializes a new instance of the <see cref="SinglePatternSource"/> class.
    /// </summary>
    /// <param name="db">The database to search.</param>
    /// <param name="ownsDb">When <c>true</c>, this source disposes <paramref name="db"/>.</param>
    public SinglePatternSource(PatternDb db, bool ownsDb = false)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _ownsDb = ownsDb;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A single-database source always serves <see cref="LanguageRouter.DefaultLanguage"/>; the
    /// <paramref name="language"/> argument cannot change which database is queried.
    /// </remarks>
    public async ValueTask<PatternSearchResult> SearchAsync(
        IReadOnlyList<string> keywords,
        string? language = null,
        int limit = 10,
        CancellationToken ct = default)
    {
        IReadOnlyList<string> terms = LanguageRouter.SearchTerms(keywords);
        IReadOnlyList<PatternRecord> matches = terms.Count == 0
            ? []
            : await _db.SearchKeywordsAsync(terms, limit, ct).ConfigureAwait(false);

        return new PatternSearchResult(
            matches,
            LanguageRouter.DefaultLanguage,
            LanguageRouter.Label(LanguageRouter.DefaultLanguage));
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_ownsDb)
        {
            await _db.DisposeAsync().ConfigureAwait(false);
        }
    }
}
