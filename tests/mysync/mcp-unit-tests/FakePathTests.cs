using MySync.Application.Abstractions.FileSystem;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>
/// The fakes these tests share with real temp folders take a Windows drive path as absolute, whatever its
/// separators: checked here on every OS, since only the Windows runner would hand them one otherwise.
/// </summary>
public sealed class FakePathTests
{
    [Fact]
    public void Sources_Should_FindAFileWrittenUnderADrivePath_WithEitherSeparator()
    {
        InMemoryLocalSources sources = new() { CurrentDirectory = @"C:\Users\me\Temp\work" };
        sources.WriteFile(@"C:\Users\me\Temp\work/app/a.log", "a");

        sources.Inspect(@"C:\Users\me\Temp\work\app\a.log").Kind.ShouldBe(LocalSourceKind.File);
        sources.Inspect(@"C:\Users\me\Temp\work\app").Kind.ShouldBe(LocalSourceKind.Folder);
        sources.Inspect("app/a.log").Kind.ShouldBe(LocalSourceKind.File);
        sources.Exists(@"C:\Users\me\Temp\work\app\a.log").ShouldBeTrue();
        sources.ReadBytes(@"C:/Users/me/Temp/work/app/a.log").ShouldBe("a"u8.ToArray());
    }

    [Fact]
    public void Sources_Should_KeepAUnixPathAsItWas()
    {
        InMemoryLocalSources sources = new();
        sources.WriteFile("/srv/app/a.log", "a");

        sources.Inspect("/srv/app/a.log").Kind.ShouldBe(LocalSourceKind.File);
        sources.Inspect("a.log").Kind.ShouldBe(LocalSourceKind.File);
        sources.Exists("/srv/app/a.log").ShouldBeTrue();
    }

    [Fact]
    public void PullFolders_Should_TakeADrivePathAsItIs()
    {
        InMemoryLocalFolderFactory folders = new() { CurrentDirectory = @"C:\Users\me\work" };

        folders.OpenPullDestination(@"D:\pulled\").RootPath.ShouldBe(@"D:\pulled");
        folders.OpenPullDestination("pulled").RootPath.ShouldBe(Path.Join(@"C:\Users\me\work", "pulled"));
    }
}
