namespace FewShot.Core.Search;

using System.Buffers;
using System.Collections.Frozen;
using System.Text;
using FewShot.Core.Models;

/// <summary>
/// Provides utility methods for formatting SQLite FTS5 search queries and formatting pattern search results.
/// </summary>
public static class QueryFormatter
{
    private static readonly SearchValues<char> SyntaxChars =
        SearchValues.Create("\"'():{}[]*^~+\\<>=\t\r\n,;");

    private static readonly char[] TrimPunctuation = ['-', '_', '.', ' ', '/'];
    private static readonly char[] SubTokenSeparators = ['.', '/', '-', '_'];

    private static readonly System.Text.RegularExpressions.Regex CamelCaseSplitRegex = new(
        @"[A-Z]?[a-z]+|[A-Z]+(?=[A-Z][a-z]|\d|\W|$)|[0-9]+",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Collections.Frozen.FrozenSet<string> StopWords = new HashSet<string>(
    [
        "async", "task", "void", "public", "private", "internal", "protected",
        "class", "struct", "record", "interface", "enum", "get", "set", "enter",
        "exit", "modified", "modifier", "event", "handling", "method", "type",
        "code", "data", "net10", "dotnet10"
    ], StringComparer.OrdinalIgnoreCase).ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Builds an FTS5 MATCH query string from the specified keywords.
    /// Extracts terms, trims whitespace, handles empty inputs, strips syntax-breaking characters,
    /// quotes terms to prevent parse errors, and joins terms with <c>OR</c>.
    /// </summary>
    /// <param name="keywords">The collection of keyword strings to format into an FTS5 query.</param>
    /// <returns>A formatted FTS5 MATCH expression, or an empty string if no valid terms were found.</returns>
    public static string BuildFts5Query(IEnumerable<string>? keywords)
    {
        if (keywords is null)
        {
            return string.Empty;
        }

        var uniqueTerms = ExtractAllTerms(keywords);
        if (uniqueTerms.Count == 0)
        {
            return string.Empty;
        }

        // Wrap each term in quotes (escaping any internal double quotes) and join with OR
        var quotedTerms = uniqueTerms.Select(term => $"\"{term.Replace("\"", "\"\"")}\"");
        return string.Join(" OR ", quotedTerms);
    }

    /// <summary>
    /// Builds a high-precision Tier 1 FTS5 query requiring all distinctive content terms to match (AND logic).
    /// Returns an empty string if there are fewer than 2 distinct content terms.
    /// </summary>
    /// <param name="keywords">The collection of keyword strings.</param>
    /// <returns>A formatted FTS5 AND expression, or empty string if not enough distinct content terms.</returns>
    public static string BuildTier1AndQuery(IEnumerable<string>? keywords)
    {
        if (keywords is null)
        {
            return string.Empty;
        }

        var contentTerms = ExtractDistinctContentTerms(keywords);
        if (contentTerms.Count < 2)
        {
            return string.Empty;
        }

        // Take up to 4 most specific content terms to avoid over-constraining
        var topTerms = contentTerms.Take(4).Select(term => $"\"{term.Replace("\"", "\"\"")}\"");
        return string.Join(" AND ", topTerms);
    }

    /// <summary>
    /// Extracts all normalized tokens from keywords, including compound tokens split on dots/hyphens/slashes
    /// and PascalCase/camelCase word boundaries.
    /// </summary>
    public static HashSet<string> ExtractAllTerms(IEnumerable<string>? keywords)
    {
        if (keywords is null)
        {
            return [];
        }

        var uniqueTerms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawKeyword in keywords)
        {
            if (string.IsNullOrWhiteSpace(rawKeyword))
            {
                continue;
            }

            // Replace characters that break FTS5 syntax or act as delimiters with whitespace
            var span = rawKeyword.AsSpan();
            var sb = new StringBuilder(rawKeyword.Length);
            foreach (var ch in span)
            {
                sb.Append(SyntaxChars.Contains(ch) ? ' ' : ch);
            }

            var parts = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var part in parts)
            {
                var trimmed = part.Trim(TrimPunctuation);
                if (trimmed.Length == 0 || !trimmed.Any(char.IsLetterOrDigit))
                {
                    continue;
                }

                uniqueTerms.Add(trimmed);

                // Split compound identifiers on '.', '/', '-', '_'
                if (trimmed.IndexOfAny(SubTokenSeparators) >= 0)
                {
                    var subParts = trimmed.Split(SubTokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (subParts.Length > 1)
                    {
                        foreach (var sp in subParts)
                        {
                            if (sp.Length > 1 && sp.Any(char.IsLetterOrDigit))
                            {
                                uniqueTerms.Add(sp);
                            }
                        }
                    }
                }

                // Split PascalCase / camelCase tokens (e.g. CommunityToolkit -> Community, Toolkit)
                var camelMatches = CamelCaseSplitRegex.Matches(trimmed);
                if (camelMatches.Count > 1)
                {
                    foreach (System.Text.RegularExpressions.Match match in camelMatches)
                    {
                        var val = match.Value;
                        if (val.Length > 1 && val.Any(char.IsLetterOrDigit))
                        {
                            uniqueTerms.Add(val);
                        }
                    }
                }
            }
        }

        return uniqueTerms;
    }

    /// <summary>
    /// Extracts distinct, high-signal content terms (filtering out common filler/stop words),
    /// ordered by specificity (length descending).
    /// </summary>
    public static List<string> ExtractDistinctContentTerms(IEnumerable<string>? keywords)
    {
        var allTerms = ExtractAllTerms(keywords);
        var contentTerms = new List<string>(allTerms.Count);

        foreach (var term in allTerms)
        {
            if (term.Length >= 3 && !StopWords.Contains(term))
            {
                contentTerms.Add(term);
            }
        }

        // Order by length descending so specific terms like 'CommunityToolkit' precede short generic terms
        contentTerms.Sort((a, b) => b.Length.CompareTo(a.Length));
        return contentTerms;
    }

    /// <summary>
    /// Formats a list of matching pattern records into markdown output separated by horizontal rules,
    /// or returns a clear fallback message if no matches were found.
    /// </summary>
    /// <param name="matches">The matching pattern records, if any.</param>
    /// <param name="originalKeywords">The original list of keywords searched for.</param>
    /// <returns>Formatted markdown output or fallback text.</returns>
    public static string FormatPatternOutput(
        IReadOnlyList<PatternRecord>? matches,
        IReadOnlyList<string>? originalKeywords)
    {
        return FormatPatternOutput(matches, originalKeywords, "C#/.NET 10");
    }

    /// <summary>
    /// Formats matching pattern records into markdown, labeling the no-match fallback with the
    /// resolved <paramref name="languageLabel"/> (e.g. <c>C#/.NET 10</c>, <c>Python</c>, <c>Rust</c>).
    /// </summary>
    /// <param name="matches">The matching pattern records, if any.</param>
    /// <param name="originalKeywords">The original list of keywords searched for.</param>
    /// <param name="languageLabel">Display label of the routed language used in the fallback text.</param>
    /// <returns>Formatted markdown output or fallback text.</returns>
    public static string FormatPatternOutput(
        IReadOnlyList<PatternRecord>? matches,
        IReadOnlyList<string>? originalKeywords,
        string languageLabel)
    {
        if (matches is null || matches.Count == 0)
        {
            var formattedKeywords = originalKeywords is null || originalKeywords.Count == 0
                ? string.Empty
                : string.Join(", ", originalKeywords.Select(k => $"'{k}'"));

            return $"No matching {languageLabel} patterns found for keywords: [{formattedKeywords}]";
        }

        var sections = matches.Select((match, idx) =>
            $"## Reference Pattern [Match {idx + 1}]\n\n{match.Output}");

        return string.Join("\n\n---\n\n", sections);
    }

    /// <summary>
    /// Formats an enumerable of matching pattern records into markdown output separated by horizontal rules,
    /// or returns a clear fallback message if no matches were found.
    /// </summary>
    /// <param name="matches">The matching pattern records, if any.</param>
    /// <param name="originalKeywords">The original collection of keywords searched for.</param>
    /// <returns>Formatted markdown output or fallback text.</returns>
    public static string FormatPatternOutput(
        IReadOnlyList<PatternRecord>? matches,
        IEnumerable<string>? originalKeywords)
    {
        var list = originalKeywords as IReadOnlyList<string> ?? originalKeywords?.ToList() ?? [];
        return FormatPatternOutput(matches, list);
    }
}
