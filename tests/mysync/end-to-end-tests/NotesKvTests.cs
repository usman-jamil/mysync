using MySync.Application.Abstractions.Storage;
using MySync.Application.KeyValues.Delete;
using MySync.Application.KeyValues.Export;
using MySync.Application.KeyValues.List;
using MySync.Application.KeyValues.Set;
using MySync.Application.Notes.Add;
using MySync.Application.Notes.List;
using MySync.Application.Publishing.Publish;
using MySync.Application.Shares.Delete;
using MySync.Application.Shares.GetInfo;
using MySync.Application.Sync.Plan;
using MySync.Application.Sync.Run;
using MySync.Domain.KeyValues;
using MySync.Domain.Manifests;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using SharedKernel;
using Shouldly;
using Xunit;
using static MySync.EndToEndTests.Machine;

namespace MySync.EndToEndTests;

/// <summary>Notes and key/value pairs on real Azure storage.</summary>
public sealed class AzureNotesKvTests(StorageFixture storage) : NotesKvTests(storage.Azure, storage.Azure);

/// <summary>Notes and key/value pairs on a real S3 bucket.</summary>
public sealed class S3NotesKvTests(StorageFixture storage) : NotesKvTests(storage.S3, storage.S3);

/// <summary>
/// Notes and pairs beside a share's files (CLAUDE.md §10e, §10f), on real storage: no revision, nothing
/// a sync, <c>status</c> or clone sees, nothing in a publication, and <c>delete</c> leaving both prefixes
/// empty. Where the text comes from (pipes, files, arguments) is the CLI's, tested as a process in
/// <c>Cli/NotesKvFlowCliTests</c>. Written once, run once per provider.
/// </summary>
public abstract class NotesKvTests : IDisposable
{
    private const string Secret = "n0t-in-any-f1le-or-page";

    private readonly Backend _backend;
    private readonly Backend _publishing;
    private readonly string _place;
    private readonly Machine _a;
    private readonly Machine _b;
    private readonly Machine _c;

