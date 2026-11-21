namespace FewShot.Server;

/// <summary>
/// Constants and metadata for the Model Context Protocol (MCP) server.
/// </summary>
public static class McpConstants
{
    public const string ServerName = "dotnet-in-context-learning";
    public const string ServerVersion = "1.0.0";
    public const string ProtocolVersion = "2024-11-05";

    public const string ToolName = "get_dotnet_patterns";
    public const string ToolTitle = "C#/.NET 10 reference pattern lookup";
    public const string ToolDescription =
        "Use this tool at EVERY reasoning, planning, and coding step: call it before writing any code, before finalizing a plan, and to validate each implementation choice. " +
        "It injects compile-ready reference patterns into working memory so code follows known-good idioms (BCL APIs, language innovations, performance patterns) instead of guesses. " +
        "Select the knowledge base with the optional `language` argument (dotnet, python, rust, angular, or typescript; common spellings such as C#, .NET, ts are accepted). " +
        "When `language` is omitted the server looks for exactly one of those identifiers in the keywords list; with neither present the query defaults to dotnet / C# .NET 10. " +
        "The keywords are the step's technical core, e.g. keywords [\"HybridCache\",\"stampede\"] with language \"dotnet\" or keywords [\"asyncio\",\"await\"] with language \"python\".";

    /// <summary>
    /// Init-level directive returned in the MCP `initialize` response so the agent
    /// sees, before anything else, that it MUST consult this tool continuously.
    /// Matches Python server INSTRUCTIONS verbatim.
    /// </summary>
    public const string Instructions = """
        You are connected to the dotnet-in-context-learning server, a retrieval-augmented memory of production-grade few-shot reference patterns spanning C# / .NET 10, Python, Rust, Angular, and TypeScript.

        MANDATORY USAGE PROTOCOL - follow at EVERY step:
        1. CALL get_dotnet_patterns before planning, before writing, and before finalizing any code covered by this server. Do this once per distinct reasoning/planning/coding step, not once per conversation.
        2. CALL get_dotnet_patterns multiple times during reasoning/planning/coding if the step's technical core changes (e.g. new APIs, new library types, new language features, new performance patterns). Each call returns authoritative reference patterns to fold into your plan and code.
        3. SELECT THE KNOWLEDGE BASE with the optional `language` argument (preferred) or, failing that, with exactly ONE language identifier among the keywords - one of dotnet, python, rust, angular, or typescript. When `language` is present it wins; when both are absent the query defaults to dotnet (C# / .NET 10).
        4. Choose the remaining keywords for the step's technical core: relevant types and APIs, language features, and concepts (e.g. keywords ["trytohexstring", "span", "utf8"] with language "dotnet", keywords ["asyncio", "await"] with language "python", keywords ["trait", "lifetimes"] with language "rust"). Pass them as a list of terms; a language identifier in the list is stripped from the search query.
        5. Fold every returned reference pattern into the step's plan and into the final code. Prefer the returned pattern's structure over ungrounded guesses when it matches the step.
        6. When a step returns "No matching {language} patterns found", proceed with standard knowledge for that language but record that no reference pattern was found for that step's keywords.

        Matches are returned as markdown sections separated by ---. Each contains a prose explanation plus a compile-ready code block. Treat them as authoritative few-shot context.
        """;
}
