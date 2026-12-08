using ConsoleAppFramework;
using MySync.Application.Sync.Push;
using MySync.Cli.Rendering;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Cli.Commands;

/// <summary><c>mysync push</c> (CLAUDE.md §10b): a one-way, add-only upload for collecting data from servers.</summary>
internal sealed class PushCommands(CommandRunner runner)
{
    private static readonly Error PushNeedsShare = Error.Validation(
        "Cli.PushNeedsShare", "Name the share to push into: mysync push <name|shareId> [<path>...]");

    private static readonly Error StdinTwice = Error.Validation(
        "Cli.StdinTwice", "--stdin can be given once: standard input is one stream, pushed as one file.");

    private static readonly Error StdinIsATerminal = Error.Validation(
        "Cli.StdinIsATerminal",
        "--stdin reads standard input, but it is a terminal, and mysync never waits for typing. Pipe a command into it: journalctl -u app | mysync push <share> --stdin journal.txt");

    /// <summary>
    /// Upload files into a new folder (host/UTC time) of an existing share. Never downloads,
    /// deletes or conflicts, and keeps no state on this machine.
    /// </summary>
    /// <param name="share">The share, by name or ID.</param>
    /// <param name="paths">Files and folders to push (default: this folder's contents).</param>
    /// <param name="host">The host folder's name (default: this machine's name).</param>
    /// <param name="create">Create the share (by name) if it doesn't exist.</param>
    /// <param name="noCompress">With --create: a share this push creates stores its files as they are (new shares are compressed by default).</param>
    /// <param name="compress">Deprecated: compression is the default. Accepted, with a warning.</param>
    /// <param name="noInfo">Don't add _mysync-push.json (where the data came from) to the folder.</param>
    /// <param name="dryRun">-n, Read the files and show what would be pushed, without uploading anything.</param>
    /// <param name="force">Allow the home folder or a drive root as a source.</param>
    /// <param name="updatedSince">Only files modified since: a duration (30m, 2h, 1d, 1w), a time (2026-11-23T04:00:00Z), or last (since this host's previous push).</param>
    /// <param name="include">Only files matching this pattern (.mysyncignore syntax, against the path under the target folder); repeatable.</param>
    /// <param name="exclude">Leave out files matching this pattern; repeatable; wins over --include.</param>
    /// <param name="maxSize">Leave out files larger than this (500MB, 1.5GB; 1 KB = 1024 B).</param>
    /// <param name="stdin">Push standard input as this file in the push folder, e.g. journalctl -u app | mysync push logs --stdin journal.txt. With no paths, only that file is pushed.</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("push")]
    public Task<int> Push(
        [Argument] string? share = null,
        string? host = null,
        bool create = false,
        bool noCompress = false,
        bool noInfo = false,
        bool dryRun = false,
        bool force = false,
        string? updatedSince = null,
        string[]? include = null,
        string[]? exclude = null,
        string? maxSize = null,
        string[]? stdin = null,
        [Hidden] bool compress = false,
        CancellationToken cancellationToken = default,
        [Argument] params string[] paths) =>
        runner.RunAsync(async () =>
        {
            if (share is null)
            {
                return runner.Fail(PushNeedsShare);
            }

            if (CompressionOption.BothGiven(compress, noCompress))
            {
                return runner.Fail(CompressionOption.Conflict);
            }

            if (stdin is { Length: > 1 })
            {
                return runner.Fail(StdinTwice);
            }

            // Never wait for typing: a terminal on standard input is a mistake, said at once.
            string? stdinName = stdin is [{ } given] ? given : null;
            if (stdinName is not null && !Console.IsInputRedirected)
            {
                return runner.Fail(StdinIsATerminal);
            }

            Result<ShareReference> reference = ShareReference.Parse(share);
            if (reference.IsFailure)
            {
                return runner.Fail(reference.Error);
            }

            Result settings = runner.CheckStorage();
            if (settings.IsFailure)
            {
                return runner.Fail(settings.Error);
            }

            PushCommand command = new(reference.Value, paths, host, create, !noInfo, dryRun, force, runner.Options.Parallel)
            {
                UpdatedSince = updatedSince,
                Include = include ?? [],
                Exclude = exclude ?? [],
                MaxSize = maxSize,
                Compression = CompressionOption.Setting(compress, noCompress),
                StdinName = stdinName,
            };
            await using Stream? input = stdinName is null ? null : Console.OpenStandardInput();
            command = command with { StandardInput = input };
            Result<PushReport> pushed = await SyncProgressDisplay.RunAsync(runner.Options, progress =>
                runner.SendAsync<PushCommand, PushReport>(command with { Progress = progress }, cancellationToken));
            if (pushed.IsFailure && compress && !runner.Options.Json)
            {
                ConsoleOutput.Warn(CompressionOption.NoLongerNeeded);
            }

            if (pushed.IsFailure)
            {
                int failed = runner.Fail(pushed.Error);
                if (!runner.Options.Json && pushed.Error.Code is "Shares.NotFound" or "Shares.NameNotFound")
                {
                    string name = reference.Value.Name?.Value ?? "<name>";
                    ConsoleOutput.Info($"Create it with: mysync push {name} --create, or mysync init --name {name} in a folder");
                }

                return failed;
            }

            PushReport report = compress ? WithCompressWarning(pushed.Value) : pushed.Value;
            int exitCode = ExitCodeOf(report);
            if (runner.Options.Json)
            {
                return JsonOutput.Write(report, exitCode);
            }

            PushReportView.Render(report);
            return exitCode;
        }, cancellationToken);

    /// <summary>
    /// The deprecated <c>--compress</c>'s one warning, unless the push went into an existing share with
    /// compression off: that already has its own ("Turn it on with: mysync compression on …").
    /// </summary>
    internal static PushReport WithCompressWarning(PushReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        bool shareWarned = !report.Created && report.Compression == Domain.Manifests.CompressionSetting.None;
        return shareWarned ? report : report with { Warnings = report.Warnings.Add(CompressionOption.NoLongerNeeded) };
    }

    /// <summary>A push never has conflicts or trips the mass-delete guard: 0, or 9 if paths were skipped.</summary>
    internal static int ExitCodeOf(PushReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.Skipped.IsEmpty ? ExitCodes.Success : ExitCodes.PathsSkipped;
    }
}
