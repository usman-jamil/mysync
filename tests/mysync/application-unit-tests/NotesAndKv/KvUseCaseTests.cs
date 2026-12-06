using MySync.Application.KeyValues.Delete;
using MySync.Application.KeyValues.Export;
using MySync.Application.KeyValues.Get;
using MySync.Application.KeyValues.List;
using MySync.Application.KeyValues.Set;
using MySync.Application.Notes.Add;
using MySync.Application.Shares.Delete;
using MySync.Application.Shares.GetInfo;
using MySync.Application.Shares.Init;
using MySync.Application.UnitTests.TestSupport;
using MySync.Domain.KeyValues;
using MySync.Domain.Shares;
using SharedKernel;
using Shouldly;
using Xunit;

namespace MySync.Application.UnitTests.NotesAndKv;

/// <summary>Key/value pairs (CLAUDE.md §10f) through the real handlers, and how delete and info see notes and pairs.</summary>
public class KvUseCaseTests
{
    private const string Secret = "s3cr3t-Pa55word!";

    private readonly SyncWorld _world = new();

    private async Task<Machine> SharedAsync()
    {
        Machine machine = _world.Machine("usman@DEV-LAPTOP");
        machine.Folder.WriteFile("a.txt", "a");
        (await machine.CreateAsync(new InitShareCommand(ShareName.Create("next-wave").Value))).ShouldSucceed();
        return machine;
    }

