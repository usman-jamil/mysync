using System.Collections.Immutable;
using MySync.Application.Sync.Pull;
using MySync.Application.Sync.Run;
using MySync.Domain.Sync;
using MySync.Domain.Sync.Pull;
using MySync.Tui.Effects;
using MySync.Tui.Messages;
using MySync.Tui.Update;
using MySync.Tui.State;
using MySync.Tui.Views;
using Shouldly;
using Xunit;
using static MySync.Tui.UnitTests.Fixtures;

namespace MySync.Tui.UnitTests;

/// <summary><c>g</c>: get the share's version of the highlighted file into a folder (CLAUDE.md §10d).</summary>
public class GetFileUpdateTests
{
    private const string Downloads = @"C:\Users\usman\Downloads";

    private static TuiState Ready() =>
        MainScreen() with { Options = Options() with { DownloadFolder = Downloads, HomeFolder = @"C:\Users\usman" } };

    private static string Row(Rendering.Frame frame, int y) => frame.ToText().Split('\n')[y];

    private static TuiState At(TuiState state, string path) => state with { Selected = state.Rows.IndexOf(state.Rows.First(row => row.Path == path)) };

    private static PullReport Report(int downloaded, int alreadyThere = 0, ImmutableArray<SkippedPath> skipped = default) => new(
        ShareId, null, Rev42, Downloads, DryRun: false, Latest: false, [], downloaded + alreadyThere, 4300,
        new TransferTotals(downloaded, 4300 * downloaded, 4300 * downloaded), new TransferTotals(alreadyThere, 4300 * alreadyThere, 0), 0, 0,
        skipped.IsDefault ? [] : skipped, []);

    [Theory]
    [InlineData("config/app.yml")]                 // changed here: the share's version, not the one on disk
    [InlineData("config/app.staging.yml")]         // changed in the share
    [InlineData("config/secrets.template.env")]    // synced
    [InlineData("deploy/deploy.ps1")]              // a conflict
    [InlineData("logs/install-2026-11-22.log")]    // new in the share
    [InlineData("old-readme.txt")]                 // deleted here
    public void G_OnAFileTheShareHas_Should_OpenTheDialog_WithTheDownloadsFolder(string path)
    {
        (TuiState state, ImmutableArray<Effect> effects) = Press(At(Ready(), path), KeyInput.Of('g'));

        effects.ShouldBeEmpty();
        GetFileDialog dialog = state.Dialog.ShouldBeOfType<GetFileDialog>();
        (dialog.Path, dialog.Folder, dialog.Error).ShouldBe((path, Downloads, null));
    }

    [Theory]
    [InlineData("deploy/notes.md", "The share has no version of this file.")]    // new here
    [InlineData("retired.cfg", "The share has no version of this file.")]        // deleted in the share
    [InlineData("cache/build.tmp", "The share has no version of this file.")]    // ignored
    [InlineData("deploy", "Only a single file can be got here. Get a folder with mysync pull.")]
    public void G_OnAnythingElse_Should_SaySo(string path, string message)
    {
        (TuiState state, ImmutableArray<Effect> effects) = Press(At(Ready(), path), KeyInput.Of('g'));

        effects.ShouldBeEmpty();
        state.Dialog.ShouldBeNull();
        state.Banner!.Text.ShouldBe(message);
    }

    [Fact]
    public void Enter_Should_SaveIntoTheFolder_AndShowProgress_UntilItIsSaved()
    {
        TuiState state = Press(At(Ready(), "config/app.yml"), KeyInput.Of('g')).State;

        (state, ImmutableArray<Effect> effects) = Press(state, Key(KeyCode.Enter));

        effects.ShouldBe([new SaveShareFile("config/app.yml", Downloads)]);
        state.Dialog.ShouldBeNull();
        state.Getting.ShouldBe(new GetFileView("config/app.yml", Downloads, 4300, 0));
        state.Running.ShouldBeNull(); // not a job

        state = TuiUpdate.Update(state, new ShareFileProgress(2150)).State;
        Row(Screens.Render(state), 6).ShouldContain("Getting the share's version of config/app.yml  2.1 KB of 4.2 KB (50%)");

        state = TuiUpdate.Update(state, new ShareFileSaved(Report(1), null)).State;
        state.Getting.ShouldBeNull();
        state.Banner!.Text.ShouldBe(@"✓ Saved the share's version of config/app.yml to C:\Users\usman\Downloads\app.yml");
        state.Activity[0].Text.ShouldBe(@"Saved the share's version of config/app.yml to C:\Users\usman\Downloads\app.yml");
    }

    [Fact]
    public void TheFolder_Should_BeEditable_AndRelativeOrHomeFoldersWorkedOut()
    {
        TuiState state = Press(At(Ready(), "config/app.yml"), KeyInput.Of('g')).State;
        state = Press(state, [.. Enumerable.Repeat(Key(KeyCode.Backspace), Downloads.Length)]).State;
        Press(state, Key(KeyCode.Enter)).Effects.ShouldBeEmpty(); // nothing typed

        state = Type(state, @"~\Desktop\.\out").State;
        state.Dialog.ShouldBeOfType<GetFileDialog>().Error.ShouldBeNull();
        Press(state, Key(KeyCode.Enter)).Effects.ShouldBe([new SaveShareFile("config/app.yml", @"C:\Users\usman\Desktop\out")]);
    }

