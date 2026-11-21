namespace FewShot.Standalone;

using FewShot.Core.Database;
using FewShot.Core.Routing;
using FewShot.Core.Search;

/// <summary>
/// Executes manual queries against the pattern database.
/// </summary>
public static class StandaloneQueryRunner
{
    /// <summary>
    /// Runs a pattern search using the specified options and writes the formatted result to the specified writer.
    /// </summary>
    /// <param name="options">The options specifying keywords, database path, table name, and limit.</param>
    /// <param name="writer">The output destination for formatted results.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A task representing the asynchronous query execution.</returns>
    public static async Task RunAsync(
        StandaloneOptions options,
        TextWriter writer,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(writer);

        await using var db = new PatternDb(options.DbPath, options.TableName);

        string lang = LanguageRouter.Resolve(options.Language, options.Keywords);
        IReadOnlyList<string> terms = LanguageRouter.SearchTerms(options.Keywords);
        var results = await db.SearchKeywordsAsync(terms, limit: options.Limit, ct: ct);

        string formattedOutput = QueryFormatter.FormatPatternOutput(results, options.Keywords, LanguageRouter.Label(lang));
        await writer.WriteLineAsync(formattedOutput.AsMemory(), ct);
    }
}
