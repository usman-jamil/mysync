using MySync.Application.Session;
using MySync.Application.Shares.Init;
using MySync.Application.Shares.Preview;
using MySync.Application.Sync.Run;
using MySync.Application.UnitTests.TestSupport;
using MySync.Domain.Manifests;
using MySync.Domain.Shares;
using MySync.Domain.State;
using MySync.Domain.Storage;
using MySync.Testing;
using SharedKernel;
using Shouldly;
using Xunit;

namespace MySync.Application.UnitTests.Shares;

/// <summary>
/// <c>mysync init</c>: a new, empty share for this folder (revision 1, empty base, nothing
/// uploaded); the first <c>mysync sync</c> uploads the folder (CLAUDE.md §9). And the folder
/// preview <c>init</c> reports and <c>sync</c> confirms the first upload with.
/// </summary>
public class InitShareTests
{
    [Fact]
    public async Task Init_Should_CommitAnEmptyRevisionOne_AndAnEmptyBase_UploadingNothing()
    {
        SyncWorld world = new();
        Machine laptop = world.Machine("usman@DEV-LAPTOP");
        laptop.Folder.WriteFile("a.txt", "a").WriteFile("docs/b.md", "b");

        InitShareResponse created = (await laptop.InitializeAsync("app-config")).ShouldSucceed();

        created.Revision.ShouldBe(1);
        created.Name.Value.ShouldBe("app-config");
        Manifest head = await world.HeadAsync(created.ShareId);
        head.Revision.ShouldBe(Revision.Initial);
        head.Entries.ShouldBeEmpty();
        head.UpdatedBy.ShouldBe("usman@DEV-LAPTOP");
        head.FormatVersion.ShouldBe(Manifest.CompressionFormatVersion); // compression is on for new shares by default
        head.Compression.ShouldBe(CompressionSettings.DefaultForNewShares);
        created.Compression.ShouldBe(CompressionSetting.Gzip);
        world.Store.ObjectUploads.ShouldBe(0);
        world.Store.IsReady.ShouldBeTrue();

        ShareState state = laptop.State.State!;
        state.ShareId.ShouldBe(created.ShareId);
        state.BaseRevision.ShouldBe(Revision.Initial);
        state.Base.ShouldBeEmpty();
        state.Location.ShouldBe(InMemoryShareStore.DefaultLocation);
        laptop.Lock.IsHeld.ShouldBeFalse();
        (await world.Aliases.GetAsync(ShareName.Create("app-config").Value, SyncWorld.Ct)).Value!.Alias.ShareId.ShouldBe(created.ShareId);
    }

    [Fact]
    public async Task WithoutAName_Init_Should_NameTheShareAfterTheFolder()
    {
        SyncWorld world = new();
        Machine laptop = world.Machine("a", new InMemoryLocalFolder(world.Clock) { RootPath = "/home/usman/Next Wave Café" });

        InitShareResponse created = (await laptop.InitAsync()).ShouldSucceed();

        created.Name.Value.ShouldBe("next-wave-cafe");
        (await world.Aliases.GetAsync(created.Name, SyncWorld.Ct)).Value!.Alias.ShareId.ShouldBe(created.ShareId);
    }

    [Fact]
    public async Task AFolderNameThatMakesNoShareName_Should_AskForOne_AndClaimNothing()
    {
        SyncWorld world = new();
        Machine laptop = world.Machine("a", new InMemoryLocalFolder(world.Clock) { RootPath = "/home/usman/x" });

        Error error = (await laptop.InitAsync()).ShouldFail();

        error.Code.ShouldBe("Shares.NameRequired");
        error.Description.ShouldContain("mysync init --name <name>");
        world.Store.IsReady.ShouldBeFalse();
        laptop.State.State.ShouldBeNull();
    }

