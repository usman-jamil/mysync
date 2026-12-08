using ConsoleAppFramework;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySync.Application.Abstractions.FileSystem;
using MySync.Cli.Rendering;
using MySync.Mcp;
using SharedKernel;
using Spectre.Console;

namespace MySync.Cli.Commands;

/// <summary>
/// <c>mysync mcp</c> (CLAUDE.md §10h): the storage check, then <c>MySync.Mcp</c>'s connector over
/// standard input and output until the input ends or SIGTERM. Holds no tool code.
/// </summary>
internal sealed class McpCommands(CommandRunner runner, IServiceProvider services, ILoggerFactory loggers)
{
    /// <summary>
    /// Run mysync as a local connector for Claude (Model Context Protocol over standard input and output). Started by Claude Code or Claude Desktop, not by hand; set it up with --print-config.
    /// </summary>
    /// <param name="allow">A folder the tools may read and write (repeatable; also MYSYNC_MCP_ALLOW). Default: the folder it starts in, unless that is a home folder or a root.</param>
    /// <param name="allowSecretValues">Let kv_get return values (they become part of the conversation).</param>
    /// <param name="readOnly">Only the tools that change nothing.</param>
    /// <param name="noDelete">Leave out delete_share.</param>
    /// <param name="printConfig">Print the setup for claude-code or claude-desktop (placeholders, never a secret), then exit.</param>
    /// <param name="jobWait">Seconds a transfer is waited for before its job is handed back (tests).</param>
    /// <param name="cancellationToken">SIGTERM or Ctrl+C.</param>
    [Command("mcp")]
    public Task<int> Mcp(
        string[]? allow = null,
        bool allowSecretValues = false,
        bool readOnly = false,
        bool noDelete = false,
        string? printConfig = null,
        [Hidden] int jobWait = 0,
        CancellationToken cancellationToken = default) =>
        runner.RunAsync(async () =>
        {
            // The setup snippet needs no storage: it only names the variables.
            if (printConfig is not null)
            {
                return PrintConfig(printConfig);
            }

            if (jobWait is < 0 or > 20)
            {
                return runner.Fail(Domain.Mcp.McpErrors.InvalidJobWait());
            }

            // Settings first, before any protocol output: a client then sees the process end with
            // the usual message on stderr (its connector log) and exit 2.
            Result settings = runner.CheckStorage();
            if (settings.IsFailure)
            {
                return runner.Fail(settings.Error);
            }

            // The allowed folders, also before any protocol output: one that doesn't exist, or is a
            // home folder or a root, is a configuration error (exit 2).
            Result<McpAllowedFolders> allowed = McpAllowedFolders.Resolve(
                services.GetRequiredService<ILocalBrowser>(), [.. AllowedFromEnvironment(), .. allow ?? []], Environment.CurrentDirectory);
            if (allowed.IsFailure)
            {
                return runner.Fail(allowed.Error);
            }

            await using Stream input = Console.OpenStandardInput();
            await using Stream output = Console.OpenStandardOutput();

            // Standard output carries protocol messages and nothing else: anything else in the
            // process that writes to the console (a library, a stray Console.WriteLine, Spectre)
            // goes to stderr from here on.
            Console.SetOut(Console.Error);
            AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(Console.Error) });

            McpConnectorOptions options = new()
            {
                Version = typeof(McpCommands).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
                Allowed = allowed.Value,
                AllowSecretValues = allowSecretValues,
                ReadOnly = readOnly,
                NoDelete = noDelete,
                ExitCodeOf = ExitCodes.FromError,
                SyncExitCodeOf = SyncCommands.ExitCodeOf,
                LargeFileCount = SyncCommands.LargeFileCount,
                LargeTotalBytes = SyncCommands.LargeTotalBytes,
                Redact = CommandRunner.Redact,
            };
            if (jobWait > 0)
            {
                options = options with { JobWait = TimeSpan.FromSeconds(jobWait) };
            }

            try
            {
                await McpConnector.RunAsync(input, output, services, options, loggers, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // SIGTERM or Ctrl+C: the client is stopping us. Nothing half-done is left.
            }

            return ExitCodes.Success;
        }, cancellationToken);

    private int PrintConfig(string client)
    {
        string executable = Environment.ProcessPath is { } path && !Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? path
            : "mysync";
        bool s3 = string.Equals(Environment.GetEnvironmentVariable("MYSYNC_PROVIDER")?.Trim(), "s3", StringComparison.OrdinalIgnoreCase);
        Result<string> snippet = McpClientConfig.Build(client, executable, s3, OperatingSystem.IsWindows());
        if (snippet.IsFailure)
        {
            return runner.Fail(snippet.Error);
        }

        Console.Out.Write(snippet.Value);
        return ExitCodes.Success;
    }

    /// <summary><c>MYSYNC_MCP_ALLOW</c>: folders separated by the platform's path separator (<c>:</c>, <c>;</c> on Windows).</summary>
    private static string[] AllowedFromEnvironment() =>
        Environment.GetEnvironmentVariable("MYSYNC_MCP_ALLOW") is { Length: > 0 } list
            ? list.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
}
