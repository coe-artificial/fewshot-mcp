namespace FewShot.Core.Models;

/// <summary>
/// Represents a few-shot code pattern record with technical keywords and output markdown.
/// </summary>
/// <param name="Keywords">The technical keywords associated with this pattern.</param>
/// <param name="Output">The output markdown body containing explanation and code sample.</param>
public sealed record PatternRecord(string Keywords, string Output);
