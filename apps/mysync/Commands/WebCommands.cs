using System.Diagnostics;
using System.Runtime.InteropServices;
using ConsoleAppFramework;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySync.Application.Abstractions.Environment;
using MySync.Application.Abstractions.State;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Session;
using MySync.Application.Shares.Preview;
using MySync.Cli.Rendering;
using MySync.Domain.Session;
using MySync.Domain.Shares;
using MySync.LocalSiteHost.Assets;
using MySync.LocalSiteHost.Hosting;
using SharedKernel;

namespace MySync.Cli.Commands;

/// <summary>
/// <c>mysync web</c> (CLAUDE.md §10g): the start-up checks, then the local server over this folder's
/// session until Ctrl+C, SIGTERM or the page's Quit. Holds no page or route code: those are
/// <c>MySync.LocalSiteHost</c>'s and the embedded <c>mysync-local-site</c> build's.
/// </summary>
internal sealed class WebCommands(CommandRunner runner, IServiceProvider services, ILoggerFactory loggers)
{
    private static readonly TimeSpan NameLookupLimit = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Open this folder in your browser, which must already be a share ('mysync init' or 'mysync clone'
    /// first): the same as 'mysync tui', on a page served from 127.0.0.1 only. Runs until Ctrl+C.
    /// </summary>
    /// <param name="port">The local port, 1024–65535 (default: a free one).</param>
    /// <param name="noOpen">Don't open a browser; just print the link.</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("web")]
    public Task<int> Web(int? port = null, bool noOpen = false, CancellationToken cancellationToken = default) =>
        runner.RunAsync(async () =>
        {
            if (port is { } chosen && chosen is < WebErrors.MinPort or > 65535)
            {
                return runner.Fail(WebErrors.InvalidPort(chosen));
            }

            Result settings = runner.CheckStorage();
            if (settings.IsFailure)
            {
                return runner.Fail(settings.Error);
            }

            // One interface per folder, tui or web.
            Result<IHeldInterfaceLock> locked = await services.GetRequiredService<IInterfaceLock>().AcquireAsync(InterfaceKind.Web, cancellationToken);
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

            if (folder.Value.ShareId is not { } shareId)
            {
                return runner.Fail(ShareErrors.NotAShare());
            }

            ILocalSiteAssetSource assets = services.GetRequiredService<ILocalSiteAssetSource>();
            if (assets.IsPlaceholder)
            {
                return runner.Fail(WebErrors.PageMissing());
            }

            string? shareName = await FirstNameAsync(shareId, cancellationToken);
            return await ServeAsync(held, folder.Value.RootPath, shareId, shareName, assets, port ?? 0, noOpen, cancellationToken);
        }, cancellationToken);

    private async Task<int> ServeAsync(
        IHeldInterfaceLock held,
        string rootPath,
        ShareId shareId,
        string? shareName,
        ILocalSiteAssetSource assets,
        int port,
        bool noOpen,
        CancellationToken cancellationToken)
    {
        // ConsoleAppFramework cancels cancellationToken on the first Ctrl+C or SIGTERM (Program.cs gives
        // web no forced timeout); the second signal is counted here and ends at once with 130.
        using var abort = new CancellationTokenSource();
        int signals = 0;
        void OnSignal(PosixSignalContext context)
        {
            context.Cancel = true;
            if (Interlocked.Increment(ref signals) >= 2)
            {
                abort.Cancel();
            }
        }

        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnSignal);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnSignal);

        await using IFolderSession session = services.GetRequiredService<IFolderSession>();
        IMachineIdentity machine = services.GetRequiredService<IMachineIdentity>();
        string version = typeof(WebCommands).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        LocalSiteSettings siteSettings = new(
            session,
            assets,
            loggers,
            CommandRunner.Redact,
            new LocalSiteOptions(port, rootPath, shareId.ToString(), shareName, version));

        Result<LocalSiteServer> started = await LocalSiteServer.StartAsync(siteSettings, cancellationToken);
        if (started.IsFailure)
        {
            return runner.Fail(started.Error);
        }

