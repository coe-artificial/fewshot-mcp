using System.Text.Json;
using FewShot.Core.Database;
using FewShot.Core.Models;
using FewShot.Server;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FewShot.Tests;

public sealed class McpServerProtocolTests : IAsyncDisposable
{
    private readonly string _dbPath;
    private readonly PatternDb _db;
    private readonly McpProtocolHandler _handler;

    public McpServerProtocolTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"mcp_test_{Guid.NewGuid():N}.db");
        _db = new PatternDb(_dbPath, "dotnet_patterns");
        _handler = new McpProtocolHandler(_db);
    }

    public async ValueTask DisposeAsync()
    {
        await _db.DisposeAsync();
        SqliteConnection.ClearAllPools();
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (File.Exists(_dbPath))
                {
                    File.Delete(_dbPath);
                }
                break;
            }
            catch (IOException)
            {
                await Task.Delay(50);
            }
        }
    }

    private static async IAsyncEnumerable<PatternRecord> ToAsyncEnumerable(IEnumerable<PatternRecord> items)
    {
        foreach (var item in items)
        {
            yield return item;
        }
        await Task.CompletedTask;
    }

    [Fact]
    public async Task HandleMessageAsync_InitializeRequest_ReturnsValidServerCapabilitiesAndInstructions()
    {
        await _db.InitializeAsync();

        string request = """
            {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2024-11-05"}}
            """;

        string? response = await _handler.HandleMessageAsync(request);
        Assert.NotNull(response);

        using var doc = JsonDocument.Parse(response);
        var root = doc.RootElement;

        Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());
        Assert.Equal(1, root.GetProperty("id").GetInt32());

        var result = root.GetProperty("result");
        Assert.Equal(McpConstants.ProtocolVersion, result.GetProperty("protocolVersion").GetString());

        var serverInfo = result.GetProperty("serverInfo");
        Assert.Equal(McpConstants.ServerName, serverInfo.GetProperty("name").GetString());
        Assert.Equal(McpConstants.ServerVersion, serverInfo.GetProperty("version").GetString());

        Assert.True(result.TryGetProperty("capabilities", out var capabilities));
        Assert.True(capabilities.TryGetProperty("tools", out _));

        string instructions = result.GetProperty("instructions").GetString()!;
        Assert.Contains("MANDATORY USAGE PROTOCOL", instructions);
    }

    [Fact]
    public async Task HandleMessageAsync_PingRequest_ReturnsEmptySuccessResult()
    {
        await _db.InitializeAsync();

        string request = """{"jsonrpc": "2.0", "id": 42, "method": "ping"}""";

        string? response = await _handler.HandleMessageAsync(request);
        Assert.NotNull(response);

        using var doc = JsonDocument.Parse(response);
        var root = doc.RootElement;

        Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());
        Assert.Equal(42, root.GetProperty("id").GetInt32());
        Assert.Equal(JsonValueKind.Object, root.GetProperty("result").ValueKind);
    }

    [Fact]
    public async Task HandleMessageAsync_ToolsListRequest_ReturnsPatternLookupToolWithAnnotations()
    {
        await _db.InitializeAsync();

        string request = """{"jsonrpc": "2.0", "id": "list-1", "method": "tools/list"}""";

        string? response = await _handler.HandleMessageAsync(request);
        Assert.NotNull(response);

        using var doc = JsonDocument.Parse(response);
        var root = doc.RootElement;

        Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());
        Assert.Equal("list-1", root.GetProperty("id").GetString());

        var tools = root.GetProperty("result").GetProperty("tools");
        Assert.Equal(1, tools.GetArrayLength());

        var tool = tools[0];
        Assert.Equal(McpConstants.ToolName, tool.GetProperty("name").GetString());
        Assert.Equal(McpConstants.ToolTitle, tool.GetProperty("title").GetString());
        Assert.NotEmpty(tool.GetProperty("description").GetString()!);

        var annotations = tool.GetProperty("annotations");
        Assert.True(annotations.GetProperty("readOnlyHint").GetBoolean());
        Assert.True(annotations.GetProperty("idempotentHint").GetBoolean());

        var schema = tool.GetProperty("inputSchema");
        Assert.Equal("object", schema.GetProperty("type").GetString());
        var properties = schema.GetProperty("properties");
        Assert.True(properties.TryGetProperty("keywords", out _));

        // The optional `language` selector is advertised with the canonical identifiers.
        var languageProperty = properties.GetProperty("language");
        Assert.Equal("string", languageProperty.GetProperty("type").GetString());
        string[] languageEnum = languageProperty.GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToArray();
        Assert.Equal(new[] { "dotnet", "python", "rust", "angular", "typescript" }, languageEnum);
        Assert.DoesNotContain("language", schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task HandleMessageAsync_ToolsCall_MatchingKeywords_ReturnsFormattedPatternContent()
    {
        await _db.InitializeAsync(overwrite: true);
        var seededRecords = new List<PatternRecord>
        {
            new("convert trytohexstring span", "Use Convert.TryToHexString with destination span.")
        };
        await _db.BulkInsertAsync(ToAsyncEnumerable(seededRecords));

        string request = """
            {
                "jsonrpc": "2.0",
                "id": 100,
                "method": "tools/call",
                "params": {
                    "name": "get_dotnet_patterns",
                    "arguments": {
                        "keywords": ["trytohexstring", "span"]
                    }
                }
            }
            """;

        string? response = await _handler.HandleMessageAsync(request);
        Assert.NotNull(response);

        using var doc = JsonDocument.Parse(response);
        var root = doc.RootElement;

        Assert.Equal(100, root.GetProperty("id").GetInt32());
        var content = root.GetProperty("result").GetProperty("content");
        Assert.Equal(1, content.GetArrayLength());

        var firstContent = content[0];
        Assert.Equal("text", firstContent.GetProperty("type").GetString());
        string text = firstContent.GetProperty("text").GetString()!;
        Assert.Contains("## Reference Pattern [Match 1]", text);
        Assert.Contains("Convert.TryToHexString", text);
    }

    [Fact]
    public async Task HandleMessageAsync_ToolsCall_NoMatches_ReturnsFallbackMessage()
    {
        await _db.InitializeAsync(overwrite: true);

        string request = """
            {
                "jsonrpc": "2.0",
                "id": 101,
                "method": "tools/call",
                "params": {
                    "name": "get_dotnet_patterns",
                    "arguments": {
                        "keywords": ["nonexistentterm404"]
                    }
                }
            }
            """;

        string? response = await _handler.HandleMessageAsync(request);
        Assert.NotNull(response);

        using var doc = JsonDocument.Parse(response);
        var root = doc.RootElement;

        var content = root.GetProperty("result").GetProperty("content");
        string text = content[0].GetProperty("text").GetString()!;
        Assert.Equal("No matching C#/.NET 10 patterns found for keywords: ['nonexistentterm404']", text);
    }

    [Fact]
    public async Task HandleMessageAsync_ToolsCall_UnknownToolName_ReturnsError()
    {
        await _db.InitializeAsync();

        string request = """
            {
                "jsonrpc": "2.0",
                "id": 102,
                "method": "tools/call",
                "params": {
                    "name": "unknown_tool",
                    "arguments": {}
                }
            }
            """;

        string? response = await _handler.HandleMessageAsync(request);
        Assert.NotNull(response);

        using var doc = JsonDocument.Parse(response);
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("error", out var error));
        Assert.Equal(-32602, error.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task HandleMessageAsync_Notification_ReturnsNull()
    {
        await _db.InitializeAsync();

        string request = """{"jsonrpc": "2.0", "method": "notifications/initialized"}""";
        string? response = await _handler.HandleMessageAsync(request);
        Assert.Null(response);
    }

    [Fact]
    public async Task HandleMessageAsync_MalformedJson_ReturnsParseError()
    {
        string? response = await _handler.HandleMessageAsync("invalid { json [");
        Assert.NotNull(response);

        using var doc = JsonDocument.Parse(response);
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("error", out var error));
        Assert.Equal(-32700, error.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task HandleMessageAsync_UnknownMethodWithId_ReturnsMethodNotFound()
    {
        await _db.InitializeAsync();

        string request = """{"jsonrpc": "2.0", "id": 999, "method": "nonexistent/method"}""";
        string? response = await _handler.HandleMessageAsync(request);
        Assert.NotNull(response);

        using var doc = JsonDocument.Parse(response);
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("error", out var error));
        Assert.Equal(-32601, error.GetProperty("code").GetInt32());
    }
}
