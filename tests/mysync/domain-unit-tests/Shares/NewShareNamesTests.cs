using MySync.Domain.Shares;
using Shouldly;
using Xunit;

namespace MySync.Domain.UnitTests.Shares;

public sealed class NewShareNamesTests
{
    [Theory]
    [InlineData("Q3 Reports", "q3-reports-4f9a1c")]
    [InlineData("scripts", "scripts-4f9a1c")]
    [InlineData("Ünïcödé", "unicode-4f9a1c")]
    [InlineData("!!!", "drop-4f9a1c")]
    [InlineData("a", "drop-4f9a1c")]
    [InlineData("", "drop-4f9a1c")]
    [InlineData(null, "drop-4f9a1c")]
    public void AName_Should_BeTheFoldersSlug_ThenTheSuffix(string? folder, string expected) =>
        NewShareNames.Generate(folder, "4f9a1c").Value.ShouldBe(expected);

    [Fact]
    public void ALongFolderName_Should_BeCut_SoTheNameFits()
    {
        ShareName name = NewShareNames.Generate(new string('x', 32) + "-yyyyyyyyyy", "000000");

        name.Value.Length.ShouldBeLessThanOrEqualTo(ShareName.MaxLength);
        name.Value.ShouldBe(new string('x', 32) + "-000000");
    }

    [Fact]
    public void RandomNames_Should_BeValid_AndDiffer()
    {
        HashSet<string> names = [.. Enumerable.Range(0, 50).Select(_ => NewShareNames.Generate("work").Value)];

        names.Count.ShouldBeGreaterThan(45);
        names.ShouldAllBe(name => name.StartsWith("work-", StringComparison.Ordinal) && name.Length == "work-".Length + NewShareNames.SuffixLength);
    }

    [Theory]
    [InlineData("4F9A1C")]
    [InlineData("4f9a1")]
    [InlineData("4f9a1g")]
    public void ASuffix_Should_BeSixLowercaseHexCharacters(string suffix) =>
        Should.Throw<ArgumentException>(() => NewShareNames.Generate("work", suffix));
}
