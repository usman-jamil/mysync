using MySync.Application.Shares.Init;
using MySync.Application.Sync.Push;
using MySync.Application.UnitTests.TestSupport;
using MySync.Domain.Shares;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.Application.UnitTests.Sync;

/// <summary>
/// <see cref="PushCommand.MustCreate"/> (CLAUDE.md §10h, <c>mysync mcp</c>'s <c>push</c> with <c>new_share</c>):
/// a new share, or <c>Shares.NameTaken</c> with nothing uploaded; never someone else's share.
/// </summary>
public class PushMustCreateTests
{
    private static Machine Server(SyncWorld world, string name)
    {
        Machine server = world.Machine(name);
        server.Sources.WriteFile("/srv/app/a.log", "a1\n").WriteFile("/srv/app/sub/b.log", "b1\n");
        return server;
    }

    private static PushCommand MustCreate(string name, bool dryRun = false) =>
        new(ShareReference.Parse(name).Value, [], DryRun: dryRun) { MustCreate = true };

    [Fact]
    public async Task AFreeName_Should_BeCreated_AndPushedInto()
    {
        SyncWorld world = new();
        Machine server = Server(world, "svc@web01");

        PushReport report = (await server.PushAsync(MustCreate("drop-4f9a1c"))).ShouldSucceed();

        report.Created.ShouldBeTrue();
        report.Committed.ShouldBeTrue();
        report.HandOff!.DeleteCommand.ShouldBe("mysync delete drop-4f9a1c --yes");
    }

    [Fact]
    public async Task ATakenName_Should_FailAsTaken_WithNothingUploaded()
    {
        SyncWorld world = new();
        Machine laptop = world.Machine("usman@DEV-LAPTOP");
        laptop.Folder.WriteFile("readme.md", "hello");
        CreatedShare existing = (await laptop.CreateAsync(new InitShareCommand(ShareName.Create("logs").Value))).ShouldSucceed();
        int uploads = world.Store.ObjectUploads;
        Machine server = Server(world, "svc@web01");

        SharedKernel.Error error = (await server.PushAsync(MustCreate("logs"))).ShouldFail();

        error.Code.ShouldBe("Shares.NameTaken");
        error.Description.ShouldContain(existing.ShareId.ToString());
        world.Store.ObjectUploads.ShouldBe(uploads);
        server.Sources.TotalOpens.ShouldBe(0);
        (await server.PushAsync(MustCreate("logs", dryRun: true))).ShouldFail().Code.ShouldBe("Shares.NameTaken");
    }

    [Fact]
    public async Task AnUnfinishedShareOfThatName_Should_CountAsTaken()
    {
        SyncWorld world = new();
        var other = ShareId.New();
        (await world.Aliases.CreateAsync(new Domain.Shares.AliasRecord(ShareName.Create("logs").Value, other, world.Clock.UtcNow, "x@y"), SyncWorld.Ct)).ShouldSucceed();
        Machine server = Server(world, "svc@web01");

        (await server.PushAsync(MustCreate("logs"))).ShouldFail().Code.ShouldBe("Shares.NameTaken");
    }

    [Fact]
    public async Task LosingTheNameClaim_Should_FailAsTaken_NotJoinTheOtherShare()
    {
        SyncWorld world = new();
        Machine server = Server(world, "svc@web01");
        Machine other = Server(world, "svc@web02");
        world.Aliases.BeforeCreate = async _ =>
        {
            world.Aliases.BeforeCreate = null;
            (await other.PushAsync(new PushCommand(ShareReference.Parse("incident-logs").Value, [], Create: true))).ShouldSucceed();
        };

        SharedKernel.Error error = (await server.PushAsync(MustCreate("incident-logs"))).ShouldFail();

        error.Code.ShouldBe("Shares.NameTaken");
        ShareId winner = (await world.Aliases.GetAsync(ShareName.Create("incident-logs").Value, SyncWorld.Ct)).Value!.Alias.ShareId;
        Domain.Manifests.Manifest head = await world.HeadAsync(winner);
        head.Entries.Keys.ShouldNotContain(path => path.Value.StartsWith("web01/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AShareId_Should_NeedAName() =>
        (await Server(new SyncWorld(), "svc@web01").PushAsync(new PushCommand(ShareReference.For(ShareId.New()), []) { MustCreate = true }))
            .ShouldFail().Code.ShouldBe("Push.CreateNeedsName");
}
