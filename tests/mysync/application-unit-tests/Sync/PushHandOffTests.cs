using MySync.Application.Shares.Init;
using MySync.Application.Sync.Push;
using MySync.Application.UnitTests.TestSupport;
using MySync.Domain.Shares;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.Application.UnitTests.Sync;

/// <summary>
/// What a push hands to whoever fetches its files (<see cref="PushReport.HandOff"/>, CLAUDE.md §10b):
/// the pull command for this push's folder, and a delete command only for a share this push created.
/// </summary>
public class PushHandOffTests
{
    // SyncWorld's clock: 2026-11-16 09:00:00 UTC.
    private const string Stamp = "20261116-090000Z";

    private static ShareReference Ref(string value) => ShareReference.Parse(value).Value;

    private static Machine Server(SyncWorld world, string name = "svc@web01")
    {
        Machine server = world.Machine(name);
        server.Sources.WriteFile("/srv/app/a.log", "a1\n");
        return server;
    }

    private static async Task<(SyncWorld World, Machine Server, ShareId ShareId)> ExistingShare()
    {
        SyncWorld world = new();
        Machine laptop = world.Machine("usman@DEV-LAPTOP");
        CreatedShare created = (await laptop.CreateAsync(new InitShareCommand(ShareName.Create("logs").Value))).ShouldSucceed();
        return (world, Server(world), created.ShareId);
    }

    [Fact]
    public async Task APushIntoAnExistingShare_Should_PullItsFolder_AndNeverDelete()
    {
        (_, Machine server, _) = await ExistingShare();

        PushReport report = (await server.PushAsync("logs")).ShouldSucceed();

        report.HandOff!.PullCommand.ShouldBe($"mysync pull logs web01/{Stamp}");
        report.HandOff.DeleteCommand.ShouldBeNull();
    }

    [Fact]
    public async Task APushNamingTheShareByItsId_Should_NameItTheSameWay()
    {
        (_, Machine server, ShareId shareId) = await ExistingShare();

        PushReport report = (await server.PushAsync(shareId.ToString())).ShouldSucceed();

        report.HandOff!.PullCommand.ShouldBe($"mysync pull {shareId} web01/{Stamp}");
    }

    [Fact]
    public async Task ASecondPushInTheSameSecond_Should_NameItsOwnFolder()
    {
        (_, Machine server, _) = await ExistingShare();

        (await server.PushAsync("logs")).ShouldSucceed();
        PushReport second = (await server.PushAsync("logs")).ShouldSucceed();

        second.HandOff!.PullCommand.ShouldBe($"mysync pull logs web01/{Stamp}-2");
    }

    [Theory]
    [InlineData("db-eu.2", $"mysync pull logs db-eu.2/{Stamp}")]
    [InlineData("build server", $"mysync pull logs \"build server/{Stamp}\"")]
    public async Task AHostOption_Should_NameTheHostFolder_QuotedWhereItNeedsIt(string host, string expected)
    {
        (_, Machine server, _) = await ExistingShare();

        PushReport report = (await server.PushAsync(new PushCommand(Ref("logs"), [], Host: host))).ShouldSucceed();

        report.HandOff!.PullCommand.ShouldBe(expected);
    }

    [Fact]
    public async Task AHostNoShellTakesLiterally_Should_GetNoCommand_ButStillPush()
    {
        (_, Machine server, _) = await ExistingShare();

        PushReport report = (await server.PushAsync(new PushCommand(Ref("logs"), [], Host: "cost$"))).ShouldSucceed();

        report.Committed.ShouldBeTrue();
        report.Target.ShouldBe($"cost$/{Stamp}");
        report.HandOff!.PullCommand.ShouldBeNull();
        report.HandOff.DeleteCommand.ShouldBeNull();
    }

    [Fact]
    public async Task CreateOnAFreeName_Should_PullTheWholeShare_ThenDeleteIt()
    {
        SyncWorld world = new();
        Machine server = Server(world);

        PushReport report = (await server.PushAsync(new PushCommand(Ref("drop-4471"), [], Create: true))).ShouldSucceed();

        report.Created.ShouldBeTrue();
        report.HandOff!.PullCommand.ShouldBe("mysync pull drop-4471");
        report.HandOff.DeleteCommand.ShouldBe("mysync delete drop-4471 --yes");
    }

