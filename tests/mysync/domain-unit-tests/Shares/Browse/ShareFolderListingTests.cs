using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using MySync.Domain.Shares.Browse;
using Shouldly;
using Xunit;
using static MySync.Domain.UnitTests.TestSupport.Fixtures;

namespace MySync.Domain.UnitTests.Shares.Browse;

public sealed class ShareFolderListingTests
{
    private static readonly DateTimeOffset Early = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Late = new(2026, 11, 2, 0, 0, 0, TimeSpan.Zero);

    private static readonly Dictionary<SharePath, ManifestEntry> Share = new()
        {
            [Path("readme.md")] = FileAt(5, Early),
            [Path("logs/a.log")] = FileAt(2, Early),
            [Path("logs/old/b.log")] = FileAt(3, Late),
            [Path("logs2/c.log")] = FileAt(1, Early),
            [Path("empty")] = DirectoryEntry.Instance,
        };

    private static FileEntry FileAt(long size, DateTimeOffset modified) => Ok(FileEntry.Create(Hash(HashOfTest), size, modified, executable: false));

    [Fact]
    public void TheRoot_Should_ListItsChildren_ByName_WithFoldersRolledUp()
    {
        IReadOnlyList<ShareFolderItem> items = ShareFolderListing.List(Share, null).Value;

        items.Select(item => item.Name).ShouldBe(["empty", "logs", "logs2", "readme.md"]);
        items[0].ShouldBe(new ShareFolderItem("empty", "empty", ShareItemKind.Folder, 0, 0, null));
        items[1].ShouldBe(new ShareFolderItem("logs", "logs", ShareItemKind.Folder, 5, 2, Late));
        items[3].ShouldBe(new ShareFolderItem("readme.md", "readme.md", ShareItemKind.File, 5, 1, Early));
    }

    [Fact]
    public void AFolder_Should_ListOnlyWhatIsUnderIt_NotASiblingSharingItsPrefix()
    {
        IReadOnlyList<ShareFolderItem> items = ShareFolderListing.List(Share, Path("logs")).Value;

        items.Select(item => item.Path).ShouldBe(["logs/a.log", "logs/old"]);
    }

    [Fact]
    public void AnEmptyFolder_Should_ListNothing() =>
        ShareFolderListing.List(Share, Path("empty")).Value.ShouldBeEmpty();

    [Fact]
    public void AFile_OrAPathThatIsntThere_Should_BeRefused()
    {
        ShareFolderListing.List(Share, Path("readme.md")).Error.Code.ShouldBe("Browse.NotAFolder");
        ShareFolderListing.List(Share, Path("log")).Error.Code.ShouldBe("Browse.PathNotFound");
    }

    [Fact]
    public void AnEmptyShare_Should_ListNothing() =>
        ShareFolderListing.List(new Dictionary<SharePath, ManifestEntry>(), null).Value.ShouldBeEmpty();
}
