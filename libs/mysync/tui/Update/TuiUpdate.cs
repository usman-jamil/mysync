using System.Collections.Immutable;
using System.Globalization;
using MySync.Application.Abstractions.Progress;
using MySync.Application.Conflicts.Diff;
using MySync.Application.Publishing.Publish;
using MySync.Application.Publishing.Unpublish;
using MySync.Application.Session;
using MySync.Application.Sync.Push;
using MySync.Application.Sync.Run;
using MySync.Domain.Diffing;
using MySync.Domain.Publishing;
using MySync.Domain.Session;
using MySync.Domain.Shares;
using MySync.Domain.Sync;
using MySync.Domain.Sync.Push;
using MySync.Tui.Effects;
using MySync.Tui.Messages;
using MySync.Tui.Rendering;
using MySync.Tui.State;
using SharedKernel;

namespace MySync.Tui.Update;

/// <summary>
/// The interface's logic (CLAUDE.md §10d): <c>Update(state, msg) → (state, effects)</c>. Pure: no
/// I/O, no clock, no terminal. Every key on every screen, the dialogs, and the session's events.
/// </summary>
public static partial class TuiUpdate
{
    private const int MaxActivity = 200;

    private static readonly ImmutableArray<Effect> None = [];

    public static TuiState Initial(TuiOptions options, int width, int height, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(options);
        TuiState state = new(options, width, height, now);
        foreach (string note in options.StartNotes.IsDefault ? [] : options.StartNotes)
        {
            state = Note(state, note, Role.Muted);
        }

        return state;
    }

    public static (TuiState State, ImmutableArray<Effect> Effects) Update(TuiState state, Msg message)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(message);

