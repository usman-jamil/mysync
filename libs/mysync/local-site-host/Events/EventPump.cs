using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using MySync.Application.Session;
using MySync.LocalSiteHost.Json;

namespace MySync.LocalSiteHost.Events;

/// <summary>One server-sent event, already serialized.</summary>
internal sealed record ServerEvent(string Type, string Data);

/// <summary>
/// The one reader of the session's event queue (CLAUDE.md §10g). It keeps a snapshot of what is going
/// on (the running job and its progress, the last outcome, this session's activity), so a reloaded page
/// sees it without starting anything, and fans every event out to every connected page. A page that
/// can't keep up is disconnected, never waited for: its browser reconnects and gets the snapshot.
/// </summary>
internal sealed class EventPump(IFolderSession session, LocalSiteMapping mapping, ShareInfoDto share, TimeProvider time)
{
    private const int ListenerCapacity = 1024;
    private const int MaxActivity = 100;
    private const int MaxFinished = 10_000;

    private readonly Lock _gate = new();
    private readonly List<Channel<ServerEvent>> _listeners = [];
    private readonly LinkedList<ActivityDto> _activity = new();
    private RunningDto? _running;
    private OutcomeDto? _last;
    private ErrorDto? _problem;
    private List<string> _finished = [];

    /// <summary>Reads the session's events until <paramref name="cancellationToken"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await session.WaitForEventAsync(cancellationToken))
            {
                while (session.TryReadEvent(out SessionEvent? next))
                {
                    Apply(next!);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping.
        }
        finally
        {
            lock (_gate)
            {
                foreach (Channel<ServerEvent> listener in _listeners)
                {
                    listener.Writer.TryComplete();
                }

                _listeners.Clear();
            }
        }
    }

    /// <summary>The state a page loads: the session's status plus this pump's snapshot. Starts nothing.</summary>
    public StateDto State()
    {
        lock (_gate)
        {
            return StateLocked();
        }
    }

