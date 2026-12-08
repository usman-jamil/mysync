using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MySync.Domain.Mcp;
using SharedKernel;

namespace MySync.Mcp.Jobs;

/// <summary>
/// The jobs of this connector process (CLAUDE.md §10h): the transfer tools run their handlers here, in
/// the background, so a tool call never has to outlive the client's timeout. At most
/// <see cref="MaxRunning"/> at once and one per folder; finished ones are kept (the newest
/// <see cref="MaxKept"/>) until the process ends. Stopping cancels every running job and waits for it,
/// as Ctrl+C does for a sync: nothing half-done is committed.
/// </summary>
internal sealed class JobManager(Func<Error, int?, JsonElement> failureDocument, Func<string?, string> redact, ILogger logger, TimeProvider clock) : IAsyncDisposable
{
    public const int MaxRunning = 4;

    public const int MaxKept = 50;

    private readonly Lock _gate = new();
    private readonly List<Job> _jobs = [];
    private readonly CancellationTokenSource _lifetime = new();
    private bool _stopping;

    /// <summary>
    /// Starts <paramref name="work"/> as a job of <paramref name="tool"/> in <paramref name="folder"/>. It
    /// runs with the job's own token (cancelled by <c>cancel_job</c> or the connector stopping), never the
    /// tool call's: a client that cancels its request stops only the waiting.
    /// </summary>
    public Result<Job> Start(string tool, string? folder, Func<JobProgress, CancellationToken, Task<Result<JsonElement>>> work)
    {
        Job job;
        lock (_gate)
        {
            if (_stopping)
            {
                return Result.Failure<Job>(McpErrors.JobCancelled("(new)"));
            }

            List<Job> running = [.. _jobs.Where(existing => existing.IsRunning)];
            if (folder is not null && running.FirstOrDefault(existing => string.Equals(existing.Folder, folder, StringComparison.Ordinal)) is { } busy)
            {
                return Result.Failure<Job>(McpErrors.FolderBusy(folder, busy.Id));
            }

            if (running.Count >= MaxRunning)
            {
                return Result.Failure<Job>(McpErrors.TooManyJobs(MaxRunning));
            }

            job = new Job(NewId(), tool, folder, clock.GetUtcNow());
            _jobs.Add(job);
            Trim();
        }

        job.Running = Task.Run(() => RunAsync(job, work), CancellationToken.None);
        return job;
    }

    /// <summary>Every job, newest first.</summary>
    public IReadOnlyList<Job> List()
    {
        lock (_gate)
        {
            return [.. _jobs.AsEnumerable().Reverse()];
        }
    }

    public Result<Job> Find(string id)
    {
        lock (_gate)
        {
            return _jobs.FirstOrDefault(job => string.Equals(job.Id, id, StringComparison.Ordinal)) is { } job
                ? job
                : Result.Failure<Job>(McpErrors.JobNotFound(id));
        }
    }

    /// <summary>Asks a running job to stop (a finished one is left as it is).</summary>
    public async Task<Result<Job>> CancelAsync(string id)
    {
        Result<Job> found = Find(id);
        if (found.IsSuccess && found.Value.IsRunning)
        {
            await found.Value.Cancellation.CancelAsync();
        }

        return found;
    }

    /// <summary>Waits until the job ends or <paramref name="timeout"/> passes, whichever is first.</summary>
    public static async Task WaitAsync(Job job, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (timeout <= TimeSpan.Zero || !job.IsRunning)
        {
            return;
        }

        await Task.WhenAny(job.Outcome, Task.Delay(timeout, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Cancels every running job and waits for each to stop.</summary>
    public async Task StopAsync()
    {
        Task[] running;
        lock (_gate)
        {
            _stopping = true;
            running = [.. _jobs.Where(job => job.IsRunning).Select(job => job.Running)];
        }

        if (running.Length > 0)
        {
            logger.LogInformation("Stopping {Count} running job(s)", running.Length);
        }

        await _lifetime.CancelAsync();
        await Task.WhenAll(running);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _lifetime.Dispose();
        lock (_gate)
        {
            foreach (Job job in _jobs)
            {
                job.Dispose();
            }
        }
    }

    private static string NewId() => "job-" + RandomNumberGenerator.GetHexString(8, lowercase: true);

    private async Task RunAsync(Job job, Func<JobProgress, CancellationToken, Task<Result<JsonElement>>> work)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, job.Cancellation.Token);
        CancellationToken cancellationToken = linked.Token;
        logger.LogDebug("Job {Job} ({Tool}) started", job.Id, job.Tool);
        Result<JsonElement> outcome;
        JobState state;
        Exception? unexpected = null;
        try
        {
            outcome = await work(job.Progress, cancellationToken);
            state = outcome.IsSuccess ? JobState.Finished : JobState.Failed;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Any failure after the job was cancelled is the cancellation (a storage SDK cancelled mid-retry
            // throws an AggregateException, not an OperationCanceledException).
            outcome = Result.Failure<JsonElement>(McpErrors.JobCancelled(job.Id));
            state = JobState.Cancelled;
        }
        catch (Exception exception)
        {
            unexpected = exception;
            outcome = Result.Failure<JsonElement>(Error.Failure("Unexpected", redact(exception.Message)));
            state = JobState.Failed;
        }

        if (unexpected is not null)
        {
            // Never the exception itself to the log: storage SDKs can echo secrets, so only its redacted text.
            logger.LogWarning("Job {Job} ({Tool}) failed unexpectedly: {Detail}", job.Id, job.Tool, redact(unexpected.ToString()));
        }

        int? exitCode = unexpected is null ? null : 1;
        JsonElement shown = outcome.IsSuccess ? outcome.Value : failureDocument(outcome.Error, exitCode);
        job.End(state, outcome, shown, clock.GetUtcNow());
        logger.LogDebug("Job {Job} ({Tool}) ended: {State}", job.Id, job.Tool, state);
    }

    /// <summary>Drops the oldest finished jobs past <see cref="MaxKept"/>. Running ones always stay.</summary>
    private void Trim()
    {
        int excess = _jobs.Count - MaxKept;
        for (int i = 0; i < _jobs.Count && excess > 0;)
        {
            if (!_jobs[i].IsRunning)
            {
                _jobs[i].Dispose();
                _jobs.RemoveAt(i);
                excess--;
            }
            else
            {
                i++;
            }
        }
    }
}
