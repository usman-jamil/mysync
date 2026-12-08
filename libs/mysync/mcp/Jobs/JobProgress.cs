using System.Globalization;
using MySync.Application.Abstractions.Progress;
using MySync.Domain.Paths;

namespace MySync.Mcp.Jobs;

/// <summary>
/// One job's progress, as the handlers report it (<see cref="ISyncProgressReporter"/>, carried on the
/// command as the CLI's display is): the phase, files and bytes planned and done, the current file.
/// Thread-safe: transfers run in parallel.
/// </summary>
internal sealed class JobProgress : ISyncProgressReporter
{
    private readonly Lock _gate = new();
    private string? _phase;
    private int _filesTotal;
    private int _filesDone;
    private long _bytesTotal;
    private long _bytesDone;
    private string? _current;

    /// <summary>A step of the tool's own, before or between the handlers' phases (<c>preparing</c>, <c>creating the share</c>).</summary>
    public void SetPhase(string phase)
    {
        lock (_gate)
        {
            _phase = phase;
        }
    }

    public void PhaseStarted(SyncPhase phase) => SetPhase(phase switch
    {
        SyncPhase.Scanning => "scanning",
        SyncPhase.Uploading => "uploading",
        SyncPhase.Committing => "committing",
        SyncPhase.Downloading => "downloading",
        _ => "working",
    });

    public void TransfersPlanned(TransferDirection direction, int files, long bytes)
    {
        lock (_gate)
        {
            _filesTotal += files;
            _bytesTotal += bytes;
        }
    }

    public void BytesTransferred(TransferDirection direction, long bytes)
    {
        lock (_gate)
        {
            _bytesDone += bytes;
        }
    }

    public void FileTransferred(TransferDirection direction, SharePath path)
    {
        lock (_gate)
        {
            _filesDone++;
        }
    }

    public void FileStarted(TransferDirection direction, SharePath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            _current = path.Value;
        }
    }

    public JobProgressJson Snapshot()
    {
        lock (_gate)
        {
            return new JobProgressJson(_phase, _filesDone, _filesTotal, _bytesDone, _bytesTotal, _current);
        }
    }

    /// <summary>One line for a progress notification: <c>uploading · 3 of 14 files · 1.2 MB of 4.0 MB · docs/a.md</c>.</summary>
    public static string Describe(JobProgressJson progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        List<string> parts = [progress.Phase ?? "starting"];
        if (progress.FilesTotal > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{progress.FilesDone} of {progress.FilesTotal} files"));
        }

        if (progress.BytesTotal > 0)
        {
            parts.Add($"{Size(progress.BytesDone)} of {Size(progress.BytesTotal)}");
        }

        if (progress.CurrentFile is { } current)
        {
            parts.Add(current);
        }

        return string.Join(" · ", parts);
    }

    private static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes} B")
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.0} {units[unit]}");
    }
}