    [Fact]
    public async Task CreateOnAShareThatExists_Should_OnlyPullItsFolder()
    {
        (_, Machine server, _) = await ExistingShare();

        PushReport report = (await server.PushAsync(new PushCommand(Ref("logs"), [], Create: true))).ShouldSucceed();

        report.Created.ShouldBeFalse();
        report.HandOff!.PullCommand.ShouldBe($"mysync pull logs web01/{Stamp}");
        report.HandOff.DeleteCommand.ShouldBeNull();
    }

    [Fact]
    public async Task CreateLosingTheNameClaim_Should_OnlyPullItsFolder_AndNeverDeleteTheWinnersShare()
    {
        SyncWorld world = new();
        Machine server = Server(world);
        Machine other = Server(world, "svc@web02");
        PushReport? winner = null;
        world.Aliases.BeforeCreate = async _ =>
        {
            world.Aliases.BeforeCreate = null;
            winner = (await other.PushAsync(new PushCommand(Ref("drop-4471"), [], Create: true))).ShouldSucceed();
        };

        PushReport report = (await server.PushAsync(new PushCommand(Ref("drop-4471"), [], Create: true))).ShouldSucceed();

        report.Created.ShouldBeFalse();
        report.HandOff!.PullCommand.ShouldBe($"mysync pull drop-4471 web01/{Stamp}");
        report.HandOff.DeleteCommand.ShouldBeNull();
        winner!.HandOff!.DeleteCommand.ShouldBe("mysync delete drop-4471 --yes");
    }

    [Fact]
    public async Task ADryRun_Should_CarryTheSameCommands()
    {
        (_, Machine server, _) = await ExistingShare();

        PushReport report = (await server.PushAsync(new PushCommand(Ref("logs"), [], DryRun: true))).ShouldSucceed();

        report.HandOff!.PullCommand.ShouldBe($"mysync pull logs web01/{Stamp}");
        report.HandOff.DeleteCommand.ShouldBeNull();
    }

    [Fact]
    public async Task ADryRunOfCreateOnAFreeName_Should_CarryBothCommands()
    {
        SyncWorld world = new();
        Machine server = Server(world);

        PushReport report = (await server.PushAsync(new PushCommand(Ref("drop-4471"), [], Create: true, DryRun: true))).ShouldSucceed();

        report.ShareId.ShouldBeNull();
        report.HandOff!.PullCommand.ShouldBe("mysync pull drop-4471");
        report.HandOff.DeleteCommand.ShouldBe("mysync delete drop-4471 --yes");
    }

    [Fact]
    public async Task ADryRunOfCreateOnAShareThatExists_Should_OnlyPullItsFolder()
    {
        (_, Machine server, _) = await ExistingShare();

        PushReport report = (await server.PushAsync(new PushCommand(Ref("logs"), [], Create: true, DryRun: true))).ShouldSucceed();

        report.HandOff!.PullCommand.ShouldBe($"mysync pull logs web01/{Stamp}");
        report.HandOff.DeleteCommand.ShouldBeNull();
    }

    [Fact]
    public async Task NothingToPush_Should_HandNothingOff()
    {
        (_, Machine server, _) = await ExistingShare();
        server.Sources.AddFolder("/srv/empty");
        server.Sources.CurrentDirectory = "/srv/empty";

        PushReport report = (await server.PushAsync("logs")).ShouldSucceed();

        report.NothingToPush.ShouldBeTrue();
        report.HandOff.ShouldBeNull();
    }

    [Fact]
    public async Task CreateWithNothingToPush_Should_HandNothingOff()
    {
        SyncWorld world = new();
        Machine server = world.Machine("svc@web01");
        server.Sources.AddFolder("/srv/app");

        PushReport report = (await server.PushAsync(new PushCommand(Ref("drop-4471"), [], Create: true))).ShouldSucceed();

        report.HandOff.ShouldBeNull();
    }
}
