using System.Collections.Immutable;
using MySync.Application.Notes.Add;
using MySync.Application.Notes.Delete;
using MySync.Application.Session;
using MySync.Domain.Notes;
using MySync.Domain.Storage;
using MySync.Tui.Effects;
using MySync.Tui.Messages;
using MySync.Tui.Rendering;
using MySync.Tui.State;
using MySync.Tui.Update;
using MySync.Tui.Views;
using Shouldly;
using Xunit;
using static MySync.Tui.UnitTests.Fixtures;

namespace MySync.Tui.UnitTests;

/// <summary>The notes screen's keys, its dialog and confirmation, and the messages the session answers with (CLAUDE.md §10d, §10e).</summary>
public class NotesUpdateTests
{
    [Fact]
    public void N_Should_OpenTheNotes_AndReadThem()
    {
        (TuiState opened, ImmutableArray<Effect> effects) = Press(MainScreen(), KeyInput.Of('n'));

        effects.ShouldBe([new LoadNotes()]);
        opened.Screen.ShouldBe(Screen.Notes);
        opened.Notes!.Loading.ShouldBeTrue();

        TuiState listed = NotesScreen();
        listed.Notes!.Loading.ShouldBeFalse();
        listed.Notes.Items.Select(note => note.Id.ShortId).ShouldBe(["5eed0003", "5eed0002", "5eed0001"]);
        listed.Notes.Current!.Id.ShortId.ShouldBe("5eed0003");
    }

    [Fact]
    public void N_WhileARescanRuns_Should_StillOpenTheNotes()
    {
        // Reading notes isn't a job: it doesn't wait for one. (A sync's progress view takes the keys itself.)
        (TuiState opened, ImmutableArray<Effect> effects) = Press(Apply(MainScreen(), new SessionMsg(new JobStarted(SessionJob.Rescan))), KeyInput.Of('n'));

        opened.Screen.ShouldBe(Screen.Notes);
        effects.ShouldBe([new LoadNotes()]);
    }

    [Fact]
    public void Reopening_Should_KeepTheLastList_WhileItReadsAgain()
    {
        TuiState state = Press(NotesScreen(), Key(KeyCode.Escape), KeyInput.Of('n')).State;

        state.Notes!.Loading.ShouldBeTrue();
        state.Notes.Items.Length.ShouldBe(3);
    }

    [Fact]
    public void Moving_Should_StopAtTheEnds_AndStartTheTextAtTheTop()
    {
        TuiState state = Press(NotesScreen(), Key(KeyCode.Down), KeyInput.Of('j'), KeyInput.Of('j')).State;
        state.Notes!.Selected.ShouldBe(2);

        state = state with { Notes = state.Notes with { TextScroll = 3 } };
        state = Press(state, Key(KeyCode.Up), KeyInput.Of('k'), KeyInput.Of('k')).State;
        state.Notes!.Selected.ShouldBe(0);
        state.Notes.TextScroll.ShouldBe(0);
    }

    [Fact]
    public void PageKeys_Should_ScrollALongNote_WithinItsLines()
    {
        Note longNote = NoteOf(9, string.Join('\n', Enumerable.Range(1, 25).Select(i => $"line {i}")), 5);
        TuiState state = NotesScreen(100, 30, false, longNote);
        int page = NoteLayout.TextRows(30);

        state = Press(state, Key(KeyCode.PageDown)).State;
        state.Notes!.TextScroll.ShouldBe(page);

        state = Press(state, Key(KeyCode.PageDown), Key(KeyCode.PageDown)).State;
        state.Notes!.TextScroll.ShouldBe(25 - page); // the last page, no further

        state = Press(state, Key(KeyCode.PageUp), Key(KeyCode.PageUp), Key(KeyCode.PageUp)).State;
        state.Notes!.TextScroll.ShouldBe(0);
    }

