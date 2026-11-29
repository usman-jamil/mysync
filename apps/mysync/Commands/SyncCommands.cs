using ConsoleAppFramework;
using MySync.Application.Shares.Preview;
using MySync.Application.Sync.Plan;
using MySync.Application.Sync.Run;
using MySync.Cli.Rendering;
using SharedKernel;
using Spectre.Console;

namespace MySync.Cli.Commands;

/// <summary>
/// <c>mysync sync</c> and <c>status</c> (CLAUDE.md §9, §10): two-way sync of a folder that is
/// already a share (made one by <c>mysync init</c> or <c>mysync clone</c>). Thin: it asks the one
/// question mysync ever asks (before a large first upload), runs the handler and renders the
/// result. Confirmation never reaches the Application layer.
/// </summary>
internal sealed class SyncCommands(CommandRunner runner)
{
    /// <summary>Above either of these, a share's first upload asks first (or needs --yes without a terminal).</summary>
    internal const int LargeFileCount = 1000;

    internal const long LargeTotalBytes = 1024L * 1024 * 1024;

    private static readonly Error ConfirmationRequired = Error.Validation(
        "Cli.ConfirmationRequired",
        $"This folder is large (over {LargeFileCount} files or {LargeTotalBytes / 1024 / 1024 / 1024} GB) and there is no terminal to confirm on. Run again with --yes to upload it.");

    // A usage error before anything about the folder: "--parallel 0" says so even where there is no share.
    private static readonly Error InvalidParallelism = Error.Validation(
        "Sync.InvalidParallelism",
        $"--parallel must be between {Application.Sync.SyncOptions.MinParallelism} and {Application.Sync.SyncOptions.MaxAllowedParallelism}.");

    /// <summary>
    /// Two-way sync this folder with its share: upload what changed here, download what changed in the share.
    /// The folder must already be a share: run 'mysync init' (a new share) or 'mysync clone' (an existing one) first.
    /// </summary>
    /// <param name="dryRun">-n, Show what would happen without changing anything.</param>
    /// <param name="noDelete">Never delete, here or in the share; deletions wait for a later run.</param>
    /// <param name="allowMassDelete">Allow deleting more than half of the files (more than 10).</param>
    /// <param name="yes">-y, Don't ask before the first upload of a large folder.</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("sync")]
    public Task<int> Sync(
        bool dryRun = false,
        bool noDelete = false,
        bool allowMassDelete = false,
        bool yes = false,
        CancellationToken cancellationToken = default) =>
        runner.RunAsync(async () =>
        {
            if (runner.Options.Parallel is < Application.Sync.SyncOptions.MinParallelism or > Application.Sync.SyncOptions.MaxAllowedParallelism)
            {
                return runner.Fail(InvalidParallelism);
            }

            Result settings = runner.CheckStorage();
            if (settings.IsFailure)
            {
                return runner.Fail(settings.Error);
            }

            // Counts only when nothing here was synced yet (no hashing): the first upload of a large folder asks first.
            Result<FolderPreview> preview = await runner.QueryAsync<PreviewFolderQuery, FolderPreview>(new PreviewFolderQuery(CountFiles: !dryRun), cancellationToken);
            if (preview.IsFailure)
            {
                return runner.Fail(preview.Error);
            }

            if (preview.Value.ShareId is null)
            {
                return runner.Fail(Domain.Shares.ShareErrors.NotAShare());
            }

            if (!dryRun && !yes && IsLarge(preview.Value))
            {
                if (!ConsoleOutput.IsInteractive || runner.Options.Json)
                {
                    return runner.Fail(ConfirmationRequired);
                }

                bool confirmed = await ConsoleOutput.Errors.ConfirmAsync(
                    $"Upload {preview.Value.FileCount} files ({ConsoleOutput.Bytes(preview.Value.TotalBytes)}) in {Markup.Escape(preview.Value.RootPath)} to the share?",
                    defaultValue: false,
                    cancellationToken);
                if (!confirmed)
                {
                    ConsoleOutput.Info("Nothing was uploaded.");
                    return ExitCodes.Cancelled;
                }
            }

            Result<SyncReport> synced = await SyncProgressDisplay.RunAsync(runner.Options, progress =>
                runner.SendAsync<RunSyncCommand, SyncReport>(new RunSyncCommand(dryRun, noDelete, allowMassDelete, runner.Options.Parallel, progress), cancellationToken));

            return Finish(synced);
        }, cancellationToken);

    /// <summary>Show what 'mysync sync' would do now, without changing anything here or in the share.</summary>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("status")]
    public Task<int> Status(CancellationToken cancellationToken = default) =>
        runner.RunAsync(async () =>
        {
            Result settings = runner.CheckStorage();
            if (settings.IsFailure)
            {
                return runner.Fail(settings.Error);
            }

            Result<SyncReport> planned = await runner.QueryAsync<GetSyncPlanQuery, SyncReport>(new GetSyncPlanQuery(), cancellationToken);
            if (planned.IsFailure)
            {
                return runner.Fail(planned.Error);
            }

            int exitCode = ExitCodeOf(planned.Value);
            if (runner.Options.Json)
            {
                return JsonOutput.Write(planned.Value, "status", exitCode);
            }

            PlanView.Render(planned.Value, runner.Options.Verbose, status: true);
            return exitCode;
        }, cancellationToken);

    /// <summary>Exit code for a finished run: conflicts (3) win over skipped paths (9).</summary>
    internal static int ExitCodeOf(SyncReport report)
    {
        if (report.Conflicts.Length > 0)
        {
            return ExitCodes.ConflictsOpen;
        }

        return report.Skipped.Length > 0 ? ExitCodes.PathsSkipped : ExitCodes.Success;
    }

    /// <summary>Above the thresholds, a first upload asks first (CLAUDE.md §9).</summary>
    internal static bool IsLarge(FolderPreview preview) =>
        preview.FirstUpload && (preview.FileCount > LargeFileCount || preview.TotalBytes > LargeTotalBytes);

    private int Finish(Result<SyncReport> result)
    {
        if (result.IsFailure)
        {
            return runner.Fail(result.Error);
        }

        SyncReport report = result.Value;
        int exitCode = ExitCodeOf(report);
        if (runner.Options.Json)
        {
            return JsonOutput.Write(report, "sync", exitCode);
        }

        if (report.DryRun)
        {
            PlanView.Render(report, runner.Options.Verbose);
        }
        else
        {
            SyncReportView.Render(report, cloned: false);
        }

        return exitCode;
    }
}
