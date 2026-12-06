using MySync.Domain.Shares;
using MySync.Domain.Sync.Push;
using Shouldly;
using Xunit;

namespace MySync.Domain.UnitTests.Sync.Push;

/// <summary>The commands a push prints for whoever fetches its files: written once for bash, PowerShell and cmd.</summary>
public class PushHandOffTests
{
    private static readonly DateTimeOffset Started = new(2026, 11, 21, 5, 12, 7, TimeSpan.Zero);
    private static readonly ShareReference Logs = ShareReference.For(ShareName.Create("incident-logs").Value);

    [Fact]
    public void APushIntoAnExistingShare_Should_PullThatFolder_AndNeverDelete()
    {
        var handOff = PushHandOff.For(Logs, "web01/20261121-051207Z", created: false);

        handOff.PullCommand.ShouldBe("mysync pull incident-logs web01/20261121-051207Z");
        handOff.DeleteCommand.ShouldBeNull();
    }

    [Fact]
    public void APushThatCreatedTheShare_Should_PullTheWholeShare_ThenDeleteIt()
    {
        var handOff = PushHandOff.For(Logs, "web01/20261121-051207Z", created: true);

        handOff.PullCommand.ShouldBe("mysync pull incident-logs");
        handOff.DeleteCommand.ShouldBe("mysync delete incident-logs --yes");
    }

    [Fact]
    public void AShareGivenByItsId_Should_BeNamedByItsId()
    {
        var id = ShareId.New();

        var handOff = PushHandOff.For(ShareReference.For(id), "web01/20261121-051207Z", created: false);

        handOff.PullCommand.ShouldBe($"mysync pull {id} web01/20261121-051207Z");
    }

    [Fact]
    public void TheFolder_Should_BeTheTargetPushTargetMakes_WithForwardSlashes_AndItsSuffix()
    {
        string folder = PushTarget.Create("web01", Started).Value.Candidate(2).Value;

        PushHandOff.For(Logs, folder, created: false).PullCommand.ShouldBe("mysync pull incident-logs web01/20261121-051207Z-2");
    }

    [Theory]
    [InlineData("web01.prod_eu-2/20261121-051207Z")]
    [InlineData("WEB01/20261121-051207Z")]
    public void APlainFolder_Should_NotBeQuoted(string folder) =>
        PushHandOff.For(Logs, folder, created: false).PullCommand.ShouldBe($"mysync pull incident-logs {folder}");

    [Theory]
    [InlineData("build server/20261121-051207Z")]
    [InlineData("café/20261121-051207Z")]
    [InlineData("a&b/20261121-051207Z")]
    [InlineData("it's/20261121-051207Z")]
    [InlineData("a;b/20261121-051207Z")]
    public void AFolderWithAnythingElse_Should_BeDoubleQuoted(string folder) =>
        PushHandOff.For(Logs, folder, created: false).PullCommand.ShouldBe($"mysync pull incident-logs \"{folder}\"");

    [Fact]
    public void AHostSanitisedByPushTarget_Should_StillBeQuotedWhereItNeedsIt()
    {
        string folder = PushTarget.Create("build server", Started).Value.Candidate(1).Value;

        PushHandOff.For(Logs, folder, created: false).PullCommand.ShouldBe("mysync pull incident-logs \"build server/20261121-051207Z\"");
    }

    [Theory]
    [InlineData("a\"b/20261121-051207Z")]
    [InlineData("cost$/20261121-051207Z")]
    [InlineData("a`b/20261121-051207Z")]
    [InlineData("100%/20261121-051207Z")]
    [InlineData("wow!/20261121-051207Z")]
    [InlineData("a“b/20261121-051207Z")]
    [InlineData("a”b/20261121-051207Z")]
    [InlineData("a„b/20261121-051207Z")]
    public void AFolderNoQuotingKeepsLiteralEverywhere_Should_GetNoCommand(string folder)
    {
        var handOff = PushHandOff.For(Logs, folder, created: false);

        handOff.PullCommand.ShouldBeNull();
        handOff.DeleteCommand.ShouldBeNull();
    }

    [Fact]
    public void ACreatedShare_Should_GetBothCommands_WhateverItsFolder() =>
        PushHandOff.For(Logs, "cost$/20261121-051207Z", created: true).PullCommand.ShouldBe("mysync pull incident-logs");

    [Theory]
    [InlineData("-web/20261121-051207Z", "mysync pull incident-logs ./-web/20261121-051207Z")]
    [InlineData("-a b/20261121-051207Z", "mysync pull incident-logs \"./-a b/20261121-051207Z\"")]
    public void AFolderStartingWithADash_Should_NotLookLikeAnOption(string folder, string expected) =>
        PushHandOff.For(Logs, folder, created: false).PullCommand.ShouldBe(expected);
}