    [Fact]
    public void PageKeys_OnAShortNote_Should_NotScroll()
    {
        Press(NotesScreen(), Key(KeyCode.PageDown)).State.Notes!.TextScroll.ShouldBe(0);
    }

    [Fact]
    public void Esc_Should_GoBackToTheFolder()
    {
        TuiState state = Press(NotesScreen(), Key(KeyCode.Escape)).State;

        state.Screen.ShouldBe(Screen.Main);
        state.NoteCount.ShouldBe(3);
    }

    [Fact]
    public void R_Should_ReadTheNotesAgain()
    {
        (TuiState state, ImmutableArray<Effect> effects) = Press(NotesScreen(), KeyInput.Of('r'));

        effects.ShouldBe([new LoadNotes()]);
        state.Notes!.Loading.ShouldBeTrue();
    }

    [Fact]
    public void QuestionMark_Should_OpenTheHelp_AndQ_Should_Quit()
    {
        Press(NotesScreen(), KeyInput.Of('?')).State.Dialog.ShouldBeOfType<HelpDialog>();
        Press(NotesScreen(), KeyInput.Of('q')).Effects.ShouldBe([new Quit(0)]);
    }

    [Fact]
    public void A_Should_OpenAnEmptyDialog_AndEsc_Should_CloseIt_WithoutAdding()
    {
        TuiState state = Press(NotesScreen(), KeyInput.Of('a')).State;
        state.Dialog.ShouldBe(new NoteDialog(string.Empty, null));

        (TuiState closed, ImmutableArray<Effect> effects) = Press(Type(state, "half a thought").State, Key(KeyCode.Escape));
        closed.Dialog.ShouldBeNull();
        closed.Screen.ShouldBe(Screen.Notes);
        effects.ShouldBeEmpty();
    }

    [Fact]
    public void TheDialog_Should_TakeEveryKey_AsText()
    {
        // Keys that do something on the screen (q quits, d deletes, r reloads) are text inside the field.
        (TuiState state, ImmutableArray<Effect> effects) = Type(Press(NotesScreen(), KeyInput.Of('a')).State, "qdr?");

        state.Dialog.ShouldBe(new NoteDialog("qdr?", null));
        effects.ShouldBeEmpty();
    }

    [Fact]
    public void Enter_OnAnEmptyNote_Should_SayWhat_AndAddNothing()
    {
        (TuiState state, ImmutableArray<Effect> effects) = Press(Type(Press(NotesScreen(), KeyInput.Of('a')).State, "   ").State, Key(KeyCode.Enter));

        effects.ShouldBeEmpty();
        state.Dialog.ShouldBe(new NoteDialog("   ", "Type the note first, or press Esc."));

        // Typing again clears the message.
        ((NoteDialog)Type(state, "x").State.Dialog!).Error.ShouldBeNull();
    }

    [Fact]
    public void Enter_Should_AddTheNote()
    {
        (TuiState state, ImmutableArray<Effect> effects) = Press(Type(Press(NotesScreen(), KeyInput.Of('a')).State, "Back on Monday").State, Key(KeyCode.Enter));

        effects.ShouldBe([new AddNote("Back on Monday")]);
        state.Dialog.ShouldBeNull();
        state.Banner!.Text.ShouldBe("Adding the note…");
    }

    [Fact]
    public void TheDialog_Should_StopAt500Characters_AndBackspace_Should_RemoveOne()
    {
        TuiState state = Type(Press(NotesScreen(), KeyInput.Of('a')).State, new string('x', NoteDialog.MaxLength + 20)).State;
        ((NoteDialog)state.Dialog!).Text.Length.ShouldBe(500);

        state = Press(state, Key(KeyCode.Backspace)).State;
        ((NoteDialog)state.Dialog!).Text.Length.ShouldBe(499);
    }

