using FewShot.Core.Models;
using FewShot.Core.Search;
using Xunit;

namespace FewShot.Tests;

public sealed class QueryFormatterTests
{
    [Fact]
    public void BuildFts5Query_SingleTerm_ReturnsQuotedTerm()
    {
        var result = QueryFormatter.BuildFts5Query(["span"]);
        Assert.Equal("\"span\"", result);
    }

    [Fact]
    public void BuildFts5Query_MultipleTerms_ReturnsOrSeparatedQuotedTerms()
    {
        var result = QueryFormatter.BuildFts5Query(["span", "utf8"]);
        Assert.Contains("\"span\"", result);
        Assert.Contains("\"utf8\"", result);
        Assert.Contains(" OR ", result);
    }

    [Fact]
    public void BuildFts5Query_DuplicateTermsDifferentCase_Deduplicates()
    {
        var result = QueryFormatter.BuildFts5Query(["Span", "span", "SPAN"]);
        Assert.DoesNotContain(" OR ", result);
        Assert.Equal("\"Span\"", result, ignoreCase: true);
    }

    [Fact]
    public void BuildFts5Query_EmptyOrNullCollection_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, QueryFormatter.BuildFts5Query([]));
        Assert.Equal(string.Empty, QueryFormatter.BuildFts5Query(null));
    }

    [Fact]
    public void BuildFts5Query_WhitespaceOnlyTerms_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, QueryFormatter.BuildFts5Query(["  ", "\t", "\r\n"]));
    }

    [Fact]
    public void BuildFts5Query_SpecialSyntaxCharacters_StripsOrSplitsSafely()
    {
        // Characters like ':', '*', '"', '(', ')' should be replaced or safely tokenized
        var result = QueryFormatter.BuildFts5Query(["convert:utf8", "span*", "(net10)"]);
        Assert.NotEmpty(result);
        Assert.DoesNotContain(":", result);
        Assert.DoesNotContain("*", result);
        Assert.DoesNotContain("(", result);
        Assert.DoesNotContain(")", result);
        Assert.Contains("\"convert\"", result);
        Assert.Contains("\"utf8\"", result);
        Assert.Contains("\"span\"", result);
        Assert.Contains("\"net10\"", result);
    }

    [Fact]
    public void BuildFts5Query_DoubleQuotesInsideTerms_EscapesOrStripsQuotes()
    {
        var result = QueryFormatter.BuildFts5Query(["\"exactphrase\""]);
        Assert.Equal("\"exactphrase\"", result);
    }

    [Fact]
    public void BuildFts5Query_PunctuationAndWhitespace_TrimsCorrectly()
    {
        var result = QueryFormatter.BuildFts5Query(["  -vector128.  ", "  _memory_  "]);
        Assert.Contains("\"vector128\"", result);
        Assert.Contains("\"memory\"", result);
    }

    [Fact]
    public void FormatPatternOutput_EmptyMatches_ReturnsFallbackMessageWithKeywords()
    {
        var keywords = new[] { "span", "utf8" };
        var result = QueryFormatter.FormatPatternOutput([], keywords);

        Assert.Equal("No matching C#/.NET 10 patterns found for keywords: ['span', 'utf8']", result);
    }

    [Fact]
    public void FormatPatternOutput_NullMatches_ReturnsFallbackMessageWithKeywords()
    {
        var keywords = new[] { "net10" };
        var result = QueryFormatter.FormatPatternOutput(null, keywords);

        Assert.Equal("No matching C#/.NET 10 patterns found for keywords: ['net10']", result);
    }

    [Fact]
    public void FormatPatternOutput_EmptyMatchesAndEmptyKeywords_ReturnsEmptyFallbackBracket()
    {
        var result = QueryFormatter.FormatPatternOutput([], (IReadOnlyList<string>?)[]);
        Assert.Equal("No matching C#/.NET 10 patterns found for keywords: []", result);
    }

    [Fact]
    public void FormatPatternOutput_SingleMatch_FormatsReferencePatternSection()
    {
        var records = new List<PatternRecord>
        {
            new("span utf8", "Use ReadOnlySpan<byte> for zero allocation string slicing.")
        };

        var result = QueryFormatter.FormatPatternOutput(records, ["span"]);

        string expected = "## Reference Pattern [Match 1]\n\nUse ReadOnlySpan<byte> for zero allocation string slicing.";
        Assert.Equal(expected, result);
    }

    [Fact]
    public void FormatPatternOutput_MultipleMatches_JoinsWithMarkdownDivider()
    {
        var records = new List<PatternRecord>
        {
            new("span", "Body 1"),
            new("utf8", "Body 2")
        };

        var result = QueryFormatter.FormatPatternOutput(records, ["span", "utf8"]);

        Assert.Contains("## Reference Pattern [Match 1]\n\nBody 1", result);
        Assert.Contains("\n\n---\n\n", result);
        Assert.Contains("## Reference Pattern [Match 2]\n\nBody 2", result);
    }

    [Fact]
    public void FormatPatternOutput_EnumerableKeywordsOverload_FormatsIdentically()
    {
        var records = new List<PatternRecord>
        {
            new("vector", "Vector body")
        };

        IEnumerable<string> kw = new HashSet<string> { "vector" };
        var result = QueryFormatter.FormatPatternOutput(records, kw);

        Assert.Equal("## Reference Pattern [Match 1]\n\nVector body", result);
    }

    [Fact]
    public void FormatPatternOutput_LanguageLabelOverload_UsesLabelInFallback()
    {
        var result = QueryFormatter.FormatPatternOutput(null, ["python", "x"], "Python");

        Assert.Equal("No matching Python patterns found for keywords: ['python', 'x']", result);
    }

    [Fact]
    public void FormatPatternOutput_TwoArgOverload_KeepsDotnetLabel()
    {
        var result = QueryFormatter.FormatPatternOutput(null, ["span"]);

        Assert.Equal("No matching C#/.NET 10 patterns found for keywords: ['span']", result);
    }

    [Fact]
    public void ExtractAllTerms_DecomposesDotAndCamelCaseCompoundTokens()
    {
        var terms = QueryFormatter.ExtractAllTerms(["CommunityToolkit.Mvvm", "RelayCommand"]);

        Assert.Contains("CommunityToolkit.Mvvm", terms);
        Assert.Contains("CommunityToolkit", terms);
        Assert.Contains("Mvvm", terms);
        Assert.Contains("Community", terms);
        Assert.Contains("Toolkit", terms);
        Assert.Contains("RelayCommand", terms);
        Assert.Contains("Relay", terms);
        Assert.Contains("Command", terms);
    }

    [Fact]
    public void BuildTier1AndQuery_MultipleContentTerms_ReturnsAndSeparatedExpression()
    {
        var andQuery = QueryFormatter.BuildTier1AndQuery(["CommunityToolkit.Mvvm", "RelayCommand"]);

        Assert.NotEmpty(andQuery);
        Assert.Contains(" AND ", andQuery);
        Assert.Contains("\"CommunityToolkit\"", andQuery);
        Assert.Contains("\"RelayCommand\"", andQuery);
    }

    [Fact]
    public void BuildTier1AndQuery_SingleTermOrStopWordsOnly_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, QueryFormatter.BuildTier1AndQuery(["span"]));
        Assert.Equal(string.Empty, QueryFormatter.BuildTier1AndQuery(["async", "task", "void"]));
    }
}
