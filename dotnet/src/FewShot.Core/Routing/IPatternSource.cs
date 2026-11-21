// <copyright file="IPatternSource.cs" company="FewShot">
// Copyright (c) FewShot. All rights reserved.
// </copyright>

using FewShot.Core.Models;

namespace FewShot.Core.Routing;

/// <summary>
/// Resolves and searches the correct pattern knowledge base for a keyword list and an
/// optional explicit language.
/// </summary>
public interface IPatternSource : IAsyncDisposable
{
    /// <summary>
    /// Searches the knowledge base selected by <paramref name="language"/> when it is recognized,
    /// or else by the language identifier among <paramref name="keywords"/>, and returns the
    /// matches together with the routed language and its display label.
    /// </summary>
    /// <param name="keywords">The query terms; a language identifier in the list is stripped from the search.</param>
    /// <param name="language">
    /// Optional explicit knowledge base selector (<c>dotnet</c>, <c>python</c>, <c>rust</c>,
    /// <c>angular</c>, <c>typescript</c>, or a common alias such as <c>C#</c> or <c>ts</c>).
    /// When recognized it wins over any language identifier in <paramref name="keywords"/>;
    /// when null or unrecognized, the language is read from the keywords.
    /// </param>
    /// <param name="limit">Maximum number of matches to return.</param>
    /// <param name="ct">Cancellation token.</param>
    ValueTask<PatternSearchResult> SearchAsync(
        IReadOnlyList<string> keywords,
        string? language = null,
        int limit = 10,
        CancellationToken ct = default);
}

/// <summary>
/// Result of a routed pattern search: the matches plus the language they came from.
/// </summary>
/// <param name="Matches">The matching pattern records, in BM25 rank order.</param>
/// <param name="Language">The canonical routed language identifier.</param>
/// <param name="Label">The display label for the routed language.</param>
public sealed record PatternSearchResult(
    IReadOnlyList<PatternRecord> Matches,
    string Language,
    string Label);