    [Fact]
    public async Task TheFirstSync_Should_UploadEveryFile_AsRevisionTwo()
    {
        SyncWorld world = new();
        Machine a = world.Machine("usman@DEV-LAPTOP");
        a.Folder.WriteFile("docs/readme.md", "# hi").WriteFile("run.sh", "#!/bin/sh", executable: true).AddDirectory("logs");
        InitShareResponse created = (await a.InitializeAsync("team")).ShouldSucceed();

        SyncReport first = (await a.SyncAsync()).ShouldSucceed();

        first.Committed.ShouldBeTrue();
        first.Uploaded.ShouldBe(new TransferTotals(2, 13));
        Manifest head = await world.HeadAsync(created.ShareId);
        head.Revision.Value.ShouldBe(2);
        head.Entries.Keys.Select(path => path.Value).ShouldBe(["docs/readme.md", "logs", "run.sh"]);
        head.Entries[ManifestBuilder.PathOf("run.sh")].ShouldBeOfType<FileEntry>().Executable.ShouldBeTrue();
        a.State.State!.Base.ShouldBe(head.Entries);

        var layout = ShareLayout.For(created.ShareId);
        world.Store.BlobNames.ShouldContain(layout.ObjectBlob(ManifestBuilder.HashOf("# hi")));
        world.Store.BlobNames.ShouldContain(layout.ObjectBlob(ManifestBuilder.HashOf("#!/bin/sh")));
    }

    [Fact]
    public async Task AnEmptyFolder_Should_GetAnEmptyShare_ThatAFirstSyncLeavesAtRevisionOne()
    {
        SyncWorld world = new();
        Machine a = world.Machine("a");
        InitShareResponse created = (await a.InitializeAsync("team")).ShouldSucceed();

        SyncReport first = (await a.SyncAsync()).ShouldSucceed();

        first.Committed.ShouldBeFalse();
        (await world.HeadAsync(created.ShareId)).Revision.ShouldBe(Revision.Initial);
    }

    [Fact]
    public async Task AfterInit_EveryFile_Should_ShowAsNewHere()
    {
        SyncWorld world = new();
        Machine laptop = world.Machine("usman@DEV-LAPTOP");
        laptop.Folder.WriteFile("a.txt", "a").WriteFile("docs/b.md", "b");

        (await laptop.InitializeAsync("app-config")).ShouldSucceed();
        FolderStatus status = (await laptop.FolderStatusAsync()).ShouldSucceed();

        status.IsShareEmpty.ShouldBeTrue();
        status.Entries.Select(entry => (entry.Path, entry.Status)).ShouldBe([("a.txt", FileStatus.NewHere), ("docs/b.md", FileStatus.NewHere)]);
    }

    [Fact]
    public async Task NoCompress_Should_StartTheShareUncompressed_InFormatOne()
    {
        SyncWorld world = new();
        Machine laptop = world.Machine("usman@DEV-LAPTOP");
        laptop.Folder.WriteFile("notes.log", string.Concat(Enumerable.Repeat("compressible line\n", 200)));

        InitShareResponse created = (await laptop.InitializeAsync("app-config", CompressionSetting.None)).ShouldSucceed();
        (await laptop.SyncAsync()).ShouldSucceed();

        created.Compression.ShouldBe(CompressionSetting.None);
        Manifest head = await world.HeadAsync(created.ShareId);
        head.FormatVersion.ShouldBe(Manifest.CurrentFormatVersion);
        head.Compression.ShouldBe(CompressionSetting.None);
        world.Store.ContentEncodingOf(created.ShareId, ManifestBuilder.HashOf(laptop.Folder.ReadText("notes.log"))).ShouldBeNull();
    }

    [Fact]
    public async Task LosingTheRaceForTheName_Should_BeRefused()
    {
        SyncWorld world = new();
        Machine winner = world.Machine("usman@DEV-LAPTOP");
        Machine loser = world.Machine("ali@SERVER01");
        world.Aliases.BeforeCreate = async _ =>
        {
            world.Aliases.BeforeCreate = null;
            (await winner.InitializeAsync("app-config")).ShouldSucceed();
        };

        (await loser.InitializeAsync("app-config")).ShouldFail().Code.ShouldBe("Shares.NameTaken");
        loser.State.State.ShouldBeNull();
        world.Store.BlobNames.Count(name => name.EndsWith("/manifest.json", StringComparison.Ordinal)).ShouldBe(1); // one share, the winner's
    }

