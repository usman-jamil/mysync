using System.Text.Json;
using MySync.Mcp.Jobs;
using SharedKernel;

namespace MySync.Mcp.Tools;

/// <summary>The tools for this connector's jobs: long transfers that run on after their tool call returned (CLAUDE.md §10h).</summary>
internal static class JobTools
{
    public const int MaxWaitSeconds = 30;

    /// <summary>How long <c>cancel_job</c> waits for the job to stop before answering.</summary>
    private static readonly TimeSpan CancelWait = TimeSpan.FromSeconds(10);

    public static ToolDefinition JobStatus { get; } = new(
        "job_status",
        "A job's progress",
        "The state of a job a transfer tool started (share_folder, sync_folder, clone_share, pull, push): running, finished, failed or cancelled; " +
        "its progress (phase, files and bytes done and in all, the current file); and once it has ended, in result, the same report the tool would have returned. " +
        $"wait_seconds (up to {MaxWaitSeconds}) waits for the job to end first, so poll with it rather than calling again at once. " +
        "Cancelling this call stops only the waiting, never the job: cancel_job does that.",
        Schema.Object(
            ["job"],
            Schema.String("job", "The job's ID, as the tool that started it returned it."),
            Schema.Integer("wait_seconds", 0, MaxWaitSeconds, 0, "Wait up to this long for the job to end before answering.")),
        ToolEffect.ReadOnly,
        Idempotent: true,
        async (call, cancellationToken) =>
        {
            Result<string> id = call.Arguments.RequiredString("job");
            Result<int> wait = call.Arguments.OptionalInt("wait_seconds", 0, 0, MaxWaitSeconds);
            if (Checks.First(id, wait) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            Result<Job> job = call.Jobs.Find(id.Value);
            if (job.IsFailure)
            {
                return Result.Failure<JsonElement>(job.Error);
            }

            await Transfers.WaitAsync(call, job.Value, TimeSpan.FromSeconds(wait.Value), cancellationToken);
            return Json(job.Value, withResult: true);
        });

    public static ToolDefinition ListJobs { get; } = new(
        "list_jobs",
        "List jobs",
        "Every job of this connector, newest first, with its state and progress (job_status gives a job's result). Jobs live as long as the connector does; " +
        $"the newest {JobManager.MaxKept} are kept.",
        Schema.Object([]),
        ToolEffect.ReadOnly,
        Idempotent: true,
        (call, _) => Task.FromResult(Result.Success(McpJson.Element(
            new JobListJson([.. call.Jobs.List().Select(job => job.ToJson(withResult: false))]),
            McpDocumentsContext.Relaxed.JobListJson))));

    public static ToolDefinition CancelJob { get; } = new(
        "cancel_job",
        "Cancel a job",
        "Cancels a running job safely, as Ctrl+C cancels a mysync command: nothing half-done is committed, and running the same tool again " +
        "continues where it stopped. Waits briefly for the job to stop, then returns its state. A job that has already ended is left as it is.",
        Schema.Object(["job"], Schema.String("job", "The job's ID.")),
        ToolEffect.Changes,
        Idempotent: true,
        async (call, cancellationToken) =>
        {
            Result<string> id = call.Arguments.RequiredString("job");
            if (id.IsFailure)
            {
                return Result.Failure<JsonElement>(id.Error);
            }

            Result<Job> job = await call.Jobs.CancelAsync(id.Value);
            if (job.IsFailure)
            {
                return Result.Failure<JsonElement>(job.Error);
            }

            await JobManager.WaitAsync(job.Value, CancelWait, cancellationToken);
            return Json(job.Value, withResult: true);
        });

    private static Result<JsonElement> Json(Job job, bool withResult) =>
        McpJson.Element(job.ToJson(withResult), McpDocumentsContext.Relaxed.JobJson);
}