    protected NotesKvTests(Backend backend, Backend publishing)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _publishing = publishing;
        _place = backend.NewPlace();
        _a = new Machine(backend, _place);
        _b = new Machine(backend, _place);
        _c = new Machine(backend, _place);
    }

    [Fact]
    public async Task NotesAndPairs_Should_CreateNoRevision_AndChangeNothingASyncStatusOrCloneSees()
    {
        _a.Folder.WriteFile("docs/readme.md", "# readme\n").WriteFile("app.yml", "port: 80\n");
        ShareId shareId = await _a.CreateAsync();
        Ok(await _b.CloneAsync(shareId));
        ManifestSnapshot before = await HeadSnapshotAsync(shareId);

        Ok(await _a.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(null, "Deployed to staging")));
        Ok(await _b.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(null, "Seen, thanks")));
        Ok(await _a.SendAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(null, "API_KEY", Secret)));
        Ok(await _b.SendAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(null, "API_KEY", Secret + "-2"))); // a replacement: last writer wins
        Ok(await _a.SendAsync<DeleteKvCommand, DeleteKvResponse>(new DeleteKvCommand(null, "API_KEY")));
        Ok(await _a.SendAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(null, "REGION", "eu-west-1")));

        // HEAD is exactly as it was: same revision, same ETag (its bytes never changed).
        ManifestSnapshot after = await HeadSnapshotAsync(shareId);
        after.Manifest.Revision.ShouldBe(before.Manifest.Revision);
        after.ETag.ShouldBe(before.ETag);

        // status plans nothing, a sync commits and transfers nothing, a fresh clone holds exactly the files.
        SyncReport status = Ok(await _b.AskAsync<GetSyncPlanQuery, SyncReport>(new GetSyncPlanQuery()));
        status.Plan.ChangesLocal.ShouldBeFalse();
        status.Plan.ChangesRemote.ShouldBeFalse();
        SyncReport synced = Ok(await _a.SyncAsync());
        synced.Committed.ShouldBeFalse();
        synced.Downloaded.Files.ShouldBe(0);
        synced.Uploaded.Files.ShouldBe(0);
        Ok(await _c.CloneAsync(shareId));
        _c.Folder.Files().ShouldBe(_a.Folder.Files());
        _c.Folder.Files().Keys.ShouldBe(["app.yml", "docs/readme.md"]);

        // info counts them from the listings alone.
        ShareInfoResponse info = Ok(await _c.AskAsync<GetShareInfoQuery, ShareInfoResponse>(new GetShareInfoQuery()));
        info.NoteCount.ShouldBe(2);
        info.KeyCount.ShouldBe(1);
    }

    [Fact]
    public async Task APublication_Should_HoldNeitherNotesNorPairs()
    {
        _ = _publishing.PublishBaseUrl; // skips (or fails in CI) without a publishing side
        _a.Publishing = _publishing;
        _a.Folder.WriteFile("docs/readme.md", "# readme\n");
        ShareId shareId = await _a.CreateAsync();
        const string noteText = "only-for-the-team-not-the-page";
        Ok(await _a.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(null, noteText)));
        Ok(await _a.SendAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(null, "API_KEY", Secret)));

        PublishReport published = Ok(await _a.PublishAsync());

        string folder = $"p/{published.PublishId.Value}/";
        List<string> names = await _publishing.ListPublishedAsync(folder);
        names.Where(name => name.StartsWith(folder + "files/", StringComparison.Ordinal)).ShouldBe([folder + "files/docs/readme.md"]);
        names.ShouldAllBe(name => !name.Contains("/notes/", StringComparison.Ordinal) && !name.Contains("/kv/", StringComparison.Ordinal));

        using HttpClient http = new();
        string siteData = await http.GetStringAsync(new Uri(published.FolderUrl, "site-data.js"), TestContext.Current.CancellationToken);
        siteData.ShouldContain("readme.md");
        siteData.ShouldNotContain(noteText);
        siteData.ShouldNotContain(Secret);
        siteData.ShouldNotContain("API_KEY");

        Ok(await _a.DeleteAsync(shareId.ToString()));
    }

    [Fact]
    public async Task Delete_Should_RemoveEveryNoteAndPair_LeavingBothPrefixesEmpty()
    {
        _a.Folder.WriteFile("a.txt", "a\n");
        ShareId shareId = await _a.CreateAsync();
        Ok(await _b.CloneAsync(shareId));
        var layout = ShareLayout.For(shareId);
        Ok(await _a.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(null, "one")));
        Ok(await _b.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(null, "two")));
        Ok(await _a.SendAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(null, "A", "1")));
        Ok(await _a.SendAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(null, "B", Secret)));
        (await _backend.ListAsync(_place, layout.NotesPrefix)).Count.ShouldBe(2);
        (await _backend.ListAsync(_place, layout.KvPrefix)).Count.ShouldBe(2);

        DeleteShareResponse deleted = Ok(await _a.DeleteAsync());

        deleted.NotesRemoved.ShouldBe(2);
        deleted.KeysRemoved.ShouldBe(2);
        (await _backend.ListAsync(_place, layout.NotesPrefix)).ShouldBeEmpty();
        (await _backend.ListAsync(_place, layout.KvPrefix)).ShouldBeEmpty();

        // Neither can be reached through the deleted share any more.
        Result<NoteListResponse> notes = await _b.AskAsync<ListNotesQuery, NoteListResponse>(new ListNotesQuery());
        notes.IsFailure.ShouldBeTrue();
        notes.Error.Code.ShouldBe("Shares.Deleted");
    }

    [Fact]
    public async Task AServerWithoutAClone_Should_ReachNotesAndPairs_ByShareName()
    {
        string name = "nkv-" + Guid.NewGuid().ToString("N")[..12];
        _a.Folder.WriteFile("a.txt", "a\n");
        Ok(await _a.CreateNamedAsync(name));
        Ok(await _a.SendAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(null, "DB_HOST", "db.internal")));
        ShareReference share = ShareReference.Parse(name).Value;

        Ok(await _c.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(share, "web01 rebooted"))).ShareName!.Value.ShouldBe(name);
        Ok(await _c.AskAsync<MySync.Application.KeyValues.Get.GetKvQuery, KvEntry>(new(share, "DB_HOST"))).Value.ShouldBe("db.internal");

        Ok(await _a.AskAsync<ListNotesQuery, NoteListResponse>(new ListNotesQuery())).Notes.ShouldHaveSingleItem().Text.ShouldBe("web01 rebooted");
        _c.Folder.Files().ShouldBeEmpty(); // nothing was written into the server's folder
        Ok(await _a.AskAsync<ListKvQuery, KvListResponse>(new ListKvQuery())).Keys.Select(key => key.Key.Value).ShouldBe(["DB_HOST"]);
        Ok(await _a.AskAsync<ExportKvQuery, KvExportResponse>(new ExportKvQuery(null, KvExportFormat.Dotenv))).Text.ShouldBe("DB_HOST=\"db.internal\"\n");
    }

    private Task<ManifestSnapshot> HeadSnapshotAsync(ShareId shareId) =>
        _a.WithStoreAsync(async store => (await store.GetManifestAsync(shareId, TestContext.Current.CancellationToken)).Value!);

    public void Dispose()
    {
        _a.Dispose();
        _b.Dispose();
        _c.Dispose();
        GC.SuppressFinalize(this);
    }
}
