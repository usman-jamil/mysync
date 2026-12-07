using System.Text;
using MySync.Application.Session.ShareFiles;
using MySync.Application.Shares.Init;
using MySync.Application.Sync.Pull;
using MySync.Application.UnitTests.TestSupport;
using MySync.Domain.Content;
using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using MySync.Domain.Shares;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.Application.UnitTests.Session;

/// <summary>
/// "Get the share's version of a file" (CLAUDE.md §10d): one file of this folder's share, as HEAD
/// has it now, decoded and hash-verified. Open (the web page's download) and save into a folder (the
/// TUI's <c>g</c>, pull's rules). Neither changes anything here, in the state or in storage.
/// </summary>
public class ShareFileTests
{
    private const string Log = "GET / 200\nGET /health 200\nGET / 200\nGET / 200\nGET / 200\nGET / 200\nGET / 200\nGET / 200\nGET / 200\nGET / 200\nGET / 200\nGET / 200\nGET / 200\n";

    /// <summary>A share <c>team</c> made by a laptop and cloned by B, the machine whose session is tested.</summary>
    private static async Task<(SyncWorld World, Machine Laptop, Machine B, ShareId ShareId)> Setup(bool compress = false)
    {
        SyncWorld world = new();
        Machine laptop = world.Machine("usman@DEV-LAPTOP");
        laptop.Folder
            .WriteFile("docs/readme.md", "# readme")
            .WriteFile("logs/app.log", string.Concat(Enumerable.Repeat(Log, 40)))
            .AddDirectory("empty");
        ShareId shareId = (await laptop.CreateAsync(new InitShareCommand(ShareName.Create("team").Value, compress ? CompressionSetting.Gzip : CompressionSetting.None))).ShouldSucceed().ShareId;
        Machine b = world.Machine("ali@SERVER01");
        (await b.CloneAsync("team")).ShouldSucceed();
        return (world, laptop, b, shareId);
    }

    private static async Task<byte[]> ReadAllAsync(ShareFileContent file)
    {
        await using (file)
        {
            using MemoryStream copy = new();
            await file.Content.CopyToAsync(copy, SyncWorld.Ct);
            return copy.ToArray();
        }
    }

    [Fact]
    public async Task AFileInTheShare_Should_BeOpened_AsHeadHasIt_AndNothingWritten()
    {
        (SyncWorld world, _, Machine b, ShareId shareId) = await Setup();
        int saves = b.State.Saves;
        int writes = world.Store.Writes;
        IReadOnlyList<string> before = b.Folder.AllPaths;

        ShareFileContent file = (await b.Session.OpenShareFileAsync("docs/readme.md", SyncWorld.Ct)).ShouldSucceed();

        file.Path.ShouldBe("docs/readme.md");
        file.Name.ShouldBe("readme.md");
        file.Size.ShouldBe(8);
        file.Revision.ShouldBe((await world.HeadAsync(shareId)).Revision);
        Encoding.UTF8.GetString(await ReadAllAsync(file)).ShouldBe("# readme");
        b.State.Saves.ShouldBe(saves);
        world.Store.Writes.ShouldBe(writes);
        b.Folder.AllPaths.ShouldBe(before);
        b.Session.TryReadEvent(out _).ShouldBeFalse(); // not a job
    }

    [Fact]
    public async Task AFileChangedHere_Should_GiveTheSharesVersion_NotTheOneOnDisk()
    {
        (_, _, Machine b, _) = await Setup();
        b.Folder.WriteFile("docs/readme.md", "# edited here");

        ShareFileContent file = (await b.Session.OpenShareFileAsync("docs/readme.md", SyncWorld.Ct)).ShouldSucceed();

        Encoding.UTF8.GetString(await ReadAllAsync(file)).ShouldBe("# readme");
    }

    [Fact]
    public async Task AFileNewInTheShare_Should_BeOpened_BeforeAnySync()
    {
        (_, Machine laptop, Machine b, _) = await Setup();
        laptop.Folder.WriteFile("later.txt", "added on the laptop");
        (await laptop.SyncAsync()).ShouldSucceed();

        ShareFileContent file = (await b.Session.OpenShareFileAsync("later.txt", SyncWorld.Ct)).ShouldSucceed();

        Encoding.UTF8.GetString(await ReadAllAsync(file)).ShouldBe("added on the laptop");
        b.Folder.Exists("later.txt").ShouldBeFalse();
    }

    [Theory]
    [InlineData("missing.txt")]
    [InlineData("docs/readme.md/inside")]
    public async Task APathTheShareDoesntHave_Should_BeNotInShare(string path)
    {
        (_, _, Machine b, _) = await Setup();

        (await b.Session.OpenShareFileAsync(path, SyncWorld.Ct)).ShouldFail().Code.ShouldBe("Session.NotInShare");
    }

