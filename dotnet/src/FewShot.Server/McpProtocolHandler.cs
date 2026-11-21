using System.Text.Json;
using System.Text.Json.Nodes;
using FewShot.Core.Database;
using FewShot.Core.Routing;
using FewShot.Core.Search;

namespace FewShot.Server;

/// <summary>
/// Handles incoming JSON-RPC 2.0 requests according to the Model Context Protocol (MCP) specification.
/// </summary>
public sealed class McpProtocolHandler
{
    private readonly IPatternSource _source;

    /// <summary>
    /// Initializes a handler backed by a single pattern database, always served as the
    /// default (C#/.NET 10) knowledge base.
    /// </summary>
    public McpProtocolHandler(PatternDb db)
        : this(new SinglePatternSource(db ?? throw new ArgumentNullException(nameof(db)), ownsDb: false))
    {
    }

    /// <summary>
    /// Initializes a handler backed by an arbitrary pattern source, such as the
    /// multi-language <see cref="LanguagePatternSource"/> that routes by the language
    /// identifier found in the caller's keywords.
    /// </summary>
    public McpProtocolHandler(IPatternSource source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    /// <summary>
    /// Processes a single raw JSON-RPC request line and returns the JSON-RPC response string,
    /// or null if the message is a notification that produces no response.
    /// </summary>
    public async Task<string?> HandleMessageAsync(string jsonLine, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(jsonLine))
        {
            return null;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(jsonLine);
        }
        catch (JsonException ex)
        {
            return CreateErrorResponse(null, -32700, $"Parse error: {ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return CreateErrorResponse(null, -32600, "Invalid Request: root must be a JSON object");
            }

            // Check JSON-RPC version if present
            if (root.TryGetProperty("jsonrpc", out var rpcVersion) && rpcVersion.GetString() != "2.0")
            {
                return CreateErrorResponse(null, -32600, "Invalid Request: jsonrpc version must be '2.0'");
            }

            JsonElement? id = null;
            if (root.TryGetProperty("id", out var idProp))
            {
                id = idProp.Clone();
            }

            if (!root.TryGetProperty("method", out var methodProp) || methodProp.ValueKind != JsonValueKind.String)
            {
                // Without method, if id is present return invalid request, otherwise ignore
                return id.HasValue ? CreateErrorResponse(id, -32600, "Invalid Request: missing method") : null;
            }

            string method = methodProp.GetString()!;
            root.TryGetProperty("params", out var paramsProp);

            try
            {
                return await DispatchMethodAsync(method, paramsProp, id, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                await Console.Error.WriteLineAsync($"[error] Method '{method}' threw exception: {ex}").ConfigureAwait(false);
                return id.HasValue ? CreateErrorResponse(id, -32603, $"Internal error: {ex.Message}") : null;
            }
        }
    }

    private async Task<string?> DispatchMethodAsync(string method, JsonElement @params, JsonElement? id, CancellationToken ct)
    {
        switch (method)
        {
            case "initialize":
                return HandleInitialize(id);

            case "notifications/initialized":
            case "initialized":
                // Standard MCP notifications: no response returned
                return null;

            case "ping":
                return HandlePing(id);

            case "tools/list":
                return HandleToolsList(id);

            case "tools/call":
                return await HandleToolsCallAsync(@params, id, ct).ConfigureAwait(false);

            default:
                if (id.HasValue)
                {
                    return CreateErrorResponse(id, -32601, $"Method not found: '{method}'");
                }
                return null;
        }
    }

    private static string HandleInitialize(JsonElement? id)
    {
        var resultObj = new JsonObject
        {
            ["protocolVersion"] = McpConstants.ProtocolVersion,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject
                {
                    ["listChanged"] = false
                }
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = McpConstants.ServerName,
                ["version"] = McpConstants.ServerVersion
            },
            ["instructions"] = McpConstants.Instructions
        };

        return CreateSuccessResponse(id, resultObj);
    }

    private static string HandlePing(JsonElement? id)
    {
        return CreateSuccessResponse(id, new JsonObject());
    }

