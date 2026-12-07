using ConsoleAppFramework;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using MySync.Application.Abstractions.Environment;
using MySync.Application.Abstractions.State;
using MySync.Application.Session;
using MySync.Application.Shares.Preview;
using MySync.Cli.Hosting;
using MySync.Cli.Rendering;
using MySync.Domain.Session;
using MySync.Domain.Shares;
using MySync.Tui.Rendering;
using MySync.Tui.Runtime;
using MySync.Tui.State;
using MySync.Tui.Terminal;
using SharedKernel;

namespace MySync.Cli.Commands;

/// <summary>
/// <c>mysync tui</c> (CLAUDE.md §10d): the start-up checks, then the terminal interface over this
/// folder's session. Holds no screen code: everything on screen is <c>MySync.Tui</c>'s.
/// </summary>
internal sealed class TuiCommands(CommandRunner runner, IServiceProvider services, SwitchableLogSink logSink)
{
    /// <summary>
    /// Open the terminal interface for this folder, which must already be a share ('mysync init'
    /// or 'mysync clone' first): every file's status; rescan, sync, conflicts and push, with live progress.
    /// </summary>
    /// <param name="ascii">Draw with ASCII symbols only (automatic when the output isn't UTF-8).</param>
    /// <param name="noColor">No colours (NO_COLOR does the same); bold and reverse video only.</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("tui")]
    public Task<int> Tui(bool ascii = false, bool noColor = false, CancellationToken cancellationToken = default) =>
        runner.RunAsync(async () =>
        {
            if (Console.IsInputRedirected || Console.IsOutputRedirected)
            {
                return runner.Fail(TuiErrors.NotATerminal());
            }

            if (Console.WindowWidth < 80 || Console.WindowHeight < 24)
            {
                return runner.Fail(TuiErrors.TooSmall(Console.WindowWidth, Console.WindowHeight));
            }

            Result settings = runner.CheckStorage();
            if (settings.IsFailure)
            {
                return runner.Fail(settings.Error);
            }

            // One interface per folder.
            Result<IHeldInterfaceLock> locked = await services.GetRequiredService<IInterfaceLock>().AcquireAsync(InterfaceKind.Tui, cancellationToken);
            if (locked.IsFailure)
            {
                return runner.Fail(locked.Error);
            }

            await using IHeldInterfaceLock held = locked.Value;

            Result<FolderPreview> folder = await runner.QueryAsync<PreviewFolderQuery, FolderPreview>(new PreviewFolderQuery(CountFiles: false), cancellationToken);
            if (folder.IsFailure)
            {
                return runner.Fail(folder.Error);
            }

            if (folder.Value.ShareId is null)
            {
                return runner.Fail(ShareErrors.NotAShare());
            }

            return await RunScreenAsync(ascii, noColor, cancellationToken);
        }, cancellationToken);

    /// <summary>Where <c>g</c> saves the share's version of a file unless changed: the Downloads folder when it exists, else home.</summary>
    private static string DownloadFolder(string home)
    {
        string downloads = Path.Combine(home, "Downloads");
        return Directory.Exists(downloads) ? downloads : home;
    }

    private async Task<int> RunScreenAsync(bool ascii, bool noColor, CancellationToken cancellationToken)
    {
        IMachineIdentity machine = services.GetRequiredService<IMachineIdentity>();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        ColorDepth colors = TerminalDetection.Colors(Environment.GetEnvironmentVariable, noColor, OperatingSystem.IsWindows());
        TuiOptions options = new(
            ascii || !TerminalDetection.Unicode(Console.OutputEncoding),
            colors,
            Environment.CurrentDirectory,
            machine.HostName,
            machine.Name,
            SyncCommands.LargeFileCount,
            SyncCommands.LargeTotalBytes,
            [],
            DownloadFolder(home),
            home);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true; // the terminal is given back first
            stop.Cancel();
        });

        using SwitchableLogSink.Capture log = logSink.Hold();
        await using IFolderSession session = services.GetRequiredService<IFolderSession>();
        TuiRuntime runtime = new(new AnsiTerminal(new SystemConsole(), colors), session, options, TimeProvider.System, log.Drain);
        return await runtime.RunAsync(stop.Token);
    }
}
