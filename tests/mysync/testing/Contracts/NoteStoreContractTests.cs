using System.Text;
using MySync.Application.Abstractions.Storage;
using MySync.Domain.Manifests;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using SharedKernel;
using Shouldly;
using Xunit;

namespace MySync.Testing.Contracts;

/// <summary>
/// The behaviour every <see cref="INoteStore"/> must have. Derive once per implementation:
/// <see cref="InMemoryNoteStore"/> in the application unit tests, Azure and S3 against real test
/// storage in their integration tests. If the fake and a real provider disagree, the fake is wrong.
/// </summary>
public abstract class NoteStoreContractTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 6, 12, 0, 0, 123, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A fresh, isolated, empty store whose container exists.</summary>
    protected abstract Task<INoteStore> CreateStoreAsync();

    /// <summary>Writes these bytes at this blob name (a layout name) next to the store's notes, as another tool could.</summary>
    protected abstract Task PlantAsync(INoteStore store, string blobName, byte[] bytes);

    protected static Note MakeNote(DateTimeOffset time, byte random, string text = "Deployed build 412.\nConfig is in deploy/app.yml.")
    {
        var id = NoteId.Create(time, [random, 0xb2, 0xc3, 0xd4]);
        Revision.TryCreate(42, out Revision? revision).ShouldBeTrue();
        return Note.Create(id, id.CreatedUtc, "usman@LAPTOP7", revision, text).Value;
    }

    [Fact]
    public async Task Create_Should_StoreTheNote_AndGetShouldReadItBack()
    {
        INoteStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        Note note = MakeNote(Noon, 0xa1, "Héllo — ünïcode, \"quotes\" and <tags>\n\ttabbed line");

        Unwrap(await store.CreateAsync(shareId, note, Ct));

        Note read = Unwrap(await store.GetAsync(shareId, note.Id, Ct))!;
        read.ShouldBe(note);
        read.CreatedUtc.ShouldBe(Noon);
    }

    [Fact]
    public async Task CreatesRacingForOneId_Should_LetExactlyOneWin()
    {
        INoteStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        Note[] contenders = [.. Enumerable.Range(0, 6).Select(i => MakeNote(Noon, 0x11, $"contender {i}"))];

        Result[] results = await Task.WhenAll(contenders.Select(note => store.CreateAsync(shareId, note, Ct)));

        results.Count(result => result.IsSuccess).ShouldBe(1);
        results.Where(result => result.IsFailure).ShouldAllBe(result => result.Error.Code == "Storage.AlreadyExists");
        Note winner = contenders[Array.FindIndex(results, result => result.IsSuccess)];
        Unwrap(await store.GetAsync(shareId, winner.Id, Ct))!.Text.ShouldBe(winner.Text);
    }

    [Fact]
    public async Task ListIds_Should_ReturnEveryNote_OldestFirst()
    {
        INoteStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        Note[] notes = [MakeNote(Noon.AddMinutes(2), 1), MakeNote(Noon, 2), MakeNote(Noon.AddDays(1), 3), MakeNote(Noon, 1)];
        foreach (Note note in notes)
        {
            Unwrap(await store.CreateAsync(shareId, note, Ct));
        }

        List<Result<NoteId>> listed = await ListAsync(store, shareId);

        listed.ShouldAllBe(item => item.IsSuccess);
        listed.Select(item => item.Value.Value).ShouldBe(NoteId.Order(notes.Select(note => note.Id)).Select(id => id.Value));
    }

    [Fact]
    public async Task Delete_Should_RemoveTheNote_AndDeletingAgain_Should_Succeed()
    {
        INoteStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        Note kept = MakeNote(Noon, 1);
        Note deleted = MakeNote(Noon.AddSeconds(1), 2);
        Unwrap(await store.CreateAsync(shareId, kept, Ct));
        Unwrap(await store.CreateAsync(shareId, deleted, Ct));

        Unwrap(await store.DeleteAsync(shareId, deleted.Id, Ct));
        Unwrap(await store.DeleteAsync(shareId, deleted.Id, Ct));

        Unwrap(await store.GetAsync(shareId, deleted.Id, Ct)).ShouldBeNull();
        (await ListAsync(store, shareId)).Select(item => item.Value).ShouldBe([kept.Id]);
    }

    [Fact]
    public async Task GetAndList_Should_FindNothing_InAShareWithoutNotes()
    {
        INoteStore store = await CreateStoreAsync();

        Unwrap(await store.GetAsync(ShareId.New(), MakeNote(Noon, 1).Id, Ct)).ShouldBeNull();
        (await ListAsync(store, ShareId.New())).ShouldBeEmpty();
    }

    [Fact]
    public async Task AMalformedOrStrayBlob_Should_BeReported_WithoutStoppingTheListing()
    {
        INoteStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        var layout = ShareLayout.For(shareId);
        Note good = MakeNote(Noon, 1);
        Unwrap(await store.CreateAsync(shareId, good, Ct));
        NoteId garbage = MakeNote(Noon.AddSeconds(1), 2).Id;
        NoteId mismatched = MakeNote(Noon.AddSeconds(2), 3).Id;
        await PlantAsync(store, layout.Note(garbage), Encoding.UTF8.GetBytes("{ not json"));
        await PlantAsync(store, layout.Note(mismatched), Encoding.UTF8.GetBytes(
            $$"""{"format":1,"id":"{{good.Id}}","createdUtc":"2026-12-06T12:00:00.123Z","author":"x","revision":1,"text":"hi"}"""));
        await PlantAsync(store, layout.NotesPrefix + "readme.txt", Encoding.UTF8.GetBytes("stray"));

        List<Result<NoteId>> listed = await ListAsync(store, shareId);

        listed.Where(item => item.IsSuccess).Select(item => item.Value).ShouldBe([good.Id, garbage, mismatched]);
        Error stray = listed.Single(item => item.IsFailure).Error;
        stray.Code.ShouldBe("Notes.Malformed");
        stray.Description.ShouldContain("readme.txt");
        (await store.GetAsync(shareId, garbage, Ct)).Error.Code.ShouldBe("Notes.Malformed");
        Error wrongId = (await store.GetAsync(shareId, mismatched, Ct)).Error;
        wrongId.Code.ShouldBe("Notes.Malformed");
        wrongId.Description.ShouldNotContain("hi\"");
    }

    [Fact]
    public async Task TheNotesPrefix_Should_SeeNeither_OtherPrefixes_NorOtherShares()
    {
        INoteStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        var other = ShareId.New();
        Note mine = MakeNote(Noon, 1);
        Note theirs = MakeNote(Noon, 2);
        Unwrap(await store.CreateAsync(shareId, mine, Ct));
        Unwrap(await store.CreateAsync(other, theirs, Ct));
        var layout = ShareLayout.For(shareId);
        await PlantAsync(store, layout.KvPrefix + "API_URL.json", Encoding.UTF8.GetBytes("{}"));
        await PlantAsync(store, layout.ObjectsPrefix + "ab/" + new string('a', 64), Encoding.UTF8.GetBytes("object"));
        await PlantAsync(store, layout.Manifest, Encoding.UTF8.GetBytes("{}"));

        (await ListAsync(store, shareId)).Select(item => item.Value).ShouldBe([mine.Id]);
        (await ListAsync(store, other)).Select(item => item.Value).ShouldBe([theirs.Id]);
        Unwrap(await store.GetAsync(shareId, theirs.Id, Ct)).ShouldBeNull();
    }

    protected static async Task<List<Result<NoteId>>> ListAsync(INoteStore store, ShareId shareId)
    {
        ArgumentNullException.ThrowIfNull(store);
        List<Result<NoteId>> listed = [];
        await foreach (Result<NoteId> item in store.ListIdsAsync(shareId, Ct))
        {
            listed.Add(item);
        }

        return listed;
    }

    protected static T Unwrap<T>(Result<T> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? $"{result.Error.Code}: {result.Error.Description}" : null);
        return result.Value;
    }

    protected static void Unwrap(Result result)
    {
        ArgumentNullException.ThrowIfNull(result);
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? $"{result.Error.Code}: {result.Error.Description}" : null);
    }
}
