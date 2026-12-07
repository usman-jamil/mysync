using System.Collections.Immutable;
using System.Threading.Channels;
using MySync.Application.Abstractions.Progress;
using MySync.Application.Conflicts.Diff;
using MySync.Application.Publishing.List;
using MySync.Application.Session;
using MySync.Application.Sync.Pull;
using MySync.Domain.Paths;
using MySync.Tui.Effects;
using MySync.Tui.Messages;
using MySync.Tui.Rendering;
using MySync.Tui.State;
using MySync.Tui.Terminal;
using MySync.Tui.Update;
using MySync.Tui.Views;
using SharedKernel;

namespace MySync.Tui.Runtime;

/// <summary>
/// The loop (CLAUDE.md §10d): read keys, session events, ticks and resizes as messages, run
/// <see cref="TuiUpdate.Update"/>, carry out its effects against the <see cref="IFolderSession"/>, and
/// draw <see cref="Screens.Render"/> at most about 10 times a second during a job. The terminal is
/// always given back, whatever ends the loop: a quit, Ctrl+C, a stop request, or an exception.
/// </summary>
/// <param name="drainLog">Warnings and errors the log collected while the screen is open: shown in the activity list.</param>
/// <param name="render">The views (tests replace them to simulate a failing view).</param>
public sealed class TuiRuntime(
    ITerminal terminal,
    IFolderSession session,
    TuiOptions options,
    TimeProvider time,
    Func<IReadOnlyList<string>>? drainLog = null,
    Func<TuiState, Frame>? render = null)
{
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    private readonly Channel<Msg> _results = Channel.CreateUnbounded<Msg>();
    private readonly Func<TuiState, Frame> _render = render ?? Screens.Render;
    private TuiState? _state;
    private Action? _cancelSave;
    private Task _saved = Task.CompletedTask;

    /// <summary>The last state (for tests).</summary>
    public TuiState? State => _state;

    /// <returns>The exit code: 0 for a quit, 130 when Ctrl+C or a stop request ended it during a job.</returns>
    public async Task<int> RunAsync(CancellationToken stop)
    {
        terminal.Enter();
        try
        {
            return await LoopAsync(stop);
        }
        finally
        {
            terminal.Leave();
        }
    }

    private async Task<int> LoopAsync(CancellationToken stop)
    {
        (int width, int height) = terminal.Size;
        _state = TuiUpdate.Initial(options with { Colors = terminal.Colors }, width, height, time.GetUtcNow());
        int? exit = Run([new StartRescan()]);

        using var reading = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Task<KeyInput?> key = terminal.ReadKeyAsync(reading.Token);
        Task<bool> sessionEvent = session.WaitForEventAsync(reading.Token);
        Task<bool> result = _results.Reader.WaitToReadAsync(reading.Token).AsTask();
        long lastDraw = 0;
        DateTimeOffset lastTick = time.GetUtcNow();
        bool dirty = true;

        try
        {
            while (exit is null)
            {
                if (stop.IsCancellationRequested)
                {
                    exit = _state.IsBusy ? 130 : 0;
                    break;
                }

                dirty |= Drain(ref exit);
                (int w, int h) = terminal.Size;
                if (w != _state.Width || h != _state.Height)
                {
                    exit ??= Handle(new Resized(w, h));
                    dirty = true;
                }

                DateTimeOffset now = time.GetUtcNow();
                if (now - lastTick >= TickInterval)
                {
                    exit ??= Handle(new Tick(now));
                    lastTick = now;
                    dirty = true;
                }

                if (dirty && (!_state.IsBusy || time.GetElapsedTime(lastDraw) >= FrameInterval))
                {
                    terminal.Draw(_render(_state));
                    lastDraw = time.GetTimestamp();
                    dirty = false;
                }

                if (exit is not null)
                {
                    break;
                }

                var delay = Task.Delay(dirty ? FrameInterval : TimeSpan.FromMilliseconds(250), time, reading.Token);
                await Task.WhenAny(key, sessionEvent, result, delay);

                if (key.IsCompleted)
                {
                    KeyInput? pressed = await key;
                    if (pressed is null)
                    {
                        exit = 0; // input ended
                        break;
                    }

                    exit = Handle(new KeyPressed(pressed.Value));
                    dirty = true;
                    key = terminal.ReadKeyAsync(reading.Token);
                }

                if (sessionEvent.IsCompleted)
                {
                    sessionEvent = session.WaitForEventAsync(reading.Token);
                }

                if (result.IsCompleted)
                {
                    result = _results.Reader.WaitToReadAsync(reading.Token).AsTask();
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            exit = _state.IsBusy ? 130 : 0;
        }
        finally
        {
            await reading.CancelAsync();
        }

        if (session.Running is not null)
        {
            session.Cancel();
            await session.WhenIdleAsync();
        }

        _cancelSave?.Invoke();
        await _saved;
        return exit ?? 0;
    }

    /// <summary>Everything waiting: session events, finished diffs, log lines.</summary>
    private bool Drain(ref int? exit)
    {
        bool any = false;
        while (session.TryReadEvent(out SessionEvent? sessionEvent))
        {
            exit ??= Handle(new SessionMsg(sessionEvent!));
            any = true;
        }

        while (_results.Reader.TryRead(out Msg? message))
        {
            exit ??= Handle(message);
            any = true;
        }

        foreach (string line in drainLog?.Invoke() ?? [])
        {
            exit ??= Handle(new LogLine(line));
            any = true;
        }

        return any;
    }

    private int? Handle(Msg message)
    {
        (TuiState next, ImmutableArray<Effect> effects) = TuiUpdate.Update(_state!, message);
        _state = next;
        return Run(effects);
    }

    private int? Run(ImmutableArray<Effect> effects)
    {
        int? exit = null;
        foreach (Effect effect in effects)
        {
            switch (effect)
            {
                case StartRescan:
                    Refused(session.Rescan());
                    break;
                case StartSync sync:
                    Refused(session.Sync(sync.AllowMassDelete));
                    break;
                case StartResolve resolve:
                    Refused(session.Resolve([.. resolve.Paths], resolve.All, resolve.Keep));
                    break;
                case StartPush push:
                    Refused(session.Push(push.Path, push.Share, push.Create));
                    break;
                case StartPublish publish:
                    Refused(session.Publish(publish.Title));
                    break;
                case StartUnpublish unpublish:
                    Refused(session.Unpublish(unpublish.PublishId));
                    break;
                case LoadDiff diff:
                    _ = LoadDiffAsync(diff.Path);
                    break;
                case LoadPublications:
                    _ = LoadPublicationsAsync();
                    break;
                case LoadNotes:
                    _ = LoadNotesAsync();
                    break;
                case AddNote add:
                    _ = AddNoteAsync(add.Text);
                    break;
                case DeleteNote delete:
                    _ = DeleteNoteAsync(delete.Id);
                    break;
                case SaveShareFile save:
                    _saved = SaveShareFileAsync(save);
                    break;
                case CancelSave:
                    _cancelSave?.Invoke();
                    break;
                case CancelJob:
                    session.Cancel();
                    break;
                case Quit quit:
                    exit = quit.ExitCode;
                    break;
                default:
                    break;
            }
        }

        return exit;
    }

    private void Refused(Result started)
    {
        if (started.IsFailure)
        {
            _results.Writer.TryWrite(new Refused(started.Error));
        }
    }

    private async Task LoadPublicationsAsync()
    {
        Result<PublicationListResponse> listed = await session.ListPublicationsAsync(CancellationToken.None);
        _results.Writer.TryWrite(listed.IsSuccess ? new PublicationsLoaded(listed.Value, null) : new PublicationsLoaded(null, listed.Error));
    }

    private async Task LoadNotesAsync()
    {
        Result<MySync.Application.Notes.List.NoteListResponse> listed = await session.ListNotesAsync(CancellationToken.None);
        _results.Writer.TryWrite(listed.IsSuccess ? new NotesLoaded(listed.Value, null) : new NotesLoaded(null, listed.Error));
    }

    private async Task AddNoteAsync(string text)
    {
        Result<MySync.Application.Notes.Add.AddNoteResponse> added = await session.AddNoteAsync(text, CancellationToken.None);
        _results.Writer.TryWrite(added.IsSuccess ? new NoteAdded(added.Value, null) : new NoteAdded(null, added.Error));
    }

    private async Task DeleteNoteAsync(string id)
    {
        Result<MySync.Application.Notes.Delete.DeleteNoteResponse> deleted = await session.DeleteNoteAsync(id, CancellationToken.None);
        _results.Writer.TryWrite(deleted.IsSuccess ? new NoteDeleted(deleted.Value, null) : new NoteDeleted(null, deleted.Error));
    }

    private async Task SaveShareFileAsync(SaveShareFile save)
    {
        using CancellationTokenSource cancel = new();
        CancellationToken cancellationToken = cancel.Token;
        _cancelSave = cancel.Cancel;
        try
        {
            Result<PullReport> saved = await session.SaveShareFileAsync(save.Path, save.Folder, new SaveProgress(_results.Writer, time), cancellationToken);
            _results.Writer.TryWrite(saved.IsSuccess ? new ShareFileSaved(saved.Value, null) : new ShareFileSaved(null, saved.Error));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _results.Writer.TryWrite(new ShareFileSaved(null, null, Cancelled: true));
        }
        finally
        {
            _cancelSave = null;
        }
    }

    /// <summary>Bytes of the file being saved, as messages: at most about 10 a second.</summary>
    private sealed class SaveProgress(ChannelWriter<Msg> results, TimeProvider time) : ISyncProgressReporter
    {
        private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);
        private long _bytes;
        private long _last;

        public void PhaseStarted(SyncPhase phase)
        {
        }

        public void TransfersPlanned(TransferDirection direction, int files, long bytes)
        {
        }

        public void BytesTransferred(TransferDirection direction, long bytes)
        {
            long total = Interlocked.Add(ref _bytes, bytes);
            long now = time.GetTimestamp();
            if (time.GetElapsedTime(Interlocked.Read(ref _last), now) >= Interval)
            {
                Interlocked.Exchange(ref _last, now);
                results.TryWrite(new ShareFileProgress(total));
            }
        }

        public void FileTransferred(TransferDirection direction, SharePath path) => results.TryWrite(new ShareFileProgress(Interlocked.Read(ref _bytes)));
    }

    private async Task LoadDiffAsync(string path)
    {
        Result<DiffResponse> diff = await session.DiffAsync(path, CancellationToken.None);
        _results.Writer.TryWrite(diff.IsSuccess ? new DiffLoaded(path, diff.Value, null) : new DiffLoaded(path, null, diff.Error));
    }
}
