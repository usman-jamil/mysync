using MySync.Application.Notes.Add;
using MySync.Application.Notes.Delete;
using MySync.Application.Notes.List;
using MySync.Application.Notes.Show;
using MySync.Application.Shares.Init;
using MySync.Application.UnitTests.TestSupport;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using SharedKernel;
using Shouldly;
using Xunit;

namespace MySync.Application.UnitTests.NotesAndKv;

/// <summary>Notes (CLAUDE.md §10e): add, list, show, delete, through the real handlers over the fakes.</summary>
public class NoteUseCaseTests
{
    private readonly SyncWorld _world = new();

    private async Task<Machine> SharedAsync(string name = "next-wave")
    {
        Machine machine = _world.Machine("usman@DEV-LAPTOP");
        machine.Folder.WriteFile("a.txt", "a");
        (await machine.CreateAsync(new InitShareCommand(ShareName.Create(name).Value))).ShouldSucceed();
        return machine;
    }

    private static ShareReference Ref(string value) => ShareReference.Parse(value).Value;

    private static Task<Result<AddNoteResponse>> AddAsync(Machine m, string text, string? share = null) =>
        m.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(share is null ? null : Ref(share), text));

    private static Task<Result<NoteListResponse>> ListAsync(Machine m, int? limit = null, string? share = null) =>
        m.AskAsync<ListNotesQuery, NoteListResponse>(new ListNotesQuery(share is null ? null : Ref(share), limit));

    [Fact]
    public async Task Add_Should_StoreTheNote_WithAuthorRevisionAndNormalisedText_AndWriteNothingElse()
    {
        Machine machine = await SharedAsync();
        IReadOnlyList<string> blobs = _world.Store.BlobNames;
        long revision = (await _world.HeadAsync(machine.ShareId)).Revision.Value;
        MySync.Domain.State.ShareState? stateBefore = machine.State.State;

        AddNoteResponse added = (await AddAsync(machine, "\r\n\r\nDeployed 4.2\r\nsee runbook  \r\n")).ShouldSucceed();

        added.Note.Text.ShouldBe("Deployed 4.2\nsee runbook");
        added.Note.Author.ShouldBe("usman@DEV-LAPTOP");
        added.Note.Revision.Value.ShouldBe(revision);
        added.ShareName!.Value.ShouldBe("next-wave");
        _world.Store.BlobNames.ShouldBe(blobs); // no manifest, no object
        machine.State.State.ShouldBe(stateBefore);
        _world.Notes.BlobNames.ShouldBe([$"shares/{machine.ShareId}/notes/{added.Note.Id.Value}.json"]);
    }

    [Theory]
    [InlineData("   \n\t\n", "Notes.Empty")]
    [InlineData("bell \u0007", "Notes.InvalidText")]
    [InlineData("esc \u001b[31m", "Notes.InvalidText")]
    public async Task Add_Should_RefuseText_ThatCantBeANote_BeforeTouchingStorage(string text, string code)
    {
        Machine machine = await SharedAsync();
        _world.Notes.Operations.Clear();

        (await AddAsync(machine, text)).ShouldFail().Code.ShouldBe(code);
        _world.Notes.Operations.ShouldBeEmpty();
    }

    [Fact]
    public async Task Add_Should_RefuseTooLongText()
    {
        Machine machine = await SharedAsync();
        (await AddAsync(machine, new string('x', Note.MaxTextBytes + 1))).ShouldFail().Code.ShouldBe("Notes.TooLong");
        (await AddAsync(machine, new string('x', Note.MaxTextBytes))).ShouldSucceed();
    }

    [Fact]
    public async Task Add_Should_TryANewId_WhenTheIdIsTaken()
    {
        Machine machine = await SharedAsync();
        int taken = 0;
        _world.Notes.BeforeCreate = async note =>
        {
            if (taken >= 2)
            {
                return;
            }

            taken++;
            Func<Note, Task>? hook = _world.Notes.BeforeCreate;
            _world.Notes.BeforeCreate = null; // "another machine" takes this ID first
            (await _world.Notes.CreateAsync(machine.ShareId, note, SyncWorld.Ct)).IsSuccess.ShouldBeTrue();
            _world.Notes.BeforeCreate = hook;
        };

        AddNoteResponse added = (await AddAsync(machine, "hello")).ShouldSucceed();
        _world.Notes.BlobNames.Count.ShouldBe(3);
        _world.Notes.BlobNames.ShouldContain(name => name.Contains(added.Note.Id.Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Add_Should_GiveUp_AfterTheBoundedNumberOfCollisions()
    {
        Machine machine = await SharedAsync();
        _world.Notes.BeforeCreate = async note =>
        {
            Func<Note, Task>? hook = _world.Notes.BeforeCreate;
            _world.Notes.BeforeCreate = null;
            await _world.Notes.CreateAsync(machine.ShareId, note, SyncWorld.Ct);
            _world.Notes.BeforeCreate = hook;
        };

        (await AddAsync(machine, "hello")).ShouldFail().Code.ShouldBe("Storage.AlreadyExists");
        _world.Notes.BlobNames.Count.ShouldBe(5);
    }

    [Fact]
    public async Task List_Should_ReturnNewestFirst_WithTheTotal_AndTheLimit()
    {
        Machine machine = await SharedAsync();
        for (int i = 0; i < 5; i++)
        {
            _world.Clock.UtcNow = _world.Clock.UtcNow.AddMinutes(1);
            (await AddAsync(machine, $"note {i}")).ShouldSucceed();
        }

        NoteListResponse all = (await ListAsync(machine)).ShouldSucceed();
        all.Total.ShouldBe(5);
        all.Notes.Select(n => n.Text).ShouldBe(["note 4", "note 3", "note 2", "note 1", "note 0"]);

        NoteListResponse two = (await ListAsync(machine, limit: 2)).ShouldSucceed();
        two.Total.ShouldBe(5);
        two.Notes.Select(n => n.Text).ShouldBe(["note 4", "note 3"]);
        _world.Notes.Operations.Count(op => op.StartsWith("get:", StringComparison.Ordinal)).ShouldBe(5 + 2); // only what's returned is downloaded
    }

    [Fact]
    public async Task List_Should_ReportMalformedNotes_AndSkipOnesDeletedMidListing()
    {
        Machine machine = await SharedAsync();
        AddNoteResponse first = (await AddAsync(machine, "one")).ShouldSucceed();
        _world.Clock.UtcNow = _world.Clock.UtcNow.AddMinutes(1);
        (await AddAsync(machine, "two")).ShouldSucceed();
        _world.Notes.Plant($"shares/{machine.ShareId}/notes/stray.json");
        _world.Notes.AfterList = shareId => _world.Notes.DeleteAsync(shareId, first.Note.Id, SyncWorld.Ct).GetAwaiter().GetResult();

        NoteListResponse listed = (await ListAsync(machine)).ShouldSucceed();

        listed.Notes.Select(n => n.Text).ShouldBe(["two"]);
        listed.Warnings.Select(w => w.Code).ShouldBe(["Notes.Malformed"]);
    }

    [Fact]
    public async Task List_Should_RefuseALimitBelowOne()
    {
        Machine machine = await SharedAsync();
        (await ListAsync(machine, limit: 0)).ShouldFail().Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task ShowAndDelete_Should_FindANote_ByFullOrShortIdOrPrefix()
    {
        Machine machine = await SharedAsync();
        NoteId id = (await AddAsync(machine, "hello")).ShouldSucceed().Note.Id;

        foreach (string typed in new[] { id.Value, id.ShortId, id.ShortId[..4].ToUpperInvariant() })
        {
            GetNoteResponse shown = (await machine.AskAsync<GetNoteQuery, GetNoteResponse>(new GetNoteQuery(null, typed))).ShouldSucceed();
            shown.Note.Text.ShouldBe("hello");
        }

        (await machine.AskAsync<GetNoteQuery, GetNoteResponse>(new GetNoteQuery(null, "abc"))).ShouldFail().Code.ShouldBe("Notes.NotFound");
        (await machine.SendAsync<DeleteNoteCommand, DeleteNoteResponse>(new DeleteNoteCommand(null, id.ShortId))).ShouldSucceed().Id.ShouldBe(id);
        _world.Notes.BlobNames.ShouldBeEmpty();
        (await machine.SendAsync<DeleteNoteCommand, DeleteNoteResponse>(new DeleteNoteCommand(null, id.ShortId))).ShouldFail().Code.ShouldBe("Notes.NotFound");
    }

    [Fact]
    public async Task Notes_Should_WorkFromAnyFolder_WithShare_AndRefuseOutsideAShareWithout()
    {
        await SharedAsync("next-wave");
        Machine elsewhere = _world.Machine("ali@SERVER01");

        (await AddAsync(elsewhere, "from a server", share: "next-wave")).ShouldSucceed().Note.Author.ShouldBe("ali@SERVER01");
        (await ListAsync(elsewhere, share: "next-wave")).ShouldSucceed().Total.ShouldBe(1);
        (await AddAsync(elsewhere, "no share")).ShouldFail().Code.ShouldBe("Shares.NotAShare");
        (await AddAsync(elsewhere, "x", share: "no-such-share")).ShouldFail().Code.ShouldBe("Shares.NameNotFound");
    }

    [Fact]
    public async Task Notes_Should_BeRefused_OnADeletedShare()
    {
        Machine machine = await SharedAsync();
        string shareId = machine.ShareId.ToString();
        (await machine.DeleteAsync()).ShouldSucceed();
        Machine other = _world.Machine("b");

        (await AddAsync(other, "x", share: shareId)).ShouldFail().Code.ShouldBe("Shares.Deleted");
    }
}
