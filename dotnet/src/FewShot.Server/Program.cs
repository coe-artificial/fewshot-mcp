using System.Runtime.InteropServices;
using System.Text;
using FewShot.Core.Database;
using FewShot.Core.Routing;

namespace FewShot.Server;

internal static class Program
{
    private const string DefaultTableName = "dotnet_patterns";

    public static async Task<int> Main(string[] args)
    {
        // Set up Console UTF-8 encoding without BOM
        var utf8WithoutBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Console.InputEncoding = utf8WithoutBom;
        Console.OutputEncoding = utf8WithoutBom;

        // Defaults to the executable's own directory so a published server loads its
        // {language}.db files from its running location unless --data-dir overrides it.
        string? dataDir = null;
        string dbPath = string.Empty;
        string tableName = DefaultTableName;
        bool singleDbMode = false;

        for (int i = 0; i < args.Length; i++)
        {
            if ((args[i] == "--db-path" || args[i] == "-d") && i + 1 < args.Length)
            {
                dbPath = args[++i];
                singleDbMode = true;
            }
            else if ((args[i] == "--data-dir" || args[i] == "-b") && i + 1 < args.Length)
            {
                dataDir = args[++i];
            }
            else if ((args[i] == "--table-name" || args[i] == "-t") && i + 1 < args.Length)
            {
                tableName = args[++i];
            }
            else if (args[i] == "--help" || args[i] == "-h")
            {
                await Console.Error.WriteLineAsync(
                    "Usage: FewShot.Server [-b|--data-dir <dir>] [-d|--db-path <path>] [-t|--table-name <name>]\n" +
                    "  -b, --data-dir <dir>     Directory of per-language databases dotnet.db/python.db/rust.db/angular.db/typescript.db (default: the executable's directory).\n" +
                    "  -d, --db-path <path>     Serve a single database file instead of routing queries by the language token.\n" +
                    "  -t, --table-name <name>  FTS5 table name (default: dotnet_patterns; used with -d).\n" +
                    "Without -d, each query routes to {language}.db / {language}_patterns by the language token in its keywords.").ConfigureAwait(false);
                return 0;
            }
        }

        // No --data-dir given: load databases from the executable's running location
        // (AppContext.BaseDirectory) so a published server finds {language}.db next to it.
        if (dataDir is null)
        {
            dataDir = AppContext.BaseDirectory;
        }

        // Setup cancellation for SIGINT (Ctrl+C) and SIGTERM
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true; // suppress default immediate termination; let async loop exit gracefully
            cts.Cancel();
        };

        PosixSignalRegistration? sigtermRegistration = null;
        try
        {
            sigtermRegistration = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => cts.Cancel());
        }
        catch (PlatformNotSupportedException)
        {
            // Ignore on platforms without POSIX SIGTERM support
        }

        try
        {
            await using IPatternSource source = singleDbMode
                ? new SinglePatternSource(new PatternDb(dbPath, tableName), ownsDb: true)
                : new LanguagePatternSource(dataDir);

            await Console.Error.WriteLineAsync(
                singleDbMode
                    ? $"Starting {McpConstants.ServerName} v{McpConstants.ServerVersion} (STDIO), single-db: {dbPath}, table: {tableName}"
                    : $"Starting {McpConstants.ServerName} v{McpConstants.ServerVersion} (STDIO), multi-language routing active, data-dir: {dataDir}")
                .ConfigureAwait(false);

            var handler = new McpProtocolHandler(source);

            var ct = cts.Token;
            while (!ct.IsCancellationRequested)
            {
                string? line;
                try
                {
                    line = await Console.In.ReadLineAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }

                if (line is null)
                {
                    // End of stream (STDIN closed by client)
                    break;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                string? response;
                try
                {
                    response = await handler.HandleMessageAsync(line, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    await Console.Error.WriteLineAsync($"[error] Error handling message: {ex.Message}").ConfigureAwait(false);
                    continue;
                }

                if (response is not null)
                {
                    await Console.Out.WriteLineAsync(response).ConfigureAwait(false);
                    await Console.Out.FlushAsync(ct).ConfigureAwait(false);
                }
            }

            await Console.Error.WriteLineAsync($"{McpConstants.ServerName} shut down gracefully.").ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            await Console.Error.WriteLineAsync($"{McpConstants.ServerName} shut down via cancellation.").ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync($"[fatal] Fatal server error: {ex}").ConfigureAwait(false);
            return 1;
        }
        finally
        {
            sigtermRegistration?.Dispose();
        }
    }
}
