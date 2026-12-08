using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using MySync.Domain.Sync.Push;
using Shouldly;
using Xunit;
using static MySync.Domain.UnitTests.TestSupport.Fixtures;

namespace MySync.Domain.UnitTests.Sync.Push;

public sealed class PushFoldersTests
{
    [Fact]
    public void PushFolders_Should_BeFound_NewestFirst_WithTheirTotals()
    {
        Dictionary<SharePath, ManifestEntry> share = new()
        {
            [Path("web01/20261121-051207Z/a.log")] = File(size: 3),
            [Path("web01/20261121-051207Z/sub/b.log")] = File(size: 1),
            [Path("web01/20261121-051207Z-2/a.log")] = File(size: 1),
            [Path("db01/20261122-000000Z")] = DirectoryEntry.Instance,
            [Path("docs/readme.md")] = File(),
            [Path("web01/notes.txt")] = File(),
            [Path("20261121-051207Z")] = File(),
        };

        IReadOnlyList<PushFolder> pushes = PushFolders.Find(share);

        pushes.Select(push => push.Path).ShouldBe(["db01/20261122-000000Z", "web01/20261121-051207Z-2", "web01/20261121-051207Z"]);
        pushes[0].ShouldBe(new PushFolder("db01", "20261122-000000Z", new DateTimeOffset(2026, 11, 22, 0, 0, 0, TimeSpan.Zero), 1, 0, 0));
        pushes[2].Files.ShouldBe(2);
        pushes[2].Bytes.ShouldBe(4);
        pushes[1].Number.ShouldBe(2);
    }

    [Fact]
    public void AShareWithoutPushes_Should_HaveNone() =>
        PushFolders.Find(new Dictionary<SharePath, ManifestEntry> { [Path("a/b/c.txt")] = File() }).ShouldBeEmpty();
}