        await using LocalSiteServer server = started.Value;
        await held.RecordPortAsync(server.Port, cancellationToken);

        string share = shareName ?? shareId.ToString();
        if (runner.Options.Json)
        {
            JsonOutput.WriteWebStarted(server.Url, server.Port, rootPath, shareId.ToString(), shareName);
        }
        else
        {
            // Plain writes, not Spectre: a terminal-wide wrap must never split the link.
            await Console.Out.WriteLineAsync($"mysync web · {TerminalText.Visible(share)}");
            await Console.Out.WriteLineAsync($"  Open:  {server.Url}");
            await Console.Out.WriteLineAsync("  Press Ctrl+C to stop.");
            await Console.Out.FlushAsync(CancellationToken.None);
        }

        OpenOrHint(server.Url, server.Port, noOpen, machine.HostName);

        Result rescan = session.Rescan();
        if (rescan.IsFailure)
        {
            ConsoleOutput.Warn(rescan.Error.Description);
        }

        // Ctrl+C, SIGTERM or the page's Quit. Closing the tab doesn't stop it; there is no idle timeout.
        var stopRequested = Task.Delay(Timeout.Infinite, cancellationToken);
        await Task.WhenAny(stopRequested, server.QuitRequested).ConfigureAwait(false);

        // A running job is cancelled safely (nothing half-done is committed), then waited for; a
        // second Ctrl+C stops waiting.
        session.Cancel();
        Task idle = session.WhenIdleAsync();
        var aborted = Task.Delay(Timeout.Infinite, abort.Token);
        if (await Task.WhenAny(idle, aborted).ConfigureAwait(false) == aborted)
        {
            return ExitCodes.Cancelled;
        }

        return ExitCodes.Success;
    }

    /// <summary>
    /// The share's first name in ordinal order, for the header; <c>null</c> (the ID is shown) when it
    /// has none, or the listing fails or takes longer than a few seconds: a name never holds the start.
    /// </summary>
    private async Task<string?> FirstNameAsync(ShareId shareId, CancellationToken cancellationToken)
    {
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bounded.CancelAfter(NameLookupLimit);
        try
        {
            await using AsyncServiceScope scope = services.CreateAsyncScope();
            Result<IReadOnlyList<AliasRecord>> names = await scope.ServiceProvider.GetRequiredService<IAliasStore>().FindByShareAsync(shareId, bounded.Token);
            return names.IsSuccess && names.Value.Count > 0
                ? names.Value.Select(alias => alias.Name.Value).Order(StringComparer.Ordinal).First()
                : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// Opens the default browser unless told not to, or when this is an SSH session (the browser would
    /// open on the other machine, if at all): then the tunnel to type is printed instead. A browser
    /// that won't start is reported, never waited for.
    /// </summary>
    private static void OpenOrHint(string url, int port, bool noOpen, string host)
    {
        if (IsSsh(Environment.GetEnvironmentVariable))
        {
            ConsoleOutput.Info($"This is an SSH session. On your own machine, run:  ssh -L {port}:127.0.0.1:{port} {host}");
            ConsoleOutput.Info("then open the link above there.");
            return;
        }

        if (noOpen)
        {
            return;
        }

        try
        {
            using var opened = Process.Start(BrowserCommand(url));
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            ConsoleOutput.Warn("Couldn't open a browser. Open the link above yourself.");
        }
    }

    internal static bool IsSsh(Func<string, string?> environment) =>
        !string.IsNullOrEmpty(environment("SSH_CONNECTION")) || !string.IsNullOrEmpty(environment("SSH_TTY"));

    private static ProcessStartInfo BrowserCommand(string url)
    {
        if (OperatingSystem.IsWindows())
        {
            return new ProcessStartInfo(url) { UseShellExecute = true };
        }

        ProcessStartInfo command = new(OperatingSystem.IsMacOS() ? "open" : "xdg-open")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        command.ArgumentList.Add(url);
        return command;
    }
}