    [Fact]
    public async Task AFolderThatIsAShare_Should_BeRefused()
    {
        SyncWorld world = new();
        Machine laptop = world.Machine("usman@DEV-LAPTOP");
        InitShareResponse first = (await laptop.InitializeAsync("app-config")).ShouldSucceed();

        (await laptop.InitializeAsync("other")).ShouldFail().ShouldBe(ShareErrors.AlreadyAShare(first.ShareId));
    }

    [Fact]
    public async Task AnUnsafeRoot_Should_BeRefused_UnlessForced()
    {
        SyncWorld world = new();
        Machine home = world.Machine("root@HOME");
        home.Folder.IsUnsafeRoot = true;

        (await home.InitializeAsync("other")).ShouldFail().Code.ShouldBe("Shares.UnsafeRoot");
        world.Store.IsReady.ShouldBeFalse();
        home.State.State.ShouldBeNull();

        (await home.InitAsync(new InitShareCommand(ShareName.Create("other").Value, Force: true))).ShouldSucceed();
    }

    [Fact]
    public async Task Init_Should_FailWithFolderLocked_WhenAnotherProcessHoldsTheLock()
    {
        SyncWorld world = new();
        Machine a = world.Machine("a");
        await using IAsyncDisposable other = a.Lock.HoldElsewhere();

        (await a.InitializeAsync("team")).ShouldFail().ShouldBe(StateErrors.FolderLocked);
    }

    [Fact]
    public async Task Preview_Should_CountFilesAndBytes_WithoutHashing_AndSkipIgnoredFiles()
    {
        SyncWorld world = new();
        Machine a = world.Machine("a");
        a.Folder.WriteFile("a.txt", "12345").WriteFile("docs/b.md", "123").WriteFile("secret.txt", "xxxxxxxxxx");
        a.IgnoreRules.Matcher = new PathListIgnoreMatcher("secret.txt");

        FolderPreview preview = (await a.PreviewAsync()).ShouldSucceed();

        preview.ShareId.ShouldBeNull();
        preview.FirstUpload.ShouldBeTrue();
        preview.FileCount.ShouldBe(2);
        preview.TotalBytes.ShouldBe(8);
        preview.IsUnsafeRoot.ShouldBeFalse();
    }

    [Fact]
    public async Task Preview_Should_CountAfterInit_ButNotOnceTheFolderHasSynced()
    {
        SyncWorld world = new();
        Machine a = world.Machine("a");
        a.Folder.WriteFile("a.txt", "12345");
        InitShareResponse created = (await a.InitializeAsync("team")).ShouldSucceed();

        FolderPreview afterInit = (await a.PreviewAsync()).ShouldSucceed();
        afterInit.ShareId.ShouldBe(created.ShareId);
        afterInit.FirstUpload.ShouldBeTrue();
        afterInit.FileCount.ShouldBe(1);

        (await a.SyncAsync()).ShouldSucceed();
        FolderPreview afterSync = (await a.PreviewAsync()).ShouldSucceed();
        afterSync.ShareId.ShouldBe(created.ShareId);
        afterSync.FirstUpload.ShouldBeFalse();
        afterSync.FileCount.ShouldBe(0);
    }

    [Fact]
    public async Task Preview_Should_FailOnADamagedStateFile_NeverReportANewShare()
    {
        SyncWorld world = new();
        Machine a = world.Machine("a");
        a.State.LoadError = StateErrors.Corrupt("not JSON");

        (await a.PreviewAsync()).ShouldFail().Code.ShouldBe("State.Corrupt");
    }
}