    [Theory]
    [InlineData(@"C:\deploy\config")]
    [InlineData(@"C:\deploy\config\logs")]
    [InlineData("logs")]                 // relative: inside the share's folder
    [InlineData(@"..\config\x")]
    public void AFolderInsideThisSharesFolder_Should_BeRefused_AsPullRefusesIt(string folder)
    {
        TuiState state = Press(At(Ready(), "config/app.yml"), KeyInput.Of('g')).State;
        state = Press(state, [.. Enumerable.Repeat(Key(KeyCode.Backspace), Downloads.Length)]).State;

        state = Type(state, folder).State;

        state.Dialog.ShouldBeOfType<GetFileDialog>().Error.ShouldBe(PullErrors.DestinationIsTheShare(@"C:\deploy\config", "app-config").Description);
        Press(state, Key(KeyCode.Enter)).Effects.ShouldBeEmpty();
    }

    [Fact]
    public void AFolderBesideThisSharesFolder_Should_BeFine()
    {
        TuiState state = Press(At(Ready(), "config/app.yml"), KeyInput.Of('g')).State;
        state = Press(state, [.. Enumerable.Repeat(Key(KeyCode.Backspace), Downloads.Length)]).State;

        state = Type(state, @"C:\deploy\config-copy").State;

        state.Dialog.ShouldBeOfType<GetFileDialog>().Error.ShouldBeNull();
    }

    [Fact]
    public void Esc_Should_CloseTheDialog_AndThenCancelTheSave()
    {
        TuiState state = Press(At(Ready(), "config/app.yml"), KeyInput.Of('g')).State;
        Press(state, Key(KeyCode.Escape)).State.Dialog.ShouldBeNull();

        state = Press(state, Key(KeyCode.Enter)).State;
        (state, ImmutableArray<Effect> effects) = Press(state, Key(KeyCode.Escape));
        effects.ShouldBe([new CancelSave()]);
        state.Getting!.Cancelling.ShouldBeTrue();
        Row(Screens.Render(state), 6).ShouldContain("Stopping: config/app.yml");

        state = TuiUpdate.Update(state, new ShareFileSaved(null, null, Cancelled: true)).State;
        state.Getting.ShouldBeNull();
        state.Banner!.Text.ShouldBe("Stopped getting config/app.yml. Nothing was saved.");
    }

    [Fact]
    public void ASecondG_WhileOneIsSaving_Should_Wait()
    {
        TuiState state = Press(Press(At(Ready(), "config/app.yml"), KeyInput.Of('g')).State, Key(KeyCode.Enter)).State;

        (state, ImmutableArray<Effect> effects) = Press(At(state, "README.md"), KeyInput.Of('g'));

        effects.ShouldBeEmpty();
        state.Dialog.ShouldBeNull();
        state.Banner!.Text.ShouldBe("Wait for the file to be saved, or press Esc to cancel it.");
    }

    [Fact]
    public void AFailure_Should_BeTheBanner_WithItsOwnText()
    {
        TuiState state = Press(Press(At(Ready(), "config/app.yml"), KeyInput.Of('g')).State, Key(KeyCode.Enter)).State;
        SharedKernel.Error occupied = PullErrors.DestinationOccupied(1, ["app.yml"], overwrite: false);

        state = TuiUpdate.Update(state, new ShareFileSaved(null, occupied)).State;

        state.Getting.ShouldBeNull();
        state.Banner!.Text.ShouldBe(occupied.Description);
        state.Banner.Role.ShouldBe(Rendering.Role.Conflict);
    }

    [Fact]
    public void TheSameFileAlreadyThere_Should_SaySo()
    {
        TuiState state = Press(Press(At(Ready(), "config/app.yml"), KeyInput.Of('g')).State, Key(KeyCode.Enter)).State;

        state = TuiUpdate.Update(state, new ShareFileSaved(Report(0, alreadyThere: 1), null)).State;

        state.Banner!.Text.ShouldBe(@"✓ C:\Users\usman\Downloads\app.yml already has the share's version of config/app.yml.");
    }

    [Fact]
    public void ADamagedObject_Should_SayItWasntSaved()
    {
        TuiState state = Press(Press(At(Ready(), "config/app.yml"), KeyInput.Of('g')).State, Key(KeyCode.Enter)).State;

        state = TuiUpdate.Update(state, new ShareFileSaved(Report(0, skipped: [new SkippedPath("app.yml", SkipCause.ApplyFailed, "the share's copy is damaged")]), null)).State;

        state.Banner!.Text.ShouldBe("config/app.yml wasn't saved: the share's copy is damaged");
    }

    [Fact]
    public void TheKey_Should_BeInTheKeyBar_AndTheHelp()
    {
        Row(Screens.Render(MainScreen(140, 30)), 29).ShouldContain("g  Get");
        string help = Screens.Render(Press(MainScreen(), KeyInput.Of('?')).State).ToText();
        help.ShouldContain("get the share's version of a file");
    }
}