        return message switch
        {
            KeyPressed pressed => OnKey(state, pressed.Key),
            Resized resized => (Clamp(state with { Width = resized.Width, Height = resized.Height }), None),
            Tick tick => (state with { Now = tick.Now }, None),
            SessionMsg session => OnSessionMsg(state, session.Event),
            DiffLoaded loaded => (OnDiffLoaded(state, loaded), None),
            PublicationsLoaded loaded => (OnPublicationsLoaded(state, loaded), None),
            NotesLoaded loaded => (OnNotesLoaded(state, loaded), None),
            NoteAdded added => OnNoteAdded(state, added),
            NoteDeleted deleted => OnNoteDeleted(state, deleted),
            ShareFileProgress progress => (OnShareFileProgress(state, progress), None),
            ShareFileSaved saved => (OnShareFileSaved(state, saved), None),
            Refused refused => (Refuse(state, refused.Error), None),
            LogLine line => (Note(state, line.Text, Role.Conflict), None),
            _ => (state, None),
        };
    }

    // ----- keys -----

    private static (TuiState, ImmutableArray<Effect>) OnKey(TuiState state, KeyInput key)
    {
        if (key.Code == KeyCode.CtrlC)
        {
            return OnCtrlC(state);
        }

        if (state.IsTooSmall)
        {
            return key.Is('q') ? QuitNow(state, exitCode: 0) : (state, None);
        }

        if (state.Dialog is not null)
        {
            return OnDialogKey(state, key);
        }

        if (state.Searching)
        {
            return (OnSearchKey(state, key), None);
        }

        if (state.Job is not null)
        {
            return OnJobKey(state, key);
        }

        return state.Screen switch
        {
            Screen.Conflicts => OnConflictsKey(state, key),
            Screen.Diff => OnDiffKey(state, key),
            Screen.Publications => OnPublicationsKey(state, key),
            Screen.Notes => OnNotesKey(state, key),
            _ => OnMainKey(state, key),
        };
    }

    /// <summary>Ctrl+C cancels the running job; a second one while it cancels ends the interface (130); with no job, it quits.</summary>
    private static (TuiState, ImmutableArray<Effect>) OnCtrlC(TuiState state)
    {
        if (!state.IsBusy)
        {
            return (state, [new Quit(0)]);
        }

        if (state.Job is { Cancelling: true })
        {
            return (state, [new CancelJob(), new Quit(130)]);
        }

        return Cancel(state);
    }

    private static (TuiState, ImmutableArray<Effect>) QuitNow(TuiState state, int exitCode) =>
        state.IsBusy ? (state, [new CancelJob(), new Quit(exitCode)]) : (state, [new Quit(exitCode)]);

    private static (TuiState, ImmutableArray<Effect>) Cancel(TuiState state) =>
        (state with { Job = state.Job is { } job ? job with { Cancelling = true } : null, Banner = new Banner($"Cancelling the {state.Running?.Name}…", Role.Muted) }, [new CancelJob()]);

    /// <summary>While a sync, resolve, push or publish runs: Esc cancels, q asks, ? helps; anything that would start a job says to wait.</summary>
    private static (TuiState, ImmutableArray<Effect>) OnJobKey(TuiState state, KeyInput key)
    {
        if (key.Code == KeyCode.Escape)
        {
            return Cancel(state);
        }

        if (key.Is('q'))
        {
            return (AskToQuit(state), None);
        }

        if (key.Is('?'))
        {
            return (state with { Dialog = new HelpDialog() }, None);
        }

        return IsJobKey(key) ? (Busy(state), None) : (state, None);
    }

    private static bool IsJobKey(KeyInput key) => key.Code == KeyCode.Character && "rspPmtMT".Contains(key.Character, StringComparison.Ordinal);

    private static TuiState Busy(TuiState state) =>
        state with { Banner = new Banner($"Wait for the {state.Running?.Name ?? "job"} to finish, or press Esc to cancel it.", Role.Muted) };

    private static TuiState AskToQuit(TuiState state) => state with
    {
        Dialog = new ConfirmDialog(
            ConfirmKind.QuitDuringJob,
            "Quit while a job is running?",
            [$"A {state.Running?.Name ?? "job"} is running. Quit cancels it; it can be run again."],
            "Cancel and quit"),
    };

    private static (TuiState, ImmutableArray<Effect>) OnMainKey(TuiState state, KeyInput key)
    {
        switch (key.Code)
        {
            case KeyCode.Up:
                return (Move(state, -1), None);
            case KeyCode.Down:
                return (Move(state, 1), None);
            case KeyCode.PageUp:
                return (Move(state, -state.ListHeight), None);
            case KeyCode.PageDown:
                return (Move(state, state.ListHeight), None);
            case KeyCode.Home:
                return (Select(state, 0), None);
            case KeyCode.End:
                return (Select(state, state.Rows.Length - 1), None);
            case KeyCode.Right:
            case KeyCode.Enter:
                return (Expand(state), None);
            case KeyCode.Left:
                return (CollapseOrUp(state), None);
            case KeyCode.Escape when state.Getting is not null:
                return CancelGetFile(state);
            case KeyCode.Escape:
                return state.Search.Length > 0 ? (WithRows(state with { Search = string.Empty }), None) : (state, None);
            case KeyCode.Character:
                break;
            default:
                return (state, None);
        }

        return key.Character switch
        {
            'k' => (Move(state, -1), None),
            'j' => (Move(state, 1), None),
            'r' => StartRescan(state),
            's' => StartSync(state),
            'p' => (OpenPush(state), None),
            'g' => (OpenGetFile(state), None),
            'P' => OpenPublications(state),
            'n' => OpenNotes(state),
            'c' => (state with { Screen = Screen.Conflicts, ConflictIndex = 0, Banner = null }, None),
            'f' => (WithFilter(state, (ListFilter)(((int)state.Filter + 1) % 6)), None),
            'F' => (WithFilter(state, (ListFilter)(((int)state.Filter + 5) % 6)), None),
            >= '1' and <= '6' => (WithFilter(state, (ListFilter)(key.Character - '1')), None),
            '/' => (state with { Searching = true }, None),
            '?' => (state with { Dialog = new HelpDialog() }, None),
            'q' => state.IsBusy ? (AskToQuit(state), None) : (state, [new Quit(0)]),
            _ => (state, None),
        };
    }

    private static (TuiState, ImmutableArray<Effect>) StartRescan(TuiState state) =>
        state.IsBusy ? (Busy(state), None) : (state with { Running = SessionJob.Rescan }, [new StartRescan()]);

    private static (TuiState, ImmutableArray<Effect>) StartSync(TuiState state)
    {
        if (state.IsBusy)
        {
            return (Busy(state), None);
        }

        if (state.Problem is { } problem)
        {
            return (state with { Banner = new Banner(problem.Description, Role.Conflict) }, None);
        }

        if (state.Status is not { } status)
        {
            return (state, None);
        }

        PendingTotals upload = state.Summary.ToUpload;
        if (status.IsShareEmpty && (upload.Files > state.Options.LargeFileCount || upload.Bytes > state.Options.LargeTotalBytes))
        {
            return (state with
            {
                Dialog = new ConfirmDialog(
                    ConfirmKind.LargeUpload,
                    "Upload this folder to the new share?",
                    [
                        $"This first sync uploads {Count(upload.Files, "file")} ({Text.Bytes(upload.Bytes)}).",
                        "Later syncs send only what changed.",
                    ],
                    "Upload and sync"),
            }, None);
        }

        return (state with { Running = SessionJob.Sync }, [new StartSync(AllowMassDelete: false)]);
    }

    private static TuiState OpenPush(TuiState state)
    {
        if (state.IsBusy)
        {
            return Busy(state);
        }

        if (state.Problem is { } problem)
        {
            return state with { Banner = new Banner(problem.Description, Role.Conflict) };
        }

        if (state.SelectedRow is not { } row || state.Status is not { } status)
        {
            return state;
        }

        string prefix = row.Path + "/";
        List<FolderEntry> onDisk = [.. status.Entries.Where(entry =>
            entry.ExistsHere && !entry.IsFolder && (entry.Path == row.Path || row.IsFolder && entry.Path.StartsWith(prefix, StringComparison.Ordinal)))];
        bool emptyFolderHere = row.IsFolder && row.Entry is { ExistsHere: true };
        if (onDisk.Count == 0 && !emptyFolderHere)
        {
            return state with { Banner = new Banner("Nothing on disk to push for this item.", Role.Muted) };
        }

        return state with
        {
            Dialog = new PushDialog(row.Path, row.IsFolder, onDisk.Count, onDisk.Sum(entry => entry.Size ?? 0), string.Empty, Create: false, PushField.Share, Error: null),
            Banner = null,
        };
    }

    /// <summary><c>P</c>: the publications screen, read fresh each time it opens (the last list stays shown meanwhile).</summary>
    private static (TuiState, ImmutableArray<Effect>) OpenPublications(TuiState state) =>
        (state with { Screen = Screen.Publications, Publications = PublicationsView.Load(state.Publications), Banner = null }, [new LoadPublications()]);

    private static (TuiState, ImmutableArray<Effect>) OnPublicationsKey(TuiState state, KeyInput key)
    {
        PublicationsView view = state.Publications ?? PublicationsView.Load(null);
        TuiState Moved(int by) => state with { Publications = view with { Selected = Math.Clamp(view.Selected + by, 0, Math.Max(0, view.Items.Length - 1)) } };

        switch (key.Code)
        {
            case KeyCode.Up:
                return (Moved(-1), None);
            case KeyCode.Down:
                return (Moved(1), None);
            case KeyCode.Escape:
                return (state with { Screen = Screen.Main, Banner = null }, None);
            case KeyCode.Enter:
                return (ShowLink(state, view.Current), None);
            case KeyCode.Character:
                break;
            default:
                return (state, None);
        }

        return key.Character switch
        {
            'k' => (Moved(-1), None),
            'j' => (Moved(1), None),
            'n' => (OpenPublish(state), None),
            'u' => (AskToUnpublish(state, view.Current), None),
            'r' => (state with { Publications = PublicationsView.Load(view) }, [new LoadPublications()]),
            '?' => (state with { Dialog = new HelpDialog() }, None),
            'q' => state.IsBusy ? (AskToQuit(state), None) : (state, [new Quit(0)]),
            _ => (state, None),
        };
    }

    private static TuiState ShowLink(TuiState state, Publication? publication) => publication switch
    {
        null => state,
        { Status: PublicationStatus.Published } => state with { Dialog = new PublicationLinkDialog(publication) },
        _ => state with { Banner = new Banner($"This publication is {Status(publication.Status)}: it never went up, so it has no working link. Press u to remove what is left of it.", Role.Muted) },
    };

    private static TuiState AskToUnpublish(TuiState state, Publication? publication)
    {
        if (state.IsBusy)
        {
            return Busy(state);
        }

        if (publication is null)
        {
            return state;
        }

        ImmutableArray<string> lines = publication.Status == PublicationStatus.Published
            ? [$"The link stops working at once, for everyone who has it: {publication.Url}", "The share and this folder don't change. To publish again, press n (it gets a new link)."]
            : [$"It is {Status(publication.Status)}; this removes whatever of it reached the publishing account, and its record."];
        return state with
        {
            Dialog = new ConfirmDialog(ConfirmKind.Unpublish, $"Take down {publication.Title}?", lines, "Unpublish", publication.Id.Value),
            Banner = null,
        };
    }

    internal static string Status(PublicationStatus status) => status switch
    {
        PublicationStatus.Published => "published",
        PublicationStatus.Pending => "pending",
        _ => "failed",
    };

    private static TuiState OnPublicationsLoaded(TuiState state, PublicationsLoaded loaded)
    {
        PublicationsView view = state.Publications ?? PublicationsView.Load(null);
        if (loaded.Response is not { } response)
        {
            return state with { Publications = view with { Loading = false, Error = loaded.Error?.Description ?? "The publications couldn't be read." } };
        }

        string? current = view.Current?.Id.Value;
        ImmutableArray<Publication> items = [.. response.Publications.OrderByDescending(publication => publication.CreatedUtc)];
        int selected = current is null ? 0 : Math.Max(0, items.IndexOf(items.FirstOrDefault(publication => publication.Id.Value == current)!));
        return state with { Publications = new PublicationsView(false, items, Math.Clamp(selected, 0, Math.Max(0, items.Length - 1)), null) };
    }

    /// <summary>
    /// <c>P</c>: publish what the share holds now. Its files are the share's, not this folder's:
    /// changes here that aren't synced aren't in it, and the dialog says how many.
    /// </summary>
    private static TuiState OpenPublish(TuiState state)
    {
        if (state.IsBusy)
        {
            return Busy(state);
        }

        if (state.Problem is { } problem)
        {
            return state with { Banner = new Banner(problem.Description, Role.Conflict) };
        }

        if (state.Status is not { } status)
        {
            return state;
        }

        if (status.IsShareEmpty)
        {
            return state with { Banner = new Banner("The share is empty, so there is nothing to publish. Press s to upload this folder first.", Role.Muted) };
        }

        int files = status.Entries.Count(entry => !entry.IsFolder && IsInShare(entry));
        int unsynced = status.Entries.Count(entry => entry.IsUpload || entry.Status is FileStatus.DeletedHere or FileStatus.Conflict);
        // The folder's own name, as publish's default title; either separator (the path is this OS's).
        string path = state.Options.FolderPath.TrimEnd('/', '\\');
        string folder = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        return state with
        {
            Dialog = new PublishDialog(status.HeadRevision.Value, files, unsynced, string.Empty, folder.Length > 0 ? folder : "Shared files"),
            Banner = null,
        };
    }

    /// <summary>The share's HEAD has it (as far as the status tells): what a publication copies.</summary>
    private static bool IsInShare(FolderEntry entry) =>
        entry.Status is FileStatus.Synced or FileStatus.ChangedHere or FileStatus.DeletedHere or FileStatus.NewInShare or FileStatus.ChangedInShare or FileStatus.Conflict;

    private static TuiState OnSearchKey(TuiState state, KeyInput key) => key.Code switch
    {
        KeyCode.Escape => WithRows(state with { Search = string.Empty, Searching = false }, resetSelection: true),
        KeyCode.Enter => state with { Searching = false },
        KeyCode.Backspace => WithRows(state with { Search = DropLast(state.Search) }, resetSelection: true),
        KeyCode.Character when !char.IsControl(key.Character) => WithRows(state with { Search = state.Search + key.Character }, resetSelection: true),
        _ => state,
    };

    private static (TuiState, ImmutableArray<Effect>) OnConflictsKey(TuiState state, KeyInput key)
    {
        ImmutableArray<FolderEntry> conflicts = state.ConflictEntries;
        FolderEntry? current = state.ConflictIndex < conflicts.Length ? conflicts[state.ConflictIndex] : null;

        switch (key.Code)
        {
            case KeyCode.Up:
                return (state with { ConflictIndex = Math.Max(0, state.ConflictIndex - 1) }, None);
            case KeyCode.Down:
                return (state with { ConflictIndex = Math.Clamp(state.ConflictIndex + 1, 0, Math.Max(0, conflicts.Length - 1)) }, None);
            case KeyCode.Escape:
                return (state with { Screen = Screen.Main }, None);
            case KeyCode.Character:
                break;
            default:
                return (state, None);
        }

        return key.Character switch
        {
            'k' => OnConflictsKey(state, KeyInput.Of(KeyCode.Up)),
            'j' => OnConflictsKey(state, KeyInput.Of(KeyCode.Down)),
            'm' or 't' when current is not null && !IsRecorded(state, current.Path) => (NotRecorded(state), None),
            'M' or 'T' when conflicts.Length > 0 && !conflicts.Any(entry => IsRecorded(state, entry.Path)) => (NotRecorded(state), None),
            'm' when current is not null => Resolve(state, [current.Path], all: false, KeepSide.Local),
            't' when current is not null => Resolve(state, [current.Path], all: false, KeepSide.Remote),
            'M' when conflicts.Length > 0 => Resolve(state, [], all: true, KeepSide.Local),
            'T' when conflicts.Length > 0 => Resolve(state, [], all: true, KeepSide.Remote),
            'd' when current is not null => (state with { Screen = Screen.Diff, Diff = new DiffState(current.Path, Loading: true, [], 0, null) }, [new LoadDiff(current.Path)]),
            '?' => (state with { Dialog = new HelpDialog() }, None),
            'q' => state.IsBusy ? (AskToQuit(state), None) : (state, [new Quit(0)]),
            _ => (state, None),
        };
    }

    /// <summary>A sync records a conflict (and leaves it as it is); only then can resolve decide it.</summary>
    internal static bool IsRecorded(TuiState state, string path) => state.Status?.IsRecorded(path) == true;

    private static TuiState NotRecorded(TuiState state) => state with
    {
        Banner = new Banner("Press s to sync first: a sync records the conflict and leaves it as it is. Then m or t decides it.", Role.Muted),
    };

    private static (TuiState, ImmutableArray<Effect>) Resolve(TuiState state, ImmutableArray<string> paths, bool all, KeepSide keep) =>
        state.IsBusy ? (Busy(state), None) : (state with { Running = SessionJob.Resolve }, [new StartResolve(paths, all, keep)]);

    private static (TuiState, ImmutableArray<Effect>) OnDiffKey(TuiState state, KeyInput key)
    {
        if (state.Diff is not { } diff)
        {
            return (state with { Screen = Screen.Conflicts }, None);
        }

        int page = Math.Max(1, state.Height - 6);
        int last = Math.Max(0, diff.Lines.Length - page);
        TuiState Scrolled(int to) => state with { Diff = diff with { Scroll = Math.Clamp(to, 0, last) } };

        return key.Code switch
        {
            KeyCode.Up => (Scrolled(diff.Scroll - 1), None),
            KeyCode.Down => (Scrolled(diff.Scroll + 1), None),
            KeyCode.PageUp => (Scrolled(diff.Scroll - page), None),
            KeyCode.PageDown => (Scrolled(diff.Scroll + page), None),
            KeyCode.Home => (Scrolled(0), None),
            KeyCode.End => (Scrolled(last), None),
            KeyCode.Escape => (state with { Screen = Screen.Conflicts, Diff = null }, None),
            KeyCode.Character when key.Character == 'k' => (Scrolled(diff.Scroll - 1), None),
            KeyCode.Character when key.Character == 'j' => (Scrolled(diff.Scroll + 1), None),
            KeyCode.Character when key.Character is 'm' or 't' && !IsRecorded(state, diff.Path) => (NotRecorded(state), None),
            KeyCode.Character when key.Character == 'm' => Resolve(state with { Screen = Screen.Conflicts, Diff = null }, [diff.Path], all: false, KeepSide.Local),
            KeyCode.Character when key.Character == 't' => Resolve(state with { Screen = Screen.Conflicts, Diff = null }, [diff.Path], all: false, KeepSide.Remote),
            KeyCode.Character when key.Character == '?' => (state with { Dialog = new HelpDialog() }, None),
            _ => (state, None),
        };
    }

    // ----- dialogs -----

    private static (TuiState, ImmutableArray<Effect>) OnDialogKey(TuiState state, KeyInput key) => state.Dialog switch
    {
        PushDialog push => OnPushKey(state, push, key),
        GetFileDialog get => OnGetFileKey(state, get, key),
        PublishDialog publish => OnPublishKey(state, publish, key),
        NoteDialog note => OnNoteDialogKey(state, note, key),
        ConfirmDialog confirm => OnConfirmKey(state, confirm, key),
        _ => key.Code == KeyCode.Escape || key.Is('?') || key.Is('q') ? (state with { Dialog = null }, None) : (state, None),
    };

    private static (TuiState, ImmutableArray<Effect>) OnPushKey(TuiState state, PushDialog push, KeyInput key)
    {
        switch (key.Code)
        {
            case KeyCode.Escape:
                return (state with { Dialog = null }, None);
            case KeyCode.Tab:
                return (state with { Dialog = push with { Focus = push.Focus == PushField.Share ? PushField.Create : PushField.Share } }, None);
            case KeyCode.Enter:
                if (push.Share.Trim().Length == 0 || push.Error is not null)
                {
                    return (state, None);
                }

                return (
                    state with { Dialog = null, Running = new SessionJob(JobKind.Push, "push", push.ItemPath, push.Share.Trim()) },
                    [new StartPush(push.ItemPath, push.Share.Trim(), push.Create)]);
            case KeyCode.Backspace when push.Focus == PushField.Share:
                return (WithShare(state, push, DropLast(push.Share)), None);
            case KeyCode.Character when push.Focus == PushField.Create && key.Character == ' ':
                return (state with { Dialog = push with { Create = !push.Create } }, None);
            case KeyCode.Character when push.Focus == PushField.Share && !char.IsControl(key.Character):
                return (WithShare(state, push, push.Share + key.Character), None);
            default:
                return (state, None);
        }
    }

    private static (TuiState, ImmutableArray<Effect>) OnPublishKey(TuiState state, PublishDialog publish, KeyInput key)
    {
        switch (key.Code)
        {
            case KeyCode.Escape:
                return (state with { Dialog = null }, None);
            case KeyCode.Enter:
                string? title = publish.Title.Trim().Length > 0 ? publish.Title.Trim() : null;
                return (state with { Dialog = null, Running = SessionJob.Publish }, [new StartPublish(title)]);
            case KeyCode.Backspace:
                return (state with { Dialog = publish with { Title = DropLast(publish.Title) } }, None);
            case KeyCode.Character when !char.IsControl(key.Character) && publish.Title.Length < PublishDialog.MaxTitleLength:
                return (state with { Dialog = publish with { Title = publish.Title + key.Character } }, None);
            default:
                return (state, None);
        }
    }

    private static TuiState WithShare(TuiState state, PushDialog push, string share) =>
        state with { Dialog = push with { Share = share, Error = PushError(state, share) } };

    /// <summary>The line under the share field: an invalid name, or this folder's own share.</summary>
    internal static string? PushError(TuiState state, string share)
    {
        string text = share.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        Result<ShareReference> parsed = ShareReference.Parse(text);
        if (parsed.IsFailure)
        {
            return parsed.Error.Description;
        }

        if (state.Status is { } status && (parsed.Value.Id == status.ShareId || parsed.Value.Name is { } name && status.Names.Contains(name)))
        {
            return SessionErrors.PushToOwnShare(status.ShareLabel).Description;
        }

        return null;
    }

    private static (TuiState, ImmutableArray<Effect>) OnConfirmKey(TuiState state, ConfirmDialog confirm, KeyInput key)
    {
        if (key.Code == KeyCode.Escape || key.Is('n'))
        {
            return (state with { Dialog = null }, None);
        }

        if (!key.Is('y'))
        {
            return (state, None); // Enter alone does nothing: the safe answer is the default.
        }

        TuiState closed = state with { Dialog = null };
        return confirm.Kind switch
        {
            ConfirmKind.MassDelete => (closed with { Running = SessionJob.Sync }, [new StartSync(AllowMassDelete: true)]),
            ConfirmKind.LargeUpload => (closed with { Running = SessionJob.Sync }, [new StartSync(AllowMassDelete: false)]),
            ConfirmKind.Unpublish when confirm.Target is { } id && !state.IsBusy =>
                (closed with { Running = new SessionJob(JobKind.Unpublish, "unpublish", PublishId: id) }, [new StartUnpublish(id)]),
            ConfirmKind.Unpublish => (Busy(closed), None),
            ConfirmKind.DeleteNote when confirm.Target is { } noteId =>
                (closed with { Banner = new Banner("Deleting the note…", Role.Muted) }, [new DeleteNote(noteId)]),
            _ => (closed, [new CancelJob(), new Quit(0)]),
        };
    }

    // ----- session events -----

    /// <summary>A publish or unpublish that ends (either way) changes the list: read it again if it has been shown.</summary>
    private static (TuiState, ImmutableArray<Effect>) OnSessionMsg(TuiState state, SessionEvent sessionEvent)
    {
        TuiState next = OnSession(state, sessionEvent);
        bool changesPublications = sessionEvent is JobFinished { Job.Kind: JobKind.Publish or JobKind.Unpublish } or JobFailed { Job.Kind: JobKind.Publish or JobKind.Unpublish };
        return changesPublications && next.Publications is { } view
            ? (next with { Publications = PublicationsView.Load(view) }, [new LoadPublications()])
            : (next, None);
    }

    private static TuiState OnSession(TuiState state, SessionEvent sessionEvent) => sessionEvent switch
    {
        JobStarted started => OnJobStarted(state, started.Job),
        JobFinished finished => OnJobFinished(state, finished),
        JobFailed failed => OnJobFailed(state, failed),
        JobCancelled cancelled => Note(state with { Running = null, Job = null, Banner = new Banner($"{Capital(cancelled.Job.Name)} cancelled. It can be run again.", Role.Muted) }, $"{Capital(cancelled.Job.Name)} cancelled.", Role.Muted),
        PhaseStarted phase => state.Job is { } job ? state with { Job = job with { Phase = phase.Phase } } : state,
        TransfersPlanned planned => WithDirection(state, planned.Direction, _ => DirectionProgress.Planned(planned.Files, planned.Bytes)),
        TransferProgress progress => WithDirection(state, progress.Direction, d => d with { BytesDone = progress.BytesDone, Rate = progress.BytesPerSecond }),
        FileStarted file => WithItem(WithDirection(state, file.Direction, d => d with { Current = file.Path.Value }), file.Path.Value, ItemState.Active),
        FileFinished file => WithItem(WithDirection(state, file.Direction, d => d with { FilesDone = Math.Min(d.Files, d.FilesDone + 1) }), file.Path.Value, ItemState.Done),
        _ => state,
    };

    private static TuiState OnJobStarted(TuiState state, SessionJob job)
    {
        if (job.Kind is JobKind.Rescan or JobKind.Unpublish)
        {
            return state with { Running = job }; // quick: the header says so, no progress view
        }

        return state with { Running = job, Job = NewJob(state, job), Banner = null, Dialog = state.Dialog is HelpDialog ? null : state.Dialog };
    }

    private static JobView NewJob(TuiState state, SessionJob job)
    {
        IEnumerable<FolderEntry> entries = state.Status?.Entries ?? [];
        ImmutableArray<JobItem> items;
        string title;

        switch (job.Kind)
        {
            case JobKind.Push:
                string prefix = job.PushPath + "/";
                items = [.. entries
                    .Where(entry => entry.ExistsHere && !entry.IsFolder && (entry.Path == job.PushPath || entry.Path.StartsWith(prefix, StringComparison.Ordinal)))
                    .Select(entry => new JobItem(entry.Path, TransferDirection.Upload, "push", entry.Size ?? 0, ItemState.Waiting))];
                bool folder = items.Length != 1 || items[0].Path != job.PushPath;
                title = $"Pushing {job.PushPath}{(folder ? "/" : string.Empty)} to {job.PushShare}";
                break;
            case JobKind.Publish:
                items = [.. entries
                    .Where(entry => !entry.IsFolder && IsInShare(entry))
                    .Select(entry => new JobItem(entry.Path, TransferDirection.Upload, "publish", entry.Size ?? 0, ItemState.Waiting))];
                title = $"Publishing {state.Status?.ShareLabel ?? "the share"}, revision {state.Status?.HeadRevision.Value}";
                break;
            case JobKind.Resolve:
                items = [.. entries.Where(entry => entry.Status == FileStatus.Conflict).Select(entry => new JobItem(entry.Path, null, "conflict", entry.Size ?? 0, ItemState.Waiting))];
                title = "Resolving conflicts";
                break;
            default:
                items = [.. entries.Select(Item).OfType<JobItem>()];
                title = "Syncing with the share";
                break;
        }

        return new JobView(job, title, null, null, null, items);
    }

    private static JobItem? Item(FolderEntry entry) => entry.Status switch
    {
        FileStatus.NewHere or FileStatus.ChangedHere => new JobItem(entry.Path, TransferDirection.Upload, "upload", entry.Size ?? 0, ItemState.Waiting),
        FileStatus.NewInShare or FileStatus.ChangedInShare => new JobItem(entry.Path, TransferDirection.Download, "download", entry.Size ?? 0, ItemState.Waiting),
        FileStatus.DeletedHere => new JobItem(entry.Path, null, "delete in share", entry.Size ?? 0, ItemState.Waiting),
        FileStatus.DeletedInShare => new JobItem(entry.Path, null, "delete here", entry.Size ?? 0, ItemState.Waiting),
        FileStatus.Conflict => new JobItem(entry.Path, null, "conflict", entry.Size ?? 0, ItemState.Conflict),
        _ => null,
    };

    private static TuiState OnJobFinished(TuiState state, JobFinished finished)
    {
        TuiState done = state with { Running = null, Job = null };
        JobResult result = finished.Result;

        if (result.Status is { } status)
        {
            ImmutableArray<string> before = state.Status?.Warnings ?? [];
            TuiState scanned = WithRows(done with { Status = status, Summary = StatusSummary.Of(status), ScannedAt = state.Now, Problem = null, NoteCount = status.NoteCount, NewestNoteUtc = status.NewestNoteUtc });
            scanned = scanned with { ConflictIndex = Math.Clamp(scanned.ConflictIndex, 0, Math.Max(0, scanned.Summary.ConflictCount - 1)) };
            foreach (string warning in status.Warnings.Where(warning => !before.Contains(warning)))
            {
                scanned = Note(scanned, warning, Role.Conflict);
            }

            string conflicts = scanned.Summary.ConflictCount > 0 ? $", {Count(scanned.Summary.ConflictCount, "conflict")}" : string.Empty;
            int here = status.Entries.Count(entry => entry.Status is FileStatus.NewHere or FileStatus.ChangedHere or FileStatus.DeletedHere);
            int share = status.Entries.Count(entry => entry.Status is FileStatus.NewInShare or FileStatus.ChangedInShare or FileStatus.DeletedInShare);
            return Note(scanned, $"Rescan: {Count(here, "change")} here, {share} in the share{conflicts}.", Role.Muted);
        }

        if (result.Sync is { } sync)
        {
            return Synced(done, finished.Job, sync);
        }

        if (result.Push is { } push)
        {
            return Pushed(done, finished.Job, push);
        }

        if (result.Publish is { } publish)
        {
            return Published(done, publish);
        }

        if (result.Unpublish is { } unpublish)
        {
            return Unpublished(done, unpublish);
        }

        return done;
    }

    private static TuiState Synced(TuiState state, SessionJob job, SyncReport report)
    {
        int deleted = report.DeletedLocally + report.DeletedRemotely;
        List<string> parts = [];
        if (job.Kind == JobKind.Resolve)
        {
            parts.Add($"{Count(report.Resolved.Length, "conflict")} resolved");
        }

        parts.Add($"{report.Uploaded.Files} uploaded");
        parts.Add($"{report.Downloaded.Files} downloaded");
        parts.Add($"{deleted} deleted");
        string conflicts = report.Conflicts.Length > 0 ? $", {Count(report.Conflicts.Length, "conflict")} left as it is" : string.Empty;
        string skipped = report.Skipped.Length > 0 ? $", {report.Skipped.Length} skipped" : string.Empty;
        string what = job.Kind == JobKind.Resolve ? "Resolve" : "Sync";

        TuiState next = state with
        {
            Banner = new Banner(
                report.Conflicts.IsEmpty
                    ? string.Create(CultureInfo.InvariantCulture, $"{state.Options.Symbols.Done} {what} finished  {string.Join(" · ", parts)} · the share is at revision {report.Revision}")
                    : string.Create(CultureInfo.InvariantCulture, $"{state.Options.Symbols.Done} {what} finished  {string.Join(" · ", parts)} · revision {report.Revision} · {Count(report.Conflicts.Length, "conflict")} left as it is"),
                report.Conflicts.Length > 0 || report.Skipped.Length > 0 ? Role.Here : Role.Ok),
        };
        next = Note(next, $"{what}: {string.Join(", ", parts)}{conflicts}{skipped}.", Role.Ok);
        foreach (SkippedPath skip in report.Skipped.Take(20))
        {
            next = Note(next, $"Skipped {skip.Path}: {skip.Detail}", Role.Muted);
        }

        foreach (string warning in report.Warnings)
        {
            next = Note(next, warning, Role.Conflict);
        }

        return next;
    }

    /// <summary>
    /// The banner says what went where and how to fetch it (<see cref="PushHandOff"/>); the activity
    /// list keeps the commands, one a line, to copy after the banner has moved on.
    /// </summary>
    private static TuiState Pushed(TuiState state, SessionJob job, PushReport report)
    {
        string share = report.ShareName?.Value ?? job.PushShare ?? "the share";
        string pushed = report.Created
            ? $"Created {share} and pushed {Count(report.Files, "file")} ({Text.Bytes(report.Bytes)})"
            : $"Pushed {Count(report.Files, "file")} ({Text.Bytes(report.Bytes)}) to {share}";
        string fetch = report.HandOff?.PullCommand is { } pull ? $"get them with: {pull}" : $"into {report.Target}/";
        string text = report.NothingToPush
            ? $"Nothing to push from {job.PushPath}."
            : $"{state.Options.Symbols.Done} {pushed} · {fetch}";
        TuiState next = state with { Banner = new Banner(text, report.Skipped.IsEmpty ? Role.Ok : Role.Here) };
        next = Note(next, $"Push: {job.PushPath} to {share}, {Count(report.Files, "file")} into {report.Target}/.", Role.Ok);
        foreach (SkippedPath skip in report.Skipped.Take(20))
        {
            next = Note(next, $"Not pushed {skip.Path}: {skip.Detail}", Role.Muted);
        }

        foreach (string warning in report.Warnings)
        {
            next = Note(next, warning, Role.Conflict);
        }

        // Last, so they head the activity list (newest first): the fetch, then the removal.
        if (report.HandOff is { } handOff)
        {
            if (handOff.DeleteCommand is { } delete)
            {
                next = Note(next, $"Then remove it: {delete}", Role.Text);
            }

            next = Note(next, handOff.PullCommand is { } command
                ? $"Get them with: {command}"
                : $"Get them with mysync pull {share} and the folder {report.Target}/.", Role.Text);
        }

        return next;
    }

    /// <summary>The link, in a dialog to copy it from, and in the activity list (which keeps it after the dialog closes).</summary>
    private static TuiState Published(TuiState state, PublishReport report)
    {
        string what = string.Create(CultureInfo.InvariantCulture, $"revision {report.Revision}, {Count(report.Files, "file")} ({Text.Bytes(report.Bytes)})");
        TuiState next = state with
        {
            Dialog = new PublishedDialog(report),
            Banner = report.Verified
                ? new Banner($"{state.Options.Symbols.Done} Published {report.Title}: {report.Url.AbsoluteUri}", Role.Ok)
                : new Banner($"Published, but the link couldn't be opened from outside. Check MYSYNC_PUBLISH_BASE_URL: {report.Url.AbsoluteUri}", Role.Here),
        };
        next = Note(next, $"Published {report.Title} ({what}): {report.Url.AbsoluteUri}", report.Verified ? Role.Ok : Role.Here);
        if (!report.Verified && report.VerificationDetail is { } detail)
        {
            next = Note(next, detail, Role.Conflict);
        }

        foreach (Domain.Publishing.UnpublishablePath skip in report.Skipped.Take(20))
        {
            next = Note(next, $"Not published {skip.Path.Value}: {skip.Reason}", Role.Muted);
        }

        foreach (string warning in report.Warnings)
        {
            next = Note(next, warning, Role.Conflict);
        }

        return next;
    }

    private static TuiState Unpublished(TuiState state, UnpublishReport report)
    {
        string title = state.Publications?.Items.FirstOrDefault(publication => publication.Id == report.PublishId)?.Title ?? report.PublishId.Value;
        TuiState next = state with { Banner = new Banner($"{state.Options.Symbols.Done} Took down {title}. Its link no longer works.", Role.Ok) };
        return Note(next, $"Unpublished {title} ({Count(report.BlobsDeleted, "file")} removed): {report.Url}", Role.Ok);
    }

    private static TuiState OnJobFailed(TuiState state, JobFailed failed)
    {
        TuiState done = state with { Running = null, Job = null };
        Error error = failed.Error;

        if (error.Code == "Sync.MassDeleteBlocked" && state.Status is { } status)
        {
            return Note(done with { Dialog = MassDelete(status) }, error.Description, Role.Conflict);
        }

        if (failed.Job.Kind == JobKind.Rescan)
        {
            done = done with { Problem = error };
        }

        return Note(done with { Banner = new Banner(error.Description, Role.Conflict) }, $"{Capital(failed.Job.Name)} failed: {error.Description}", Role.Conflict);
    }

    private static ConfirmDialog MassDelete(FolderStatus status)
    {
        int here = status.Entries.Count(entry => entry.Status == FileStatus.DeletedInShare);
        int files = status.Entries.Count(entry => entry.ExistsHere && !entry.IsFolder);
        int fromShare = status.Entries.Count(entry => entry.Status == FileStatus.DeletedHere);
        int shared = status.Entries.Count(entry => entry.Status != FileStatus.NewHere && !entry.IsFolder);

        return here >= fromShare
            ? new ConfirmDialog(
                ConfirmKind.MassDelete,
                $"This sync would delete {here} of {files} files here",
                ["The share no longer has them. That is more than half of this folder, so mysync stopped before changing anything."],
                $"Delete {Count(here, "file")} and sync")
            : new ConfirmDialog(
                ConfirmKind.MassDelete,
                $"This sync would remove {fromShare} of {shared} files from the share",
                ["They are gone from this folder. That is more than half of the share, so mysync stopped before changing anything."],
                $"Remove {Count(fromShare, "file")} and sync");
    }

    private static TuiState Refuse(TuiState state, Error error) =>
        Note(state with { Running = null, Banner = new Banner(error.Description, Role.Conflict) }, error.Description, Role.Conflict);

    private static TuiState WithDirection(TuiState state, TransferDirection direction, Func<DirectionProgress, DirectionProgress> change)
    {
        if (state.Job is not { } job)
        {
            return state;
        }

        DirectionProgress current = (direction == TransferDirection.Upload ? job.Upload : job.Download) ?? DirectionProgress.Planned(0, 0);
        DirectionProgress next = change(current);
        return state with { Job = direction == TransferDirection.Upload ? job with { Upload = next } : job with { Download = next } };
    }

    private static TuiState WithItem(TuiState state, string path, ItemState itemState)
    {
        if (state.Job is not { } job)
        {
            return state;
        }

        int index = job.Items.IndexOf(job.Items.FirstOrDefault(item => item.Path == path)!);
        if (index < 0)
        {
            // A publication copies the share's files, which the status may not list (ignored here, say): shown as they come.
            return job.Job.Kind == JobKind.Publish
                ? state with { Job = job with { Items = job.Items.Add(new JobItem(path, TransferDirection.Upload, "publish", 0, itemState)) } }
                : state;
        }

        return state with { Job = job with { Items = job.Items.SetItem(index, job.Items[index] with { State = itemState }) } };
    }

    // ----- the diff -----

    private static TuiState OnDiffLoaded(TuiState state, DiffLoaded loaded)
    {
        if (state.Diff is not { } diff || diff.Path != loaded.Path)
        {
            return state;
        }

        if (loaded.Error is not null || loaded.Diff is not { } response || response.Items.IsEmpty)
        {
            return state with { Diff = diff with { Loading = false, Error = loaded.Error?.Description ?? "There is nothing to compare." } };
        }

        return state with { Diff = diff with { Loading = false, Lines = DiffLines(response.Items[0], state.Options.Ascii) } };
    }

    internal static ImmutableArray<DiffLineView> DiffLines(PathDiff item, bool ascii)
    {
        ImmutableArray<DiffLineView>.Builder lines = ImmutableArray.CreateBuilder<DiffLineView>();
        string kind = item.Kind is { } conflict ? $"  {conflict.ToCode()}" : string.Empty;
        lines.Add(new DiffLineView($"{Visible(item.Path.Value, ascii)}{kind}", Role.Text));
        lines.Add(new DiffLineView($"yours {Side(item.Local)}    theirs {Side(item.Remote)}{(item.Remote?.UpdatedBy is { } who ? $" ({who})" : string.Empty)}", Role.Muted));

        foreach (DiffSection section in item.Sections)
        {
            lines.Add(new DiffLineView(string.Empty, Role.Text));
            lines.Add(new DiffLineView($"{section.Title}: {section.OldLabel} → {section.NewLabel}", Role.Muted));
            switch (section.Outcome)
            {
                case TextOutcome text:
                    foreach (DiffHunk hunk in text.Hunks)
                    {
                        lines.Add(new DiffLineView(hunk.Header, Role.Share));
                        foreach (DiffLine line in hunk.Lines)
                        {
                            Role role = line.Kind switch
                            {
                                DiffLineKind.Removed => Role.Conflict,
                                DiffLineKind.Added => Role.Ok,
                                _ => Role.Text,
                            };
                            lines.Add(new DiffLineView(line.Op + Visible(line.Text.TrimEnd('\r'), ascii), role));
                        }
                    }

                    break;
                case IdenticalOutcome:
                    lines.Add(new DiffLineView("Identical.", Role.Muted));
                    break;
                case BinaryOutcome:
                    lines.Add(new DiffLineView("Binary files: not compared line by line.", Role.Muted));
                    break;
                case TooLargeOutcome:
                    lines.Add(new DiffLineView("Too large to compare here.", Role.Muted));
                    break;
                case EolOnlyOutcome eol:
                    lines.Add(new DiffLineView($"Only line endings differ ({eol.Old} → {eol.New}).", Role.Muted));
                    break;
                case ExecOnlyOutcome exec:
                    lines.Add(new DiffLineView($"Only the executable bit differs ({(exec.OldExecutable ? "on" : "off")} → {(exec.NewExecutable ? "on" : "off")}).", Role.Muted));
                    break;
                case TypeMismatchOutcome type:
                    lines.Add(new DiffLineView(Visible(type.Description, ascii), Role.Muted));
                    break;
                default:
                    break;
            }
        }

        foreach (string note in item.Notes)
        {
            lines.Add(new DiffLineView(Visible(note, ascii), Role.Muted));
        }

        return lines.ToImmutable();
    }

    private static string Side(DiffSide? side)
    {
        if (side is null)
        {
            return "deleted";
        }

        return side.Size is { } size ? Text.Bytes(size) : "a folder";
    }

    /// <summary>File content made safe for the screen: control characters become visible placeholders, tabs four spaces.</summary>
    internal static string Visible(string text, bool ascii)
    {
        System.Text.StringBuilder visible = new(text.Length);
        foreach (char c in text)
        {
            if (c == '\t')
            {
                visible.Append("    ");
            }
            else if (c < 0x20)
            {
                visible.Append(ascii ? '?' : (char)(0x2400 + c));
            }
            else if (c == 0x7F)
            {
                visible.Append(ascii ? '?' : '␡');
            }
            else if (c is >= '\u0080' and <= '\u009F')
            {
                visible.Append('?');
            }
            else
            {
                visible.Append(c);
            }
        }

        return visible.ToString();
    }

    // ----- the list -----

    private static TuiState WithFilter(TuiState state, ListFilter filter) => WithRows(state with { Filter = filter }, resetSelection: true);

    /// <summary>Rebuilds the rows after the status, filter, search or collapsed folders changed, keeping the highlight on the same path when it is still there.</summary>
    internal static TuiState WithRows(TuiState state, bool resetSelection = false)
    {
        string? selectedPath = resetSelection ? null : state.SelectedRow?.Path;
        ImmutableArray<ListRow> rows = ListModel.Build(state.Status, state.Filter, state.Search, state.Collapsed);
        int total = state.Filter == ListFilter.All && state.Search.Length == 0
            ? rows.Length
            : ListModel.Build(state.Status, ListFilter.All, string.Empty, state.Collapsed).Length;
        int selected = 0;
        if (selectedPath is not null)
        {
            int found = rows.IndexOf(rows.FirstOrDefault(row => row.Path == selectedPath)!);
            selected = found >= 0 ? found : Math.Min(state.Selected, Math.Max(0, rows.Length - 1));
        }

        return Clamp(state with { Rows = rows, TotalRows = total, Selected = selected });
    }

    private static TuiState Move(TuiState state, int by) => Select(state, state.Selected + by);

    private static TuiState Select(TuiState state, int index) => Clamp(state with { Selected = index });

    /// <summary>The highlight inside the list, and the list scrolled so the highlight is visible.</summary>
    internal static TuiState Clamp(TuiState state)
    {
        int selected = Math.Clamp(state.Selected, 0, Math.Max(0, state.Rows.Length - 1));
        int height = state.ListHeight;
        int scroll = state.Scroll;
        if (selected < scroll)
        {
            scroll = selected;
        }
        else if (selected >= scroll + height)
        {
            scroll = selected - height + 1;
        }

        scroll = Math.Clamp(scroll, 0, Math.Max(0, state.Rows.Length - height));
        return state with { Selected = selected, Scroll = scroll };
    }

    private static TuiState Expand(TuiState state) =>
        state.SelectedRow is { IsFolder: true, Expanded: false } row ? WithRows(state with { Collapsed = state.Collapsed.Remove(row.Path) }) : state;

    private static TuiState CollapseOrUp(TuiState state)
    {
        if (state.SelectedRow is not { } row)
        {
            return state;
        }

        if (row.IsFolder && row.Expanded)
        {
            return WithRows(state with { Collapsed = state.Collapsed.Add(row.Path) });
        }

        int slash = row.Path.LastIndexOf('/');
        if (slash < 0)
        {
            return state;
        }

        string parent = row.Path[..slash];
        int index = state.Rows.IndexOf(state.Rows.FirstOrDefault(candidate => candidate.Path == parent && candidate.IsFolder)!);
        return index < 0 ? state : Select(state, index);
    }

    // ----- helpers -----

    internal static TuiState Note(TuiState state, string text, Role role)
    {
        ImmutableList<ActivityLine> activity = state.Activity.Insert(0, new ActivityLine(state.Now, text, role));
        return state with { Activity = activity.Count > MaxActivity ? activity.RemoveRange(MaxActivity, activity.Count - MaxActivity) : activity };
    }

    internal static string Count(int count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string DropLast(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        int cut = text.Length >= 2 && char.IsLowSurrogate(text[^1]) ? 2 : 1;
        return text[..^cut];
    }

    /// <summary>Where a push of <paramref name="item"/> lands in the other share, as the dialog previews it.</summary>
    internal static string LandsIn(TuiState state, string item, bool isFolder)
    {
        Result<PushTarget> target = PushTarget.Create(state.Options.HostName, state.Now);
        string name = item.Contains('/', StringComparison.Ordinal) ? item[(item.LastIndexOf('/') + 1)..] : item;
        string folder = target.IsSuccess ? target.Value.Candidate(1).Value : "<host>/<time>";
        return $"{folder}/{name}{(isFolder ? "/" : string.Empty)}";
    }
}