    [Fact]
    public void D_Should_AskFirst_NamingTheNote_AndY_Should_DeleteIt()
    {
        TuiState asked = Press(NotesScreen(), KeyInput.Of('j'), KeyInput.Of('d')).State;

        ConfirmDialog confirm = asked.Dialog.ShouldBeOfType<ConfirmDialog>();
        confirm.Kind.ShouldBe(ConfirmKind.DeleteNote);
        confirm.Title.ShouldBe("Delete note 5eed0002?");
        confirm.Lines[0].ShouldBe("\"Deploy config for web03 is in config/app.staging.yml\" by usman@DEV-LAPTOP");

        Press(asked, Key(KeyCode.Enter)).State.Dialog.ShouldBe(confirm); // Enter alone does nothing
        Press(asked, KeyInput.Of('n')).Effects.ShouldBeEmpty();

        (TuiState deleting, ImmutableArray<Effect> effects) = Press(asked, KeyInput.Of('y'));
        effects.ShouldBe([new DeleteNote(ThreeNotes()[1].Id.Value)]);
        deleting.Dialog.ShouldBeNull();
        deleting.Banner!.Text.ShouldBe("Deleting the note…");
    }

    [Fact]
    public void D_WithNoNotes_Should_DoNothing()
    {
        TuiState empty = Apply(Press(MainScreen(), KeyInput.Of('n')).State, new NotesLoaded(NoteList(), null));

        Press(empty, KeyInput.Of('d')).State.Dialog.ShouldBeNull();
    }

    [Fact]
    public void AnAddedNote_Should_SaySo_AndReadTheListAgain_HighlightingIt()
    {
        Note added = NoteOf(4, "Back on Monday", 0, "usman@DEV-LAPTOP");
        TuiState state = Press(NotesScreen(), KeyInput.Of('j'), KeyInput.Of('j')).State;

        (TuiState done, ImmutableArray<Effect> effects) = TuiUpdate.Update(state, new NoteAdded(new AddNoteResponse(ShareId, null, added), null));

        effects.ShouldBe([new LoadNotes()]);
        done.Banner!.Text.ShouldBe("✓ Added note 5eed0004.");
        done.Activity[0].Text.ShouldBe("Added note 5eed0004.");

        TuiState listed = Apply(done, new NotesLoaded(NoteList([added, .. ThreeNotes()]), null));
        listed.Notes!.Current!.Id.ShouldBe(added.Id);
        listed.NoteCount.ShouldBe(4);
        listed.NewestNoteUtc.ShouldBe(added.CreatedUtc);
    }

    [Fact]
    public void ADeletedNote_Should_SaySo_AndHighlightItsNeighbour()
    {
        Note[] notes = ThreeNotes();
        TuiState state = Press(NotesScreen(), KeyInput.Of('j')).State;

        (TuiState done, ImmutableArray<Effect> effects) = TuiUpdate.Update(state, new NoteDeleted(new DeleteNoteResponse(ShareId, notes[1].Id), null));
        effects.ShouldBe([new LoadNotes()]);
        done.Banner!.Text.ShouldBe("✓ Deleted note 5eed0002.");

        TuiState listed = Apply(done, new NotesLoaded(NoteList(notes[0], notes[2]), null));
        listed.Notes!.Current!.Id.ShouldBe(notes[2].Id);
        listed.NoteCount.ShouldBe(2);
    }

    [Fact]
    public void DeletingTheLastNote_Should_LeaveAnEmptyList()
    {
        Note only = NoteOf(1, "only", 3);
        TuiState state = NotesScreen(100, 30, false, only);

        TuiState listed = Apply(Apply(state, new NoteDeleted(new DeleteNoteResponse(ShareId, only.Id), null)), new NotesLoaded(NoteList(), null));

        listed.Notes!.Items.ShouldBeEmpty();
        listed.Notes.Current.ShouldBeNull();
        listed.NoteCount.ShouldBe(0);
        listed.NewestNoteUtc.ShouldBeNull();
    }