    /// <summary>A new page: the snapshot first, then every event, in order.</summary>
    public ChannelReader<ServerEvent> Subscribe()
    {
        var listener = Channel.CreateBounded<ServerEvent>(new BoundedChannelOptions(ListenerCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
        lock (_gate)
        {
            listener.Writer.TryWrite(Serialize("snapshot", StateLocked(), LocalSiteJsonContext.Default.StateDto));
            _listeners.Add(listener);
        }

        return listener.Reader;
    }

    public void Unsubscribe(ChannelReader<ServerEvent> reader)
    {
        lock (_gate)
        {
            _listeners.RemoveAll(listener => listener.Reader == reader);
        }
    }

    /// <summary>The page changed notes or publications through this server: every page reloads its list.</summary>
    public void Changed(string what, string activity)
    {
        lock (_gate)
        {
            AddActivity("change", activity, "ok");
            Broadcast(Serialize($"{what}-changed", new ChangedEventDto(what), LocalSiteJsonContext.Default.ChangedEventDto));
        }
    }

    /// <summary>A line in the activity list (a download, a refused start).</summary>
    public void Activity(string kind, string text, string tone)
    {
        lock (_gate)
        {
            AddActivity(kind, text, tone);
        }
    }

    /// <summary>Marks the running job as being cancelled (the snapshot says so until it ends).</summary>
    public void Cancelling()
    {
        lock (_gate)
        {
            if (_running is not null)
            {
                _running = _running with { Cancelling = true };
            }
        }
    }

    internal void Apply(SessionEvent sessionEvent)
    {
        lock (_gate)
        {
            ServerEvent? serialized = sessionEvent switch
            {
                JobStarted started => Started(started.Job),
                JobFinished finished => Ended(finished.Job, "finished", LocalSiteMapping.Result(finished.Result), null),
                JobFailed failed => Ended(failed.Job, "failed", null, mapping.Error(failed.Error)),
                JobCancelled cancelled => Ended(cancelled.Job, "cancelled", null, null),
                PhaseStarted phase => Phase(phase),
                TransfersPlanned planned => Planned(planned),
                TransferProgress progress => Progress(progress),
                FileStarted started => FileStarted(started),
                FileFinished finished => FileFinished(finished),
                _ => null,
            };
            if (serialized is not null)
            {
                Broadcast(serialized);
            }

            // A publish or unpublish changes the share's publications, however it ended (a failed publish leaves a record).
            if (sessionEvent is JobFinished or JobFailed or JobCancelled && Job(sessionEvent).Kind is JobKind.Publish or JobKind.Unpublish)
            {
                Broadcast(Serialize("publications-changed", new ChangedEventDto("publications"), LocalSiteJsonContext.Default.ChangedEventDto));
            }
        }
    }

    private static SessionJob Job(SessionEvent sessionEvent) => sessionEvent switch
    {
        JobFinished finished => finished.Job,
        JobFailed failed => failed.Job,
        _ => ((JobCancelled)sessionEvent).Job,
    };

    private StateDto StateLocked()
    {
        FolderStatus? status = session.Status;
        RunningDto? running = _running is null ? null : _running with { Finished = [.. _finished] };
        return new StateDto(
            ShareOf(status),
            status is null ? null : LocalSiteMapping.Status(status),
            _problem,
            running,
            _last,
            [.. _activity]);
    }

    private ShareInfoDto ShareOf(FolderStatus? status)
    {
        if (status is null)
        {
            return share;
        }

        string? name = status.Names.Count > 0 ? status.Names[0].Value : share.ShareName;
        return share with { ShareId = status.ShareId.ToString(), ShareName = name };
    }

    private ServerEvent Started(SessionJob job)
    {
        JobDto dto = LocalSiteMapping.Job(job);
        _running = new RunningDto(dto, null, null, null, [], Cancelling: false);
        _finished = [];
        return Serialize("job", new JobEventDto("started", dto, null, null), LocalSiteJsonContext.Default.JobEventDto);
    }

    private ServerEvent Ended(SessionJob job, string outcome, JobResultDto? result, ErrorDto? error)
    {
        JobDto dto = LocalSiteMapping.Job(job);
        _running = null;
        _finished = [];
        _last = new OutcomeDto(dto, outcome, result, error, time.GetUtcNow());
        if (job.Kind == JobKind.Rescan)
        {
            if (outcome == "failed")
            {
                _problem = error;
            }
            else if (outcome == "finished")
            {
                _problem = null;
            }
        }

        if (job.Kind != JobKind.Rescan || error is not null)
        {
            AddActivity("job", Describe(job, outcome, result, error), outcome switch
            {
                "finished" => "ok",
                "failed" => "error",
                _ => "muted",
            });
        }

        return Serialize("job", new JobEventDto(outcome, dto, result, error), LocalSiteJsonContext.Default.JobEventDto);
    }

    private static string Describe(SessionJob job, string outcome, JobResultDto? result, ErrorDto? error) => outcome switch
    {
        "failed" => $"{Capital(job.Name)} failed: {error?.Description}",
        "cancelled" => $"{Capital(job.Name)} cancelled",
        _ => result switch
        {
            { Sync: { } sync } => $"{Capital(job.Name)} finished: {sync.Uploaded.Files} uploaded, {sync.Downloaded.Files} downloaded, {sync.DeletedLocally + sync.DeletedRemotely} deleted; the share is at revision {sync.Revision}",
            { Push: { } push } => $"Pushed {push.Files} files to {push.ShareName ?? push.ShareId} ({push.Target})",
            { Publish: { } publish } => $"Published {publish.Title}: {publish.Url}",
            { Unpublish: { } unpublish } => $"Unpublished {unpublish.PublishId}",
            _ => $"{Capital(job.Name)} finished",
        },
    };

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private ServerEvent Phase(PhaseStarted phase)
    {
        string name = LocalSiteMapping.Phase(phase.Phase);
        if (_running is not null)
        {
            _running = _running with { Phase = name };
        }

        return Serialize("phase", new PhaseEventDto(name), LocalSiteJsonContext.Default.PhaseEventDto);
    }

    private ServerEvent Planned(TransfersPlanned planned)
    {
        DirectionDto direction = new(planned.Files, planned.Bytes, 0, 0, 0, null);
        WithDirection(planned.Direction, _ => direction);
        return Serialize("planned", new PlannedEventDto(LocalSiteMapping.Direction(planned.Direction), planned.Files, planned.Bytes), LocalSiteJsonContext.Default.PlannedEventDto);
    }

    private ServerEvent Progress(TransferProgress progress)
    {
        WithDirection(progress.Direction, current => current with { BytesDone = progress.BytesDone, Rate = progress.BytesPerSecond });
        return Serialize("progress", new ProgressEventDto(LocalSiteMapping.Direction(progress.Direction), progress.BytesDone, progress.BytesPerSecond), LocalSiteJsonContext.Default.ProgressEventDto);
    }

    private ServerEvent FileStarted(FileStarted started)
    {
        WithDirection(started.Direction, current => current with { Current = started.Path.Value });
        return Serialize("file-started", new FileEventDto(LocalSiteMapping.Direction(started.Direction), started.Path.Value), LocalSiteJsonContext.Default.FileEventDto);
    }

    private ServerEvent FileFinished(FileFinished finished)
    {
        WithDirection(finished.Direction, current => current with { FilesDone = current.FilesDone + 1 });
        if (_running is not null && _finished.Count < MaxFinished)
        {
            _finished.Add(finished.Path.Value);
        }

        return Serialize("file-finished", new FileEventDto(LocalSiteMapping.Direction(finished.Direction), finished.Path.Value), LocalSiteJsonContext.Default.FileEventDto);
    }

    private void WithDirection(Application.Abstractions.Progress.TransferDirection direction, Func<DirectionDto, DirectionDto> change)
    {
        if (_running is not { } running)
        {
            return;
        }

        DirectionDto current = (direction == Application.Abstractions.Progress.TransferDirection.Upload ? running.Upload : running.Download) ?? new DirectionDto(0, 0, 0, 0, 0, null);
        DirectionDto next = change(current);
        _running = direction == Application.Abstractions.Progress.TransferDirection.Upload ? running with { Upload = next } : running with { Download = next };
    }

    private void AddActivity(string kind, string text, string tone)
    {
        _activity.AddFirst(new ActivityDto(time.GetUtcNow(), kind, text, tone));
        while (_activity.Count > MaxActivity)
        {
            _activity.RemoveLast();
        }
    }

    /// <summary>To every page; one that is full is closed (it reconnects and gets the snapshot), never waited for.</summary>
    private void Broadcast(ServerEvent serverEvent)
    {
        for (int i = _listeners.Count - 1; i >= 0; i--)
        {
            if (!_listeners[i].Writer.TryWrite(serverEvent))
            {
                _listeners[i].Writer.TryComplete();
                _listeners.RemoveAt(i);
            }
        }
    }

    private static ServerEvent Serialize<T>(string type, T value, JsonTypeInfo<T> typeInfo) => new(type, JsonSerializer.Serialize(value, typeInfo));
}
