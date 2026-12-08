using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MySync.Application.Abstractions.Composition;
using MySync.Mcp.Jobs;
using SharedKernel;

namespace MySync.Mcp.Tools;

/// <summary>
/// How a transfer tool runs (CLAUDE.md §10h): its work becomes a job, the call waits up to
/// <see cref="McpConnectorOptions.JobWait"/> for it, sending progress notifications when the client asked
/// for them, and answers with the job's result, or with the job's ID and progress if it is still running.
/// </summary>
internal static class Transfers
{
    /// <summary>How often a waiting call sends a progress notification (only when something changed).</summary>
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(1);

    /// <summary>Starts <paramref name="work"/> as a job in <paramref name="folder"/> (a folder-bound tool) and waits for it.</summary>
    public static async Task<Result<JsonElement>> RunAsync(
        ToolCall call,
        string? folder,
        Func<JobProgress, CancellationToken, Task<Result<JsonElement>>> work,
        CancellationToken cancellationToken)
    {
        Result<Job> started = call.Jobs.Start(call.Tool, folder, work);
        if (started.IsFailure)
        {
            return Result.Failure<JsonElement>(started.Error);
        }

        Job job = started.Value;
        await WaitAsync(call, job, call.Options.JobWait, cancellationToken);
        return job.IsRunning
            ? McpJson.Element(job.ToJson(withResult: false), McpDocumentsContext.Relaxed.JobJson)
            : await job.Outcome;
    }

    /// <summary>Waits for the job to end, at most <paramref name="timeout"/>, notifying progress meanwhile when the client asked.</summary>
    public static async Task WaitAsync(ToolCall call, Job job, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (call.NotifyProgress is not { } notify)
        {
            await JobManager.WaitAsync(job, timeout, cancellationToken);
            return;
        }

        DateTimeOffset until = DateTimeOffset.UtcNow + timeout;
        JobProgressJson? sent = null;
        while (job.IsRunning)
        {
            JobProgressJson now = job.Progress.Snapshot();
            if (now != sent)
            {
                await notify(now, cancellationToken);
                sent = now;
            }

            TimeSpan left = until - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                return;
            }

            await JobManager.WaitAsync(job, left < ProgressInterval ? left : ProgressInterval, cancellationToken);
        }
    }

    /// <summary>Runs <paramref name="work"/> with a scope of the services composed for <paramref name="folder"/> (its folder, state, lock).</summary>
    public static async Task<Result<JsonElement>> InFolderAsync(ToolCall call, string folder, Func<IServiceProvider, Task<Result<JsonElement>>> work)
    {
        await using FolderScope folderScope = call.Root.GetRequiredService<IFolderScopes>().Open(folder);
        await using AsyncServiceScope scope = folderScope.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    /// <summary>Runs <paramref name="work"/> with a scope of the connector's own services (a job outlives its call's scope).</summary>
    public static async Task<Result<JsonElement>> InRootAsync(ToolCall call, Func<IServiceProvider, Task<Result<JsonElement>>> work)
    {
        await using AsyncServiceScope scope = call.Root.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }
}