    [Fact]
    public void AReload_Should_KeepTheHighlightedNote_AndItsScroll()
    {
        Note[] notes = ThreeNotes();
        Note newer = NoteOf(7, "newer", 1);
        TuiState state = Press(NotesScreen(), KeyInput.Of('j'), KeyInput.Of('r')).State;
        state = state with { Notes = state.Notes! with { TextScroll = 0 } };

        TuiState listed = Apply(state, new NotesLoaded(NoteList([newer, .. notes]), null));

        listed.Notes!.Current!.Id.ShouldBe(notes[1].Id);
        listed.Notes.Selected.ShouldBe(2);
    }

    [Fact]
    public void FailedAddsAndDeletes_Should_ShowWhy_AndChangeNothing()
    {
        TuiState state = NotesScreen();

        (TuiState notAdded, ImmutableArray<Effect> addEffects) = TuiUpdate.Update(state, new NoteAdded(null, StorageErrors.Unauthorized));
        addEffects.ShouldBeEmpty();
        notAdded.Banner!.Role.ShouldBe(Role.Conflict);
        notAdded.Banner.Text.ShouldBe(StorageErrors.Unauthorized.Description);
        notAdded.Notes.ShouldBe(state.Notes);

        (TuiState notDeleted, ImmutableArray<Effect> deleteEffects) = TuiUpdate.Update(state, new NoteDeleted(null, NoteErrors.NotFound("5eed0002")));
        deleteEffects.ShouldBeEmpty();
        notDeleted.Banner!.Text.ShouldStartWith("No note '5eed0002'");
        notDeleted.Activity[0].Role.ShouldBe(Role.Conflict);
    }

    [Fact]
    public void AListThatCouldntBeRead_Should_ShowWhy()
    {
        TuiState state = Apply(Press(MainScreen(), KeyInput.Of('n')).State, new NotesLoaded(null, StorageErrors.Unreachable));

        state.Notes!.Loading.ShouldBeFalse();
        state.Notes.Error.ShouldBe(StorageErrors.Unreachable.Description);
    }

    [Fact]
    public void ListWarnings_Should_GoToTheActivityList()
    {
        TuiState state = Press(MainScreen(), KeyInput.Of('n')).State;
        Application.Notes.List.NoteListResponse response = NoteList(ThreeNotes()) with { Warnings = [NoteErrors.Malformed("shares/x/notes/bad.json")] };

        TuiState listed = Apply(state, new NotesLoaded(response, null));

        listed.Activity[0].Text.ShouldContain("bad.json");
        listed.Notes!.Items.Length.ShouldBe(3);
    }

    [Fact]
    public void ARescan_Should_TakeTheNoteCount_FromTheStatus()
    {
        FolderStatus status = Status() with { NoteCount = 2, NewestNoteUtc = Now.AddHours(-3) };

        TuiState state = MainScreen(status: status);

        state.NoteCount.ShouldBe(2);
        state.NewestNoteUtc.ShouldBe(Now.AddHours(-3));
    }

    [Fact]
    public void TheHeader_Should_SayHowManyNotes_AndTheNewest_WhenThereIsRoom()
    {
        FolderStatus status = Status() with { NoteCount = 3, NewestNoteUtc = Now.AddHours(-2) };

        static string Header(int width, FolderStatus folder) => Row(Screens.Render(MainScreen(width, 30, false, folder)), 1);

        Header(130, status).ShouldContain("ali@SERVER01 · 3 notes, newest 2 hours ago");
        Header(100, status).ShouldContain("ali@SERVER01 · 3 notes ");
        Header(80, status).ShouldNotContain("note");
        Header(130, status with { NoteCount = 1 }).ShouldContain("· 1 note, newest");
        Header(130, status with { NoteCount = 0, NewestNoteUtc = null }).ShouldNotContain("note");
        Header(130, Status()).ShouldNotContain("note"); // unknown: the listing failed
    }

    private static string Row(Frame frame, int y) => frame.ToText().Split('\n')[y];
}
