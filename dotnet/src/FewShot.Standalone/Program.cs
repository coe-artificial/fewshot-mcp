namespace FewShot.Standalone;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        if (!StandaloneOptions.TryParse(args, out var options, out var errorMessage, out bool isHelpRequested))
        {
            if (isHelpRequested)
            {
                PrintUsage();
                return 0;
            }

            await Console.Error.WriteLineAsync($"Error: {errorMessage}");
            PrintUsage();
            return 1;
        }

        try
        {
            await StandaloneQueryRunner.RunAsync(options, Console.Out);
            return 0;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync($"Error executing pattern search: {ex.Message}");
            return 1;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            FewShot.Standalone - CLI tool for retrieving multi-language few-shot patterns

            Usage:
              FewShot.Standalone [options] <keywords...>
              FewShot.Standalone -k <keywords...> [options]

            Arguments:
              <keywords...>                 Keywords to search for. Include exactly one language identifier
                                            (dotnet, python, rust, angular, typescript) to select the
                                            knowledge base; the rest are the query terms. Omit it and the
                                            query defaults to dotnet.
                                            E.g. python asyncio await   |   dotnet trytohexstring span

            Options:
              --json <payload>              Tool arguments as JSON, the same shape an MCP client sends:
                                            {"keywords": ["asyncio", "await"], "language": "python"}.
                                            `language` selects the knowledge base; when absent (or not a
                                            supported language) it is read from a language token in
                                            `keywords`, defaulting to dotnet.
              -k, --keywords <keywords...>  Explicit list of keywords (e.g. -k dotnet span trytohexstring)
              -b, --base-dir <dir>          Directory of per-language databases dotnet.db/python.db/rust.db/
                                            angular.db/typescript.db, tables {lang}_patterns (default: the executable's directory)
              -d, --db, --db-path <path>    Path to a single SQLite database file, overriding the per-language
                                            file selected from the base dir (default: ./data/dotnet.db)
              -t, --table, --table-name <n> SQLite FTS5 virtual table name (default: {lang}_patterns of the
                                            detected language, or dotnet_patterns when -d is given explicitly)
              -l, --limit <n>               Maximum number of pattern matches to retrieve (default: 8)
              -h, --help, -?, /?            Show this help and usage documentation

            Examples:
              dotnet run --project src/FewShot.Standalone -- --json '{"keywords":["asyncio","await"],"language":"python"}'
              dotnet run --project src/FewShot.Standalone -- python asyncio await
              dotnet run --project src/FewShot.Standalone -- dotnet trytohexstring span
              dotnet run --project src/FewShot.Standalone -- -k rust trait lifetimes -l 5
              dotnet run --project src/FewShot.Standalone -- -b ./data angular signals observable
              dotnet run --project src/FewShot.Standalone -- --db-path ./custom.db frozen dictionary
            """);
    }
}
