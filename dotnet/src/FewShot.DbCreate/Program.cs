// <copyright file="Program.cs" company="FewShot">
// Copyright (c) FewShot. All rights reserved.
// </copyright>

namespace FewShot.DbCreate;

internal static class Program
{
    private const string DefaultInputFile = "./data/dotnet_patterns.jsonl";
    private const string DefaultDbPath = "./data/patterns.db";
    private const string DefaultTableName = "dotnet_patterns";

    public static async Task<int> Main(string[] args)
    {
        if (IsHelpRequested(args))
        {
            PrintUsage();
            return 0;
        }

        string inputFile = DefaultInputFile;
        string dbPath = DefaultDbPath;
        string tableName = DefaultTableName;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];

            if (arg is "-i" or "--input" or "--input-file")
            {
                if (i + 1 < args.Length)
                {
                    inputFile = args[++i];
                }
                else
                {
                    await Console.Error.WriteLineAsync("Error: Missing argument value for --input-file.");
                    return 1;
                }
            }
            else if (arg is "-d" or "--db" or "--db-path")
            {
                if (i + 1 < args.Length)
                {
                    dbPath = args[++i];
                }
                else
                {
                    await Console.Error.WriteLineAsync("Error: Missing argument value for --db-path.");
                    return 1;
                }
            }
            else if (arg is "-t" or "--table" or "--table-name")
            {
                if (i + 1 < args.Length)
                {
                    tableName = args[++i];
                }
                else
                {
                    await Console.Error.WriteLineAsync("Error: Missing argument value for --table-name.");
                    return 1;
                }
            }
            else if (arg.StartsWith("--input-file=", StringComparison.OrdinalIgnoreCase))
            {
                inputFile = arg["--input-file=".Length..];
            }
            else if (arg.StartsWith("--db-path=", StringComparison.OrdinalIgnoreCase))
            {
                dbPath = arg["--db-path=".Length..];
            }
            else if (arg.StartsWith("--table-name=", StringComparison.OrdinalIgnoreCase))
            {
                tableName = arg["--table-name=".Length..];
            }
            else if (arg.StartsWith('-'))
            {
                await Console.Error.WriteLineAsync($"Warning: Unrecognized option '{arg}' ignored.");
            }
            else
            {
                await Console.Error.WriteLineAsync($"Warning: Unexpected positional argument '{arg}' ignored.");
            }
        }

        try
        {
            await DbCreateRunner.RunAsync(inputFile, dbPath, tableName);
            return 0;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync($"Error: {ex.Message}");
            return 1;
        }
    }

    private static bool IsHelpRequested(string[] args)
    {
        return args.Any(a => a is "-h" or "--help" or "-?" or "/?");
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            FewShot.DbCreate Tool - Create SQLite FTS5 database from JSONL patterns.

            Usage:
              dotnet run --project src/FewShot.DbCreate -- [options]

            Options:
              -i, --input-file <path>   Path to raw .jsonl input (default: ./data/dotnet_patterns.jsonl)
              -d, --db-path <path>      Path to SQLite database file (default: ./data/patterns.db)
              -t, --table-name <name>   Table name for FTS5 index (default: dotnet_patterns)
              -h, --help                Show help and usage information
            """);
    }
}
