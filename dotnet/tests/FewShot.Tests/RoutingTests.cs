using System.Text.Json;
using FewShot.Core.Database;
using FewShot.Core.Models;
using FewShot.Core.Routing;
using FewShot.Server;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FewShot.Tests;

/// <summary>
/// Verifies multi-language routing: the <see cref="LanguageRouter"/> keyword detection rules and
/// the end-to-end behavior of <see cref="LanguagePatternSource"/> (per-language <c>{lang}.db</c>
/// selection and graceful handling of a language whose database was never ingested), both at the
/// source level and through the MCP <see cref="McpProtocolHandler"/>.
/// </summary>
public sealed class RoutingTests : IAsyncDisposable
{
    private readonly string _dir;
    private bool _seeded;

    public RoutingTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"routing_{Guid.NewGuid():N}");
    }

    public async ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    Directory.Delete(_dir, recursive: true);
                    break;
                }
                catch (IOException)
                {
                    await Task.Delay(50);
                }
            }
        }
    }

    // ---- (a) Router detection rules ----

    [Theory]
    [InlineData(new[] { "dotnet", "span" }, "dotnet")]
    [InlineData(new[] { "python", "asyncio", "await" }, "python")]
    [InlineData(new[] { "rust" }, "rust")]
    [InlineData(new[] { "typescript", "signals" }, "typescript")]
    [InlineData(new[] { "typescript", "signals" }, "typescript")]
    [InlineData(new[] { "span", "hex" }, "dotnet")]
    [InlineData(new[] { "c#-rust-async" }, "rust")]
    [InlineData(new[] { "trust" }, "dotnet")]
    public void Detect_ReturnsExpectedLanguage(string[] keywords, string expected)
    {
        Assert.Equal(expected, LanguageRouter.Detect(keywords));
    }

    [Fact]
    public void Detect_NullKeywords_DefaultsToDotnet()
    {
        Assert.Equal("dotnet", LanguageRouter.Detect(null));
    }

    [Fact]
    public void SearchTerms_StripsLanguageIdentifier()
    {
        IReadOnlyList<string> terms = LanguageRouter.SearchTerms(["python", "asyncio", "await"]);

        Assert.Equal(new[] { "asyncio", "await" }, terms);
    }

    [Fact]
    public void Resolve_ExplicitLanguageWinsOverKeywordToken()
    {
        // The explicit argument selects the knowledge base even when the keywords carry
        // a different (or no) language token.
        Assert.Equal("python", LanguageRouter.Resolve("python", ["dotnet", "span"]));
        Assert.Equal("rust", LanguageRouter.Resolve("rust", ["typescript", "signals"]));
    }

    [Theory]
    [InlineData("dotnet", "dotnet")]
    [InlineData("C#", "dotnet")]
    [InlineData(".NET", "dotnet")]
    [InlineData("python", "python")]
    [InlineData("py", "python")]
    [InlineData("RS", "rust")]
    [InlineData("ts", "typescript")]
    [InlineData(" ts ", "typescript")]
    public void Resolve_AcceptsCommonSpellingsOfTheLanguage(string value, string expected)
    {
        Assert.Equal(expected, LanguageRouter.Resolve(value, ["span"]));
    }

    [Fact]
    public void Resolve_UnrecognizedExplicitLanguage_FallsBackToKeywordToken()
    {
        Assert.Equal("rust", LanguageRouter.Resolve("java", ["rust", "trait"]));
        Assert.Null(LanguageRouter.Normalize("java"));
    }

    [Fact]
    public void Resolve_AbsentLanguage_FallsBackToKeywordToken()
    {
        Assert.Equal("python", LanguageRouter.Resolve(null, ["python", "asyncio"]));
        Assert.Equal("dotnet", LanguageRouter.Resolve(null, ["span"]));
    }

    [Fact]
    public void NamesAndLabels_AreDerivedFromCanonicalLanguage()
    {
        Assert.Equal("python.db", LanguageRouter.DatabaseFile("python"));
        Assert.Equal("python_patterns", LanguageRouter.TableName("python"));
        Assert.Equal("C#/.NET 10", LanguageRouter.Label("dotnet"));
        Assert.Equal("Rust", LanguageRouter.Label("rust"));
    }

    // ---- (b) Database selection through LanguagePatternSource ----

    [Fact]
    public async Task LanguagePatternSource_RoutesEachQueryToItsLanguageDatabase()
    {
        await SeedAsync();
        await using var src = new LanguagePatternSource(_dir);

        PatternSearchResult dotnet = await src.SearchAsync(["dotnet", "span", "hex"], limit: 10);
        Assert.Equal("dotnet", dotnet.Language);
        Assert.Equal("C#/.NET 10", dotnet.Label);
        Assert.Contains(dotnet.Matches, m => m.Output == "DOTNET-SPAN-OUTPUT");
        Assert.DoesNotContain(dotnet.Matches, m => m.Output == "PYTHON-ASYNC-OUTPUT");

        PatternSearchResult python = await src.SearchAsync(["python", "asyncio", "await"], limit: 10);
        Assert.Equal("python", python.Language);
        Assert.Equal("Python", python.Label);
        Assert.Contains(python.Matches, m => m.Output == "PYTHON-ASYNC-OUTPUT");
    }

    [Fact]
    public async Task LanguagePatternSource_ExplicitLanguageOverridesKeywordToken()
    {
        await SeedAsync();
        await using var src = new LanguagePatternSource(_dir);

        // No language token in the keywords at all: the explicit argument alone routes.
        PatternSearchResult explicitPython = await src.SearchAsync(["asyncio", "await"], language: "python", limit: 10);
        Assert.Equal("python", explicitPython.Language);
        Assert.Equal("Python", explicitPython.Label);
        Assert.Contains(explicitPython.Matches, m => m.Output == "PYTHON-ASYNC-OUTPUT");

        // Keywords carry the python token, but the explicit dotnet argument wins.
        PatternSearchResult explicitDotnet = await src.SearchAsync(["python", "asyncio", "await"], language: "dotnet", limit: 10);
        Assert.Equal("dotnet", explicitDotnet.Language);
        Assert.DoesNotContain(explicitDotnet.Matches, m => m.Output == "PYTHON-ASYNC-OUTPUT");
    }

    [Fact]
    public async Task LanguagePatternSource_MissingLanguageDatabase_YieldsCleanNoMatch()
    {
        await SeedAsync();
        await using var src = new LanguagePatternSource(_dir);

        PatternSearchResult rust = await src.SearchAsync(["rust", "trait", "lifetimes"], limit: 10);
        Assert.Equal("rust", rust.Language);
        Assert.Equal("Rust", rust.Label);
        Assert.Empty(rust.Matches);
    }

    // ---- (c) Routing through the MCP handler ----

    [Fact]
    public async Task Handler_WithLanguageSource_RoutesToolsCallByLanguage()
    {
        await SeedAsync();
        await using var src = new LanguagePatternSource(_dir);
        var handler = new McpProtocolHandler(src);

        string pythonRequest = """
            {"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": "get_dotnet_patterns", "arguments": {"keywords": ["python", "asyncio", "await"]}}}
            """;

        string? pythonResponse = await handler.HandleMessageAsync(pythonRequest);
        Assert.NotNull(pythonResponse);
        Assert.Contains("PYTHON-ASYNC-OUTPUT", ExtractText(pythonResponse!));

        string rustRequest = """
            {"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": "get_dotnet_patterns", "arguments": {"keywords": ["rust", "trait"]}}}
            """;

        string? rustResponse = await handler.HandleMessageAsync(rustRequest);
        Assert.NotNull(rustResponse);
        Assert.Contains("No matching Rust patterns found", ExtractText(rustResponse!));
    }

    [Fact]
    public async Task Handler_ToolsCall_ExplicitLanguageArgument_RoutesByThatLanguage()
    {
        await SeedAsync();
        await using var src = new LanguagePatternSource(_dir);
        var handler = new McpProtocolHandler(src);

        // No language token in the keywords: only the `language` argument selects python.
        string pythonRequest = """
            {"jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": {"name": "get_dotnet_patterns", "arguments": {"keywords": ["asyncio", "await"], "language": "python"}}}
            """;

        string? pythonResponse = await handler.HandleMessageAsync(pythonRequest);
        Assert.NotNull(pythonResponse);
        Assert.Contains("PYTHON-ASYNC-OUTPUT", ExtractText(pythonResponse!));

        // The argument wins over the dotnet token in the keywords: rust has no database here,
        // so the clean no-match names Rust rather than C#/.NET 10.
        string rustRequest = """
            {"jsonrpc": "2.0", "id": 4, "method": "tools/call", "params": {"name": "get_dotnet_patterns", "arguments": {"keywords": ["dotnet", "span"], "language": "rust"}}}
            """;

        string? rustResponse = await handler.HandleMessageAsync(rustRequest);
        Assert.NotNull(rustResponse);
        Assert.Contains("No matching Rust patterns found", ExtractText(rustResponse!));

        // An unrecognized value falls back to the keyword token instead of erroring.
        string unknownRequest = """
            {"jsonrpc": "2.0", "id": 5, "method": "tools/call", "params": {"name": "get_dotnet_patterns", "arguments": {"keywords": ["python", "asyncio", "await"], "language": "java"}}}
            """;

        string? unknownResponse = await handler.HandleMessageAsync(unknownRequest);
        Assert.NotNull(unknownResponse);
        Assert.Contains("PYTHON-ASYNC-OUTPUT", ExtractText(unknownResponse!));
    }

    // ---- helpers ----

    private async Task SeedAsync()
    {
        if (_seeded)
        {
            return;
        }

        _seeded = true;
        Directory.CreateDirectory(_dir);

        await SeedDatabaseAsync("dotnet", "dotnet_patterns", new PatternRecord("span hex utf8", "DOTNET-SPAN-OUTPUT"));
        await SeedDatabaseAsync("python", "python_patterns", new PatternRecord("asyncio await event-loop", "PYTHON-ASYNC-OUTPUT"));
    }

    private async Task SeedDatabaseAsync(string language, string tableName, PatternRecord record)
    {
        string dbPath = Path.Combine(_dir, $"{language}.db");
        await using var db = new PatternDb(dbPath, tableName);
        await db.InitializeAsync(overwrite: true);
        await db.BulkInsertAsync(ToAsyncEnumerable(new[] { record }));
    }

    private static string ExtractText(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement
            .GetProperty("result")
            .GetProperty("content")[0]
            .GetProperty("text")
            .GetString()!;
    }

    private static async IAsyncEnumerable<PatternRecord> ToAsyncEnumerable(IEnumerable<PatternRecord> items)
    {
        foreach (var item in items)
        {
            yield return item;
        }

        await Task.CompletedTask;
    }
}