    private static Task<Result<SetKvResponse>> SetAsync(Machine m, string key, string value) =>
        m.SendAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(null, key, value));

    private static Task<Result<KvEntry>> GetAsync(Machine m, string key) => m.AskAsync<GetKvQuery, KvEntry>(new GetKvQuery(null, key));

    private static Task<Result<KvExportResponse>> ExportAsync(Machine m, KvExportFormat format) =>
        m.AskAsync<ExportKvQuery, KvExportResponse>(new ExportKvQuery(null, format));

    [Fact]
    public async Task Set_Should_CreateThenReplace_AndGet_Should_ReturnTheExactValue()
    {
        Machine machine = await SharedAsync();
        IReadOnlyList<string> blobs = _world.Store.BlobNames;

        SetKvResponse created = (await SetAsync(machine, "DB_PASSWORD", "  first\n")).ShouldSucceed();
        created.Replaced.ShouldBeFalse();
        created.UpdatedBy.ShouldBe("usman@DEV-LAPTOP");
        created.ShareName!.Value.ShouldBe("next-wave");

        _world.Clock.Advance(TimeSpan.FromMinutes(1));
        Machine other = _world.Machine("ali@SERVER01");
        SetKvResponse replaced = (await other.SendAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(ShareReference.Parse("next-wave").Value, "DB_PASSWORD", Secret))).ShouldSucceed();
        replaced.Replaced.ShouldBeTrue();

        KvEntry entry = (await GetAsync(machine, "DB_PASSWORD")).ShouldSucceed();
        entry.Value.ShouldBe(Secret);
        entry.UpdatedBy.ShouldBe("ali@SERVER01");
        _world.Store.BlobNames.ShouldBe(blobs); // no manifest, no object
    }

    [Fact]
    public async Task Set_Should_AllowAnEmptyValue_AndRefuseBadOnes_BeforeTouchingStorage()
    {
        Machine machine = await SharedAsync();
        (await SetAsync(machine, "EMPTY", "")).ShouldSucceed();
        (await GetAsync(machine, "EMPTY")).ShouldSucceed().Value.ShouldBe("");

        _world.KeyValues.Operations.Clear();
        (await SetAsync(machine, "NUL", "a\0b")).ShouldFail().Code.ShouldBe("Kv.InvalidValue");
        (await SetAsync(machine, "BIG", new string('x', KvEntry.MaxValueBytes + 1))).ShouldFail().Code.ShouldBe("Kv.ValueTooLong");
        Error badKey = (await SetAsync(machine, Secret, "x")).ShouldFail();
        badKey.Code.ShouldBe("Kv.InvalidKey");
        badKey.Description.ShouldNotContain(Secret);
        _world.KeyValues.Operations.ShouldBeEmpty();
    }

    [Fact]
    public async Task Set_Should_RefuseANewKey_ThatDiffersOnlyByCase()
    {
        Machine machine = await SharedAsync();
        (await SetAsync(machine, "Api_Key", Secret)).ShouldSucceed();

        Error error = (await SetAsync(machine, "API_KEY", "other")).ShouldFail();
        error.Code.ShouldBe("Kv.CaseCollision");
        error.Description.ShouldNotContain(Secret);
        (await SetAsync(machine, "Api_Key", "again")).ShouldSucceed().Replaced.ShouldBeTrue();
    }

    [Fact]
    public async Task List_Should_ShowKeysInOrder_WithoutDownloadingAnyValue()
    {
        Machine machine = await SharedAsync();
        (await SetAsync(machine, "b", "2")).ShouldSucceed();
        (await SetAsync(machine, "A", "1")).ShouldSucceed();
        (await SetAsync(machine, "a.b-c", "3")).ShouldSucceed();
        _world.KeyValues.Plant($"shares/{machine.ShareId}/kv/not a key.json");
        int gets = _world.KeyValues.Gets;

        KvListResponse listed = (await machine.AskAsync<ListKvQuery, KvListResponse>(new ListKvQuery())).ShouldSucceed();

        listed.Keys.Select(k => k.Key.Value).ShouldBe(["A", "a.b-c", "b"]);
        listed.Warnings.Select(w => w.Code).ShouldBe(["Kv.Malformed"]);
        _world.KeyValues.Gets.ShouldBe(gets);
    }

    [Fact]
    public async Task GetAndDelete_Should_SayNotFound_ForAMissingKey()
    {
        Machine machine = await SharedAsync();
        (await GetAsync(machine, "NOPE")).ShouldFail().Code.ShouldBe("Kv.NotFound");
        (await machine.SendAsync<DeleteKvCommand, DeleteKvResponse>(new DeleteKvCommand(null, "NOPE"))).ShouldFail().Code.ShouldBe("Kv.NotFound");

        (await SetAsync(machine, "K", "v")).ShouldSucceed();
        (await machine.SendAsync<DeleteKvCommand, DeleteKvResponse>(new DeleteKvCommand(null, "K"))).ShouldSucceed();
        (await GetAsync(machine, "K")).ShouldFail().Code.ShouldBe("Kv.NotFound");
    }

    [Fact]
    public async Task Export_Should_FormatEveryPair_AndWarnAboutKeysLeftOut()
    {
        Machine machine = await SharedAsync();
        (await SetAsync(machine, "B", "two words")).ShouldSucceed();
        (await SetAsync(machine, "A", "1")).ShouldSucceed();
        (await SetAsync(machine, "app.url", "https://x")).ShouldSucceed();

        KvExportResponse dotenv = (await ExportAsync(machine, KvExportFormat.Dotenv)).ShouldSucceed();
        dotenv.Text.ShouldBe("A=\"1\"\nB=\"two words\"\n");
        dotenv.Warnings.Select(w => w.Code).ShouldBe(["Kv.NotAnEnvironmentName"]);
        dotenv.Warnings[0].Description.ShouldNotContain("https://x");
        dotenv.ToString().ShouldNotContain("two words");

        KvExportResponse json = (await ExportAsync(machine, KvExportFormat.Json)).ShouldSucceed();
        json.Warnings.ShouldBeEmpty();
        json.Values.Select(v => v.Key.Value).ShouldBe(["A", "B", "app.url"]);
    }

    [Fact]
    public async Task Export_Should_WarnAboutAPairThatCantBeRead()
    {
        Machine machine = await SharedAsync();
        (await SetAsync(machine, "A", "1")).ShouldSucceed();
        _world.KeyValues.Plant($"shares/{machine.ShareId}/kv/B.json"); // listed as B, unreadable

        KvExportResponse export = (await ExportAsync(machine, KvExportFormat.Shell)).ShouldSucceed();

        export.Values.Select(v => v.Key.Value).ShouldBe(["A"]);
        export.Warnings.Select(w => w.Code).ShouldBe(["Kv.Malformed"]);
    }

    [Fact]
    public async Task Commands_Should_NeverShowAValue_InTheirTextForm()
    {
        new SetKvCommand(null, "K", Secret).ToString().ShouldNotContain(Secret);
        KvEntry.Create(KvKey.Create("K").Value, Secret, DateTimeOffset.UnixEpoch, "me").Value.ToString().ShouldNotContain(Secret);

        Machine machine = await SharedAsync();
        Error error = (await SetAsync(machine, "API_KEY", Secret + "\0")).ShouldFail();
        error.Description.ShouldNotContain(Secret);
    }

    [Fact]
    public async Task DeleteShare_Should_RemoveNotesAndPairs_AndSayHowMany()
    {
        Machine machine = await SharedAsync();
        (await machine.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(null, "one"))).ShouldSucceed();
        (await machine.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(null, "two"))).ShouldSucceed();
        (await SetAsync(machine, "A", "1")).ShouldSucceed();

        DeleteShareResponse deleted = (await machine.DeleteAsync()).ShouldSucceed();

        deleted.NotesRemoved.ShouldBe(2);
        deleted.KeysRemoved.ShouldBe(1);
        _world.Notes.BlobNames.ShouldBeEmpty();
        _world.KeyValues.BlobNames.ShouldBeEmpty();
    }

    [Fact]
    public async Task DeleteShare_OfAnIncompleteShare_Should_AlsoRemoveNotesAndPairs()
    {
        var unfinished = ShareId.New();
        (await _world.Aliases.CreateAsync(new AliasRecord(ShareName.Create("half-made").Value, unfinished, DateTimeOffset.UnixEpoch, "x"), SyncWorld.Ct)).ShouldSucceed();
        (await _world.KeyValues.PutAsync(unfinished, KvEntry.Create(KvKey.Create("A").Value, "1", DateTimeOffset.UnixEpoch, "x").Value, SyncWorld.Ct)).IsSuccess.ShouldBeTrue();

        DeleteShareResponse deleted = (await _world.Machine("admin").DeleteAsync("half-made")).ShouldSucceed();

        deleted.WasIncomplete.ShouldBeTrue();
        deleted.KeysRemoved.ShouldBe(1);
        _world.KeyValues.BlobNames.ShouldBeEmpty();
    }

    [Fact]
    public async Task Info_Should_CountNotesAndKeys()
    {
        Machine machine = await SharedAsync();
        ShareInfoResponse empty = (await machine.InfoAsync()).ShouldSucceed();
        empty.NoteCount.ShouldBe(0);
        empty.NewestNoteUtc.ShouldBeNull();
        empty.KeyCount.ShouldBe(0);

        (await machine.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(null, "one"))).ShouldSucceed();
        _world.Clock.Advance(TimeSpan.FromHours(1));
        AddNoteResponse newest = (await machine.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(null, "two"))).ShouldSucceed();
        (await SetAsync(machine, "A", "1")).ShouldSucceed();

        ShareInfoResponse info = (await machine.InfoAsync()).ShouldSucceed();
        info.NoteCount.ShouldBe(2);
        info.NewestNoteUtc.ShouldBe(newest.Note.CreatedUtc);
        info.KeyCount.ShouldBe(1);
    }
}
