using MySync.Domain.Mcp;
using Shouldly;
using Xunit;

namespace MySync.Domain.UnitTests.Mcp;

/// <summary>Whether a canonical path is inside an allowed folder, for both flavours on every OS (CLAUDE.md §10h).</summary>
public sealed class AllowedFolderRulesTests
{
    [Theory]
    [InlineData("/work", "/work", true)]
    [InlineData("/work", "/work/a.txt", true)]
    [InlineData("/work/", "/work/a/b", true)]
    [InlineData("/work", "/work-private/a.txt", false)]
    [InlineData("/work", "/workshop", false)]
    [InlineData("/work", "/", false)]
    [InlineData("/work", "/WORK/a.txt", false)]
    [InlineData("/", "/anything", true)]
    [InlineData("/work", "", false)]
    public void Unix_Should_CompareWholeSegments_WithCase(string folder, string path, bool inside) =>
        AllowedFolderRules.Contains(folder, path, windows: false).ShouldBe(inside);

    [Theory]
    [InlineData(@"C:\work", @"C:\work\a.txt", true)]
    [InlineData(@"C:\work", @"c:\WORK\a.txt", true)]
    [InlineData(@"C:\work", "C:/work/a.txt", true)]
    [InlineData(@"C:\work\", @"C:\work", true)]
    [InlineData(@"C:\work", @"C:\work-private\a.txt", false)]
    [InlineData(@"C:\work", @"D:\work\a.txt", false)]
    [InlineData(@"C:\work", @"\\server\share\work\a.txt", false)]
    [InlineData(@"\\server\share", @"\\server\share\a.txt", true)]
    [InlineData(@"\\server\share", @"\\server\share2\a.txt", false)]
    [InlineData(@"\\server\share", @"\\other\share\a.txt", false)]
    [InlineData(@"C:\", @"C:\a.txt", true)]
    public void Windows_Should_IgnoreCase_AndKeepDrivesAndSharesApart(string folder, string path, bool inside) =>
        AllowedFolderRules.Contains(folder, path, windows: true).ShouldBe(inside);

    [Theory]
    [InlineData(@"\\?\C:\work\a.txt")]
    [InlineData(@"\\.\C:\work\a.txt")]
    [InlineData("//?/C:/work/a.txt")]
    public void WindowsDevicePaths_Should_NeverBeInside(string path)
    {
        AllowedFolderRules.Contains(@"C:\work", path, windows: true).ShouldBeFalse();
        AllowedFolderRules.Contains(path, path, windows: true).ShouldBeFalse();
    }

    [Theory]
    [InlineData("/work/.mysynctool", true)]
    [InlineData("/work/sub/.mysynctool.lock", true)]
    [InlineData(@"C:\work\.MySyncTool.log", true)]
    [InlineData("/work/.mysynctool.ui", true)]
    [InlineData("/work/.mysynctool.tmp/staged", true)]
    [InlineData("/work/.mysync-pull.tmp/x", true)]
    [InlineData("/work/.mysyncignore", false)]
    [InlineData("/work/my.mysynctool", false)]
    [InlineData("/work/.mysynctool-notes/a.txt", false)]
    public void OwnFiles_Should_BeFoundAtAnyDepth(string path, bool own) =>
        AllowedFolderRules.IsOwnFile(path).ShouldBe(own);
}