    private static string HandleToolsList(JsonElement? id)
    {
        var toolObj = new JsonObject
        {
            ["name"] = McpConstants.ToolName,
            ["title"] = McpConstants.ToolTitle,
            ["description"] = McpConstants.ToolDescription,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["keywords"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "string"
                        },
                        ["description"] = "The step's technical core as a list of terms, e.g. ['trytohexstring', 'span'] or ['asyncio', 'await']. A language identifier in the list is dropped from the search query."
                    },
                    ["language"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = BuildLanguageEnum(),
                        ["description"] = "Optional knowledge base selector: dotnet, python, rust, angular, or typescript (common spellings such as C#, .NET, py, ts, rs are accepted). When supplied and recognized it wins over any language identifier in keywords; when omitted or unrecognized the language is read from the keywords, defaulting to dotnet."
                    }
                },
                ["required"] = new JsonArray { "keywords" }
            },
            ["annotations"] = new JsonObject
            {
                ["readOnlyHint"] = true,
                ["idempotentHint"] = true
            }
        };

        var resultObj = new JsonObject
        {
            ["tools"] = new JsonArray { toolObj }
        };

        return CreateSuccessResponse(id, resultObj);
    }

    private static JsonArray BuildLanguageEnum()
    {
        var languages = new JsonArray();
        foreach (string language in LanguageRouter.Languages)
        {
            languages.Add(language);
        }

        return languages;
    }

    private async Task<string> HandleToolsCallAsync(JsonElement @params, JsonElement? id, CancellationToken ct)
    {
        if (@params.ValueKind != JsonValueKind.Object)
        {
            return CreateErrorResponse(id, -32602, "Invalid params: expected object");
        }

        if (!@params.TryGetProperty("name", out var nameProp) || nameProp.GetString() != McpConstants.ToolName)
        {
            string requestedName = nameProp.ValueKind == JsonValueKind.String ? nameProp.GetString()! : "unknown";
            return CreateErrorResponse(id, -32602, $"Unknown tool: '{requestedName}'. Expected '{McpConstants.ToolName}'");
        }

        var keywordsList = new List<string>();
        string? language = null;
        if (@params.TryGetProperty("arguments", out var argsProp) && argsProp.ValueKind == JsonValueKind.Object)
        {
            // An explicit `language` argument is honored whenever it carries a recognized value;
            // an absent or unrecognized one falls back to the language identifier in the keywords.
            if (argsProp.TryGetProperty("language", out var langProp) && langProp.ValueKind == JsonValueKind.String)
            {
                language = langProp.GetString();
            }

            if (argsProp.TryGetProperty("keywords", out var kwProp))
            {
                if (kwProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var elem in kwProp.EnumerateArray())
                    {
                        if (elem.ValueKind == JsonValueKind.String)
                        {
                            var s = elem.GetString();
                            if (!string.IsNullOrWhiteSpace(s))
                            {
                                keywordsList.Add(s.Trim());
                            }
                        }
                    }
                }
                else if (kwProp.ValueKind == JsonValueKind.String)
                {
                    var s = kwProp.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                    {
                        keywordsList.Add(s.Trim());
                    }
                }
            }
        }

        var result = await _source.SearchAsync(keywordsList, language, 10, ct).ConfigureAwait(false);
        string formattedText = QueryFormatter.FormatPatternOutput(result.Matches, keywordsList, result.Label);

        var contentArray = new JsonArray
        {
            new JsonObject
            {
                ["type"] = "text",
                ["text"] = formattedText
            }
        };

        var resultObj = new JsonObject
        {
            ["content"] = contentArray
        };

        return CreateSuccessResponse(id, resultObj);
    }

    private static string CreateSuccessResponse(JsonElement? id, JsonNode result)
    {
        var response = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id.HasValue ? JsonNode.Parse(id.Value.GetRawText()) : null,
            ["result"] = result
        };

        return response.ToJsonString();
    }

    private static string CreateErrorResponse(JsonElement? id, int code, string message)
    {
        var errorObj = new JsonObject
        {
            ["code"] = code,
            ["message"] = message
        };

        var response = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id.HasValue ? JsonNode.Parse(id.Value.GetRawText()) : null,
            ["error"] = errorObj
        };

        return response.ToJsonString();
    }
}
