// <copyright file="LanguageRouter.cs" company="FewShot">
// Copyright (c) FewShot. All rights reserved.
// </copyright>

using System.Collections.Frozen;

namespace FewShot.Core.Routing;

/// <summary>
/// Routes a query to exactly one language knowledge base, from the optional explicit
/// language argument when it is recognized, or else from a language identifier token
/// among the caller-supplied keywords.
/// </summary>
/// <remarks>
/// The identifiers, alias spellings, table/db naming scheme, display labels, and
/// token-based detection rules here MUST stay identical to the Python
/// <c>languages.py</c> module so the LanceDB and SQLite servers route alike.
/// </remarks>
public static class LanguageRouter
{
    /// <summary>Language routed to when no recognized identifier is present (backward compatible).</summary>
    public const string DefaultLanguage = "dotnet";

    /// <summary>Canonical, ordered language identifiers callers MUST choose from.</summary>
    public static readonly IReadOnlyList<string> Languages = new[] { "dotnet", "python", "rust", "angular", "typescript" };

    private static readonly FrozenSet<string> LanguageSet =
        new HashSet<string>(Languages, StringComparer.OrdinalIgnoreCase).ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Spellings accepted for the explicit <c>language</c> argument, mapped to the canonical
    /// identifier: callers that pass the language directly often write it the way the language
    /// is commonly named (<c>C#</c>, <c>.NET</c>, <c>ts</c>) instead of the routing token.
    /// </summary>
    private static readonly FrozenDictionary<string, string> Aliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["dotnet"] = "dotnet",
            [".net"] = "dotnet",
            ["net"] = "dotnet",
            ["net10"] = "dotnet",
            ["dotnet10"] = "dotnet",
            ["c#"] = "dotnet",
            ["csharp"] = "dotnet",
            ["c-sharp"] = "dotnet",
            ["python"] = "python",
            ["py"] = "python",
            ["python3"] = "python",
            ["rust"] = "rust",
            ["rs"] = "rust",
            ["angular"] = "angular",
            ["typescript"] = "typescript",
            ["ts"] = "typescript",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> Labels =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["dotnet"] = "C#/.NET 10",
            ["python"] = "Python",
            ["rust"] = "Rust",
            ["angular"] = "Angular",
            ["typescript"] = "TypeScript",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the canonical identifier for an explicit language value, or <c>null</c> when the
    /// value is empty or not a recognized language (including the alias spellings in
    /// <see cref="Aliases"/>), so callers can fall back to keyword detection rather than
    /// silently routing an unknown value to <see cref="DefaultLanguage"/>.
    /// </summary>
    public static string? Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return null;
        }

        return Aliases.TryGetValue(language.Trim(), out var canonical) ? canonical : null;
    }

    /// <summary>
    /// Returns the language a query routes to: the explicit <paramref name="language"/> when it is
    /// recognized, otherwise the first language identifier found across <paramref name="keywords"/>,
    /// otherwise <see cref="DefaultLanguage"/>.
    /// </summary>
    public static string Resolve(string? language, IEnumerable<string>? keywords)
    {
        return Normalize(language) ?? Detect(keywords);
    }

    /// <summary>
    /// Returns the first recognized language identifier found across <paramref name="keywords"/>,
    /// or <see cref="DefaultLanguage"/> when none is present.
    /// </summary>
    /// <remarks>
    /// Matching is case-insensitive and token-based: keywords are split into runs of ASCII
    /// letters/digits, so <c>"c#-rust-async"</c> routes on <c>rust</c> while <c>"trust"</c>
    /// (a single token) does NOT falsely match <c>rust</c>.
    /// </remarks>
    public static string Detect(IEnumerable<string>? keywords)
    {
        if (keywords is null)
        {
            return DefaultLanguage;
        }

        foreach (var keyword in keywords)
        {
            if (string.IsNullOrEmpty(keyword))
            {
                continue;
            }

            foreach (var token in EnumerateTokens(keyword))
            {
                if (LanguageSet.Contains(token))
                {
                    return Canonical(token);
                }
            }
        }

        return DefaultLanguage;
    }

    /// <summary>
    /// Returns query terms from <paramref name="keywords"/> with language identifiers removed,
    /// so the routing word does not pollute BM25 relevance.
    /// </summary>
    public static IReadOnlyList<string> SearchTerms(IEnumerable<string>? keywords)
    {
        var terms = new List<string>();
        if (keywords is null)
        {
            return terms;
        }

        foreach (var keyword in keywords)
        {
            if (string.IsNullOrEmpty(keyword))
            {
                continue;
            }

            foreach (var token in EnumerateTokens(keyword))
            {
                if (!LanguageSet.Contains(token))
                {
                    terms.Add(token);
                }
            }
        }

        return terms;
    }

    /// <summary>Display label for <paramref name="language"/> (falls back to the default label).</summary>
    public static string Label(string language)
    {
        return Labels.TryGetValue(Canonical(language), out var label) ? label : Labels[DefaultLanguage];
    }

    /// <summary>Static SQLite database file name for <paramref name="language"/> (e.g. <c>python.db</c>).</summary>
    public static string DatabaseFile(string language) => $"{Canonical(language)}.db";

    /// <summary>FTS/LanceDB table name for <paramref name="language"/> (e.g. <c>python_patterns</c>).</summary>
    public static string TableName(string language) => $"{Canonical(language)}_patterns";

    private static string Canonical(string token)
    {
        return LanguageSet.Contains(token) ? token.ToLowerInvariant() : DefaultLanguage;
    }

    // Yields maximal runs of ASCII letters/digits, mirroring Python re.findall(r"[A-Za-z0-9]+").
    private static IEnumerable<string> EnumerateTokens(string keyword)
    {
        int start = 0;
        int length = keyword.Length;
        for (int i = 0; i <= length; i++)
        {
            bool isWordChar = i < length && IsAsciiLetterOrDigit(keyword[i]);
            if (!isWordChar)
            {
                if (i > start)
                {
                    yield return keyword[start..i];
                }

                start = i + 1;
            }
        }
    }

    private static bool IsAsciiLetterOrDigit(char c)
    {
        return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
    }
}
