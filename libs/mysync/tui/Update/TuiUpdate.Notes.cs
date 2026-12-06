using System.Collections.Immutable;
using MySync.Domain.Notes;
using MySync.Tui.Effects;
using MySync.Tui.Messages;
using MySync.Tui.Rendering;
using MySync.Tui.State;

namespace MySync.Tui.Update;

/// <summary>
/// The notes screen (CLAUDE.md §10e, §10d). Reading, adding and deleting notes are not jobs: they never
/// touch the folder, so they don't wait for one and no rescan follows. Note text is shown, never run.
/// </summary>
public static partial class TuiUpdate
{
    /// <summary><c>n</c>: the notes screen, read fresh each time it opens (the last list stays shown meanwhile).</summary>
    private static (TuiState, ImmutableArray<Effect>) OpenNotes(TuiState state) =>
        (state with { Screen = Screen.Notes, Notes = NotesView.Load(state.Notes), Banner = null }, [new LoadNotes()]);

    private static (TuiState, ImmutableArray<Effect>) OnNotesKey(TuiState state, KeyInput key)
    {
        NotesView view = state.Notes ?? NotesView.Load(null);
        TuiState Moved(int by) => state with { Notes = view with { Selected = Math.Clamp(view.Selected + by, 0, Math.Max(0, view.Items.Length - 1)), TextScroll = 0 } };
        TuiState Scrolled(int by) => state with { Notes = view with { TextScroll = ClampScroll(state, view, view.TextScroll + by) } };
        int page = NoteLayout.TextRows(state.Height);

        switch (key.Code)
        {
            case KeyCode.Up:
                return (Moved(-1), None);
            case KeyCode.Down:
                return (Moved(1), None);
            case KeyCode.PageUp:
                return (Scrolled(-page), None);
            case KeyCode.PageDown:
                return (Scrolled(page), None);
            case KeyCode.Escape:
                return (state with { Screen = Screen.Main, Banner = null }, None);
            case KeyCode.Character:
                break;
            default:
                return (state, None);
        }

        return key.Character switch
        {
            'k' => (Moved(-1), None),
            'j' => (Moved(1), None),
            'a' => (state with { Dialog = new NoteDialog(string.Empty, null), Banner = null }, None),
            'd' => (AskToDeleteNote(state, view.Current), None),
            'r' => (state with { Notes = NotesView.Load(view) }, [new LoadNotes()]),
            '?' => (state with { Dialog = new HelpDialog() }, None),
            'q' => state.IsBusy ? (AskToQuit(state), None) : (state, [new Quit(0)]),
            _ => (state, None),
        };
    }

    private static int ClampScroll(TuiState state, NotesView view, int scroll)
    {
        int lines = view.Current is { } note ? NoteLayout.Lines(note.Text, NoteLayout.TextWidth(state.Width)).Count : 0;
        return Math.Clamp(scroll, 0, Math.Max(0, lines - NoteLayout.TextRows(state.Height)));
    }

    private static TuiState AskToDeleteNote(TuiState state, Note? note) => note is null
        ? state
        : state with
        {
            Dialog = new ConfirmDialog(
                ConfirmKind.DeleteNote,
                $"Delete note {note.Id.ShortId}?",
                [$"\"{note.FirstLine}\" by {note.Author}", "It is removed for everyone who uses this share, at once. It can't be brought back."],
                "Delete",
                note.Id.Value),
            Banner = null,
        };

    private static (TuiState, ImmutableArray<Effect>) OnNoteDialogKey(TuiState state, NoteDialog dialog, KeyInput key)
    {
        switch (key.Code)
        {
            case KeyCode.Escape:
                return (state with { Dialog = null }, None);
            case KeyCode.Enter:
                if (dialog.Text.Trim().Length == 0)
                {
                    return (state with { Dialog = dialog with { Error = "Type the note first, or press Esc." } }, None);
                }

                return (state with { Dialog = null, Banner = new Banner("Adding the note…", Role.Muted) }, [new AddNote(dialog.Text)]);
            case KeyCode.Backspace:
                return (state with { Dialog = dialog with { Text = DropLast(dialog.Text), Error = null } }, None);
            case KeyCode.Character when !char.IsControl(key.Character) && dialog.Text.Length < NoteDialog.MaxLength:
                return (state with { Dialog = dialog with { Text = dialog.Text + key.Character, Error = null } }, None);
            default:
                return (state, None);
        }
    }

    private static TuiState OnNotesLoaded(TuiState state, NotesLoaded loaded)
    {
        NotesView view = state.Notes ?? NotesView.Load(null);
        if (loaded.Response is not { } response)
        {
            return state with { Notes = view with { Loading = false, Error = loaded.Error?.Description ?? "The notes couldn't be read.", SelectId = null } };
        }

        string? wanted = view.SelectId ?? view.Current?.Id.Value;
        ImmutableArray<Note> items = [.. response.Notes];
        int selected = wanted is null ? 0 : items.IndexOf(items.FirstOrDefault(note => note.Id.Value == wanted)!);
        if (selected < 0)
        {
            selected = Math.Min(view.Selected, items.Length - 1); // the highlighted one was deleted: its neighbour
        }

        bool sameNote = selected >= 0 && selected < items.Length && items[selected].Id.Value == view.Current?.Id.Value;
        NotesView next = new(false, items, Math.Clamp(selected, 0, Math.Max(0, items.Length - 1)), sameNote ? view.TextScroll : 0, null);
        TuiState updated = state with { Notes = next, NoteCount = response.Total, NewestNoteUtc = items.IsEmpty ? null : items[0].CreatedUtc };
        foreach (SharedKernel.Error warning in response.Warnings)
        {
            updated = Note(updated, warning.Description, Role.Conflict);
        }

        return updated;
    }

    private static (TuiState, ImmutableArray<Effect>) OnNoteAdded(TuiState state, NoteAdded added)
    {
        if (added.Response is not { } response)
        {
            string why = added.Error?.Description ?? "The note couldn't be added.";
            return (Note(state with { Banner = new Banner(why, Role.Conflict) }, why, Role.Conflict), None);
        }

        string text = $"Added note {response.Note.Id.ShortId}.";
        TuiState next = Note(state with { Banner = new Banner($"{state.Options.Symbols.Done} {text}", Role.Ok) }, text, Role.Ok);
        return (next with { Notes = NotesView.Load(next.Notes, response.Note.Id.Value) }, [new LoadNotes()]);
    }

    private static (TuiState, ImmutableArray<Effect>) OnNoteDeleted(TuiState state, NoteDeleted deleted)
    {
        if (deleted.Response is not { } response)
        {
            string why = deleted.Error?.Description ?? "The note couldn't be deleted.";
            return (Note(state with { Banner = new Banner(why, Role.Conflict) }, why, Role.Conflict), None);
        }

        string text = $"Deleted note {response.Id.ShortId}.";
        TuiState next = Note(state with { Banner = new Banner($"{state.Options.Symbols.Done} {text}", Role.Ok) }, text, Role.Ok);
        return (next with { Notes = NotesView.Load(next.Notes) }, [new LoadNotes()]);
    }
}