    [Theory]
    [InlineData("docs")]
    [InlineData("docs/")]
    [InlineData("empty")]
    public async Task AFolder_Should_BeRefused_WithAHintToPull(string path)
    {
        (_, _, Machine b, _) = await Setup();

        SharedKernel.Error error = (await b.Session.OpenShareFileAsync(path, SyncWorld.Ct)).ShouldFail();
        error.Code.ShouldBe("Session.FolderInShare");
        error.Description.ShouldContain("mysync pull");
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("/etc/passwd")]
    public async Task APathOutsideTheShare_Should_BeRefused(string path)
    {
        (_, _, Machine b, _) = await Setup();

        (await b.Session.OpenShareFileAsync(path, SyncWorld.Ct)).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public async Task ACompressedObject_Should_BeDecoded()
    {
        (SyncWorld world, _, Machine b, ShareId shareId) = await Setup(compress: true);
        Manifest head = await world.HeadAsync(shareId);
        ContentHash hash = ((FileEntry)head.Entries[SharePath.Create("logs/app.log").Value]).Sha256;
        world.Store.ContentEncodingOf(shareId, hash).ShouldBe("gzip");

        ShareFileContent file = (await b.Session.OpenShareFileAsync("logs/app.log", SyncWorld.Ct)).ShouldSucceed();

        file.Size.ShouldBe(Log.Length * 40);
        Encoding.UTF8.GetString(await ReadAllAsync(file)).ShouldBe(string.Concat(Enumerable.Repeat(Log, 40)));
    }

    [Fact]
    public async Task AnObjectThatDoesntMatchItsHash_Should_FailAtTheEnd_NeverEndNormally()
    {
        (SyncWorld world, _, Machine b, ShareId shareId) = await Setup();
        Manifest head = await world.HeadAsync(shareId);
        ContentHash hash = ((FileEntry)head.Entries[SharePath.Create("docs/readme.md").Value]).Sha256;
        world.Store.PutObjectAsStored(shareId, hash, Encoding.UTF8.GetBytes("# readmX"), contentEncoding: null);

        ShareFileContent file = (await b.Session.OpenShareFileAsync("docs/readme.md", SyncWorld.Ct)).ShouldSucceed();

        IOException failed = await Should.ThrowAsync<IOException>(() => ReadAllAsync(file));
        failed.Message.ShouldContain("damaged");
    }

    [Fact]
    public async Task ATruncatedObject_Should_FailAtTheEnd()
    {
        (SyncWorld world, _, Machine b, ShareId shareId) = await Setup();
        Manifest head = await world.HeadAsync(shareId);
        ContentHash hash = ((FileEntry)head.Entries[SharePath.Create("docs/readme.md").Value]).Sha256;
        world.Store.PutObjectAsStored(shareId, hash, Encoding.UTF8.GetBytes("# read"), contentEncoding: null);

        ShareFileContent file = (await b.Session.OpenShareFileAsync("docs/readme.md", SyncWorld.Ct)).ShouldSucceed();

        await Should.ThrowAsync<IOException>(() => ReadAllAsync(file));
    }

    [Fact]
    public async Task ADeletedShare_Should_BeRefused()
    {
        (_, Machine laptop, Machine b, _) = await Setup();
        (await laptop.DeleteAsync()).ShouldSucceed();

        (await b.Session.OpenShareFileAsync("docs/readme.md", SyncWorld.Ct)).ShouldFail().Code.ShouldBe("Shares.Deleted");
    }

    [Fact]
    public async Task Saving_Should_WriteTheSharesVersion_IntoAnOrdinaryFolder_AsPullDoes()
    {
        (SyncWorld world, _, Machine b, _) = await Setup();
        b.Folder.WriteFile("docs/readme.md", "# edited here");
        int saves = b.State.Saves;
        int writes = world.Store.Writes;
        RecordingSyncProgressReporter progress = new();

        PullReport report = (await b.Session.SaveShareFileAsync("docs/readme.md", "/home/ali/Downloads", progress, SyncWorld.Ct)).ShouldSucceed();

        report.Destination.ShouldBe("/home/ali/Downloads");
        report.Downloaded.Files.ShouldBe(1);
        b.Destinations.Folder("/home/ali/Downloads").ReadText("readme.md").ShouldBe("# readme");
        b.Destinations.Folder("/home/ali/Downloads").AllPaths.ShouldBe(["readme.md"]);
        progress.Lines.ShouldContain(line => line.Contains("readme.md", StringComparison.Ordinal));
        b.Folder.ReadText("docs/readme.md").ShouldBe("# edited here");
        b.State.Saves.ShouldBe(saves);
        world.Store.Writes.ShouldBe(writes);
    }

    [Fact]
    public async Task Saving_Should_NeverReplaceADifferentFile()
    {
        (_, _, Machine b, _) = await Setup();
        b.Destinations.Folder("/home/ali/Downloads").WriteFile("readme.md", "mine");

        (await b.Session.SaveShareFileAsync("docs/readme.md", "/home/ali/Downloads", null, SyncWorld.Ct)).ShouldFail().Code.ShouldBe("Pull.DestinationOccupied");
        b.Destinations.Folder("/home/ali/Downloads").ReadText("readme.md").ShouldBe("mine");
    }

    [Fact]
    public async Task Saving_Should_LeaveTheSameFileAlone()
    {
        (_, _, Machine b, _) = await Setup();
        b.Destinations.Folder("/home/ali/Downloads").WriteFile("readme.md", "# readme");

        PullReport report = (await b.Session.SaveShareFileAsync("docs/readme.md", "/home/ali/Downloads", null, SyncWorld.Ct)).ShouldSucceed();

        report.AlreadyThere.Files.ShouldBe(1);
    }

    [Fact]
    public async Task Saving_IntoThisSharesFolder_Should_BeRefused()
    {
        (_, _, Machine b, ShareId shareId) = await Setup();
        b.Sources.SyncedWith("/home/ali/team", shareId);

        (await b.Session.SaveShareFileAsync("docs/readme.md", "/home/ali/team/docs", null, SyncWorld.Ct)).ShouldFail().Code.ShouldBe("Pull.DestinationIsTheShare");
        b.Destinations.Folder("/home/ali/team/docs").AllPaths.ShouldBeEmpty();
    }

    [Fact]
    public async Task Saving_AFolder_Should_BeRefused()
    {
        (_, _, Machine b, _) = await Setup();

        (await b.Session.SaveShareFileAsync("docs", "/home/ali/Downloads", null, SyncWorld.Ct)).ShouldFail().Code.ShouldBe("Session.FolderInShare");
        b.Destinations.Folder("/home/ali/Downloads").AllPaths.ShouldBeEmpty();
    }
}
