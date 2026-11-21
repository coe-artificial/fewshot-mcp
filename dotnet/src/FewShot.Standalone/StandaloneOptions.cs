namespace FewShot.Standalone;

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using FewShot.Core.Routing;

/// <summary>
/// Encapsulates parsed options for the standalone CLI pattern search.
/// </summary>
public sealed record StandaloneOptions(
    IReadOnlyList<string> Keywords,
    string? Language = null,
    string DbPath = StandaloneOptions.DefaultDbPath,
    string TableName = StandaloneOptions.DefaultTableName,
    int Limit = StandaloneOptions.DefaultLimit,
    string BaseDir = StandaloneOptions.DefaultBaseDir)
{
    public const string DefaultDbPath = "./data/dotnet.db";
    public const string DefaultTableName = "dotnet_patterns";
    public const int DefaultLimit = 8;
    public const string DefaultBaseDir = "./data";

    private static readonly char[] TermDelimiters = [' ', ',', ';', '\t', '\r', '\n'];

    /// <summary>
    /// Attempts to parse command-line arguments into a <see cref="StandaloneOptions"/> instance.
    /// </summary>
    /// <param name="args">The command-line arguments passed to the program.</param>
    /// <param name="options">When successful, the populated options; otherwise <c>null</c>.</param>
    /// <param name="errorMessage">When parsing fails (and help was not requested), the error explanation.</param>
    /// <param name="isHelpRequested">Set to <c>true</c> if help flags were encountered.</param>
    /// <returns><c>true</c> if valid options were parsed; otherwise <c>false</c>.</returns>
    public static bool TryParse(
        string[] args,
        [NotNullWhen(true)] out StandaloneOptions? options,
        [NotNullWhen(false)] out string? errorMessage,
        out bool isHelpRequested)
    {
        options = null;
        errorMessage = null;
        isHelpRequested = false;

        if (args is null || args.Length == 0)
        {
            errorMessage = "No arguments provided.";
            return false;
        }

        string dbPath = DefaultDbPath;
        string tableName = DefaultTableName;
        int limit = DefaultLimit;
        string baseDir = DefaultBaseDir;
        bool explicitDb = false;
        bool explicitTable = false;
        bool explicitBaseDir = false;
        string? language = null;
        string? jsonPayload = null;
        var keywords = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];

            if (arg is "-h" or "--help" or "-?" or "/?")
            {
                isHelpRequested = true;
                errorMessage = "Help requested.";
                return false;
            }

            if (arg is "-d" or "--db" or "--db-path")
            {
                if (i + 1 < args.Length)
                {
                    dbPath = args[++i];
                    explicitDb = true;
                }
                else
                {
                    errorMessage = $"Missing value for option '{arg}'.";
                    return false;
                }
            }
            else if (arg.StartsWith("--db-path=", StringComparison.OrdinalIgnoreCase))
            {
                dbPath = arg["--db-path=".Length..];
                explicitDb = true;
            }
            else if (arg.StartsWith("--db=", StringComparison.OrdinalIgnoreCase))
            {
                dbPath = arg["--db=".Length..];
                explicitDb = true;
            }
            else if (arg is "-t" or "--table" or "--table-name")
            {
                if (i + 1 < args.Length)
                {
                    tableName = args[++i];
                    explicitTable = true;
                }
                else
                {
                    errorMessage = $"Missing value for option '{arg}'.";
                    return false;
                }
            }
            else if (arg.StartsWith("--table-name=", StringComparison.OrdinalIgnoreCase))
            {
                tableName = arg["--table-name=".Length..];
                explicitTable = true;
            }
            else if (arg.StartsWith("--table=", StringComparison.OrdinalIgnoreCase))
            {
                tableName = arg["--table=".Length..];
                explicitTable = true;
            }
            else if (arg is "-b" or "--base-dir")
            {
                if (i + 1 < args.Length)
                {
                    baseDir = args[++i];
                    explicitBaseDir = true;
                }
                else
                {
                    errorMessage = $"Missing value for option '{arg}'.";
                    return false;
                }
            }
            else if (arg.StartsWith("--base-dir=", StringComparison.OrdinalIgnoreCase))
            {
                baseDir = arg["--base-dir=".Length..];
                explicitBaseDir = true;
            }
            else if (arg is "-l" or "--limit")
            {
                if (i + 1 < args.Length && int.TryParse(args[++i], out int parsedLimit) && parsedLimit > 0)
                {
                    limit = parsedLimit;
                }
                else
                {
                    errorMessage = $"Option '{arg}' requires a positive integer limit.";
                    return false;
                }
            }
            else if (arg.StartsWith("--limit=", StringComparison.OrdinalIgnoreCase))
            {
                string val = arg["--limit=".Length..];
                if (int.TryParse(val, out int parsedLimit) && parsedLimit > 0)
                {
                    limit = parsedLimit;
                }
                else
                {
                    errorMessage = "Option '--limit' requires a positive integer limit.";
                    return false;
                }
            }
            else if (arg is "--json")
            {
                if (i + 1 < args.Length)
                {
                    jsonPayload = args[++i];
                }
                else
                {
                    errorMessage = $"Missing value for option '{arg}'.";
                    return false;
                }
            }
            else if (arg.StartsWith("--json=", StringComparison.OrdinalIgnoreCase))
            {
                jsonPayload = arg["--json=".Length..];
            }
            else if (arg is "-k" or "--keywords")
            {
                int startCount = keywords.Count;
                while (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                {
                    AddKeywords(keywords, args[++i]);
                }

                if (keywords.Count == startCount)
                {
                    errorMessage = $"Missing keyword terms following option '{arg}'.";
                    return false;
                }
            }
            else if (arg.StartsWith("--keywords=", StringComparison.OrdinalIgnoreCase))
            {
                string val = arg["--keywords=".Length..];
                AddKeywords(keywords, val);
            }
            else if (arg.StartsWith("-k=", StringComparison.OrdinalIgnoreCase))
            {
                string val = arg["-k=".Length..];
                AddKeywords(keywords, val);
            }
            else if (arg.StartsWith('-'))
            {
                errorMessage = $"Unrecognized option '{arg}'.";
                return false;
            }
            else
            {
                AddKeywords(keywords, arg);
            }
        }

        // A --json payload carries the same arguments an MCP client sends to the tool:
        // an optional `language` key plus `keywords`. Its keywords are merged with any
        // given on the command line, and its language is resolved exactly like the tool's.
        if (jsonPayload is not null &&
            !TryReadJsonArguments(jsonPayload, keywords, ref language, out errorMessage))
        {
            return false;
        }

        if (keywords.Count == 0)
        {
            errorMessage = "No search keywords provided.";
            return false;
        }

        // No --base-dir given: load databases from the executable's running location
        // (AppContext.BaseDirectory) so a published tool finds {language}.db next to it.
        if (!explicitBaseDir)
        {
            baseDir = AppContext.BaseDirectory;
        }

        string lang = LanguageRouter.Resolve(language, keywords);
        if (!explicitDb)
        {
            dbPath = Path.Combine(baseDir, LanguageRouter.DatabaseFile(lang));
        }

        if (!explicitTable)
        {
            tableName = explicitDb ? DefaultTableName : LanguageRouter.TableName(lang);
        }

        options = new StandaloneOptions(keywords, language, dbPath, tableName, limit, baseDir);
        return true;
    }

    /// <summary>
    /// Reads a tool-arguments JSON payload into <paramref name="keywords"/> and
    /// <paramref name="language"/>. Accepts the arguments object itself
    /// (<c>{"keywords": ["asyncio"], "language": "python"}</c>) or a full <c>tools/call</c>
    /// params envelope carrying it under <c>arguments</c>.
    /// </summary>
    private static bool TryReadJsonArguments(
        string json,
        List<string> keywords,
        ref string? language,
        [NotNullWhen(false)] out string? errorMessage)
    {
        errorMessage = null;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            errorMessage = $"Invalid --json payload: {ex.Message}";
            return false;
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                errorMessage = """Invalid --json payload: expected an object such as {"keywords": ["asyncio"], "language": "python"}.""";
                return false;
            }

            if (root.TryGetProperty("arguments", out JsonElement nested) && nested.ValueKind == JsonValueKind.Object)
            {
                root = nested;
            }

            if (root.TryGetProperty("language", out JsonElement languageElement))
            {
                if (languageElement.ValueKind != JsonValueKind.String)
                {
                    errorMessage = "Invalid --json payload: 'language' must be a string.";
                    return false;
                }

                language = languageElement.GetString();
            }

            if (root.TryGetProperty("keywords", out JsonElement keywordsElement))
            {
                switch (keywordsElement.ValueKind)
                {
                    case JsonValueKind.Array:
                        foreach (JsonElement item in keywordsElement.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String)
                            {
                                AddKeywords(keywords, item.GetString()!);
                            }
                        }

                        break;
                    case JsonValueKind.String:
                        AddKeywords(keywords, keywordsElement.GetString()!);
                        break;
                    default:
                        errorMessage = "Invalid --json payload: 'keywords' must be an array of strings or a string.";
                        return false;
                }
            }

            return true;
        }
    }

    private static void AddKeywords(List<string> list, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var terms = raw.Split(TermDelimiters, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var term in terms)
        {
            if (term.Length > 0)
            {
                list.Add(term);
            }
        }
    }
}
