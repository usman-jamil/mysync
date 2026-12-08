using MySync.Domain.Paths;
using MySync.Domain.Sync.Push;
using Shouldly;
using Xunit;

namespace MySync.Domain.UnitTests.Sync.Push;

/// <summary><c>--stdin &lt;name&gt;</c>: which names are a file in the push folder, and what it may not meet.</summary>
public class PushStdinTests
{
    private static SharePath P(string path) => SharePath.Create(path).Value;

    [Theory]
    [InlineData("run.log")]
    [InlineData("out/run.log")]
    [InlineData("journal 2026-12-08.txt")]
    [InlineData("été/sortie.log")]
    [InlineData("_mysync-push.json.txt")]
    [InlineData("out/_mysync-push.json")] // only the record's own place is taken
    public void AValidName_Should_BeAPathInThePushFolder(string name)
    {
        PushStdin.ParseName(name).Value.Value.ShouldBe(PathRules.ToNfc(name));
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("../run.log", "")]
    [InlineData("a/../../run.log", "")]
    [InlineData("/var/log/run.log", "")]
    [InlineData("C:/run.log", "")]
    [InlineData("a\\b.log", "")]
    [InlineData("_mysync-push.json", "push record")]
    [InlineData(".mysynctool", "never pushes")]
    [InlineData("out/.mysynctool.tmp", "never pushes")]
    [InlineData(".mysynctool.anything", "never pushes")]
    [InlineData("out/.DS_Store", "never pushes")]
    [InlineData("out/Thumbs.db", "never pushes")]
    [InlineData("._run.log", "never pushes")]
    public void AnInvalidName_Should_BeRefused_SayingWhy(string name, string reason)
    {
        SharedKernel.Error error = PushStdin.ParseName(name).Error;

        error.Code.ShouldBe("Push.InvalidStdinName");
        error.Description.ShouldContain(reason);
        error.Description.ShouldContain("run.log or out/run.log");
    }

    [Theory]
    [InlineData("run.log", "run.log")]
    [InlineData("out/run.log", "out")] // a pushed file where its folder goes
    [InlineData("out", "out/a.log")] // a pushed folder's file under its name
    [InlineData("out", "out")] // an empty folder
    public void Meeting_APushedPath_Should_BeACollision_NamingBoth(string stdin, string pushed)
    {
        SharedKernel.Error error = PushStdin.CheckCollision(P(stdin), [P("other.txt"), P(pushed)]).Error;

        error.Code.ShouldBe("Push.StdinCollision");
        error.Description.ShouldContain($"--stdin {stdin}");
        error.Description.ShouldContain($"'{pushed}'");
    }

    [Theory]
    [InlineData("run.log", "run.log2")]
    [InlineData("out/run.log", "outside/run.log")]
    [InlineData("out", "outer/a")]
    public void PathsThatOnlyShareAPrefix_Should_NotCollide(string stdin, string pushed)
    {
        PushStdin.CheckCollision(P(stdin), [P(pushed)]).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void TheEmptyWarning_Should_NameTheFile()
    {
        PushStdin.EmptyWarning(P("out/run.log")).ShouldBe("Standard input was empty: pushed an empty out/run.log.");
    }
}
