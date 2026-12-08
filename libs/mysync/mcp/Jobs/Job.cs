using System.Text.Json;
using MySync.JsonContract;
using SharedKernel;

namespace MySync.Mcp.Jobs;

/// <summary>A job's state: <c>running</c> until it ends <c>finished</c>, <c>failed</c> or <c>cancelled</c>.</summary>
internal enum JobState
{
    Running,
    Finished,
    Failed,
    Cancelled,
}

/// <summary>
/// One transfer running in the background of this connector (CLAUDE.md §10h): its tool, the folder it
/// works in (one job per folder), its progress, and when it ends its outcome, the tool's own result.
/// </summary>
internal sealed class Job(string id, string tool, string? folder, DateTimeOffset startedUtc) : IDisposable
{
    private readonly TaskCompletionSource<Result<JsonElement>> _outcome = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _gate = new();
    private JobState _state = JobState.Running;
    private DateTimeOffset? _finishedUtc;
    private JsonElement? _resultJson;

    public string Id { get; } = id;

    public string Tool { get; } = tool;

    /// <summary>The folder it works in (canonical), or <c>null</c> for one that writes no folder (push).</summary>
    public string? Folder { get; } = folder;

    public DateTimeOffset StartedUtc { get; } = startedUtc;

    public JobProgress Progress { get; } = new();

    public CancellationTokenSource Cancellation { get; } = new();

    /// <summary>The tool's result once it ended: the report, or the error (a cancelled job: <c>Mcp.JobCancelled</c>).</summary>
    public Task<Result<JsonElement>> Outcome => _outcome.Task;

    /// <summary>The work itself; completes once the outcome is set.</summary>
    public Task Running { get; set; } = Task.CompletedTask;

    public JobState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public bool IsRunning => State == JobState.Running;

    /// <summary>Ends the job. <paramref name="resultJson"/> is what <c>job_status</c> shows: the report, or the failure document.</summary>
    public void End(JobState state, Result<JsonElement> outcome, JsonElement resultJson, DateTimeOffset finishedUtc)
    {
        lock (_gate)
        {
            _state = state;
            _finishedUtc = finishedUtc;
            _resultJson = resultJson;
        }

        _outcome.TrySetResult(outcome);
    }

    public JobJson ToJson(bool withResult)
    {
        lock (_gate)
        {
            return new JobJson(
                Id,
                Tool,
                _state switch
                {
                    JobState.Running => "running",
                    JobState.Finished => "finished",
                    JobState.Failed => "failed",
                    _ => "cancelled",
                },
                JsonDocuments.Utc(StartedUtc),
                _finishedUtc is { } finished ? JsonDocuments.Utc(finished) : null,
                Progress.Snapshot(),
                withResult ? _resultJson : null);
        }
    }

    public void Dispose() => Cancellation.Dispose();
}
