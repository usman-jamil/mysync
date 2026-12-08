using System.Text.Json;
using System.Text.Json.Nodes;
using MySync.Domain.Mcp;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>
/// Every local path goes through one resolver (CLAUDE.md §10h): the escape attempts, through real tools on
/// a real disk. The Windows forms of the containment rule are pinned for both flavours in
/// <c>MySync.Domain.UnitTests</c> (<c>AllowedFolderRulesTests</c>); here they must not escape on this OS.
/// </summary>
public sealed class PathResolverTests
{
    private readonly McpWorld _world = new();

    [Fact]
    public async Task DotDot_Should_NotLeaveTheAllowedFolder()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        string outside = McpWorld.NewFolder();
        await File.WriteAllTextAsync(Path.Combine(outside, "secret.txt"), "x", TestContext.Current.CancellationToken);
        await using McpHarness mcp = await ConnectAsync(machine);

        string escape = Path.Combine(machine.Folder.RootPath, "..", Path.GetFileName(outside), "secret.txt");
        ToolResult result = await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = escape });

        result.ShouldFail("Mcp.PathNotAllowed").ErrorDescription.ShouldContain(machine.Folder.RootPath);
    }

    [Fact]
    public async Task ARelativeDotDot_Should_NotLeaveTheAllowedFolder()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        await using McpHarness mcp = await ConnectAsync(machine);

        (await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = "../.." })).ShouldFail("Mcp.PathNotAllowed");
    }

    [Fact]
    public async Task AnAbsolutePathOutside_Should_BeRefused_NamingTheAllowedFolders()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        string outside = McpWorld.NewFolder();
        await using McpHarness mcp = await ConnectAsync(machine);

        ToolResult result = await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = outside });

        result.ShouldFail("Mcp.PathNotAllowed");
        result.ExitCode.ShouldBe(2);
        result.ErrorDescription.ShouldContain(machine.Folder.RootPath);
        result.ErrorDescription.ShouldContain("--allow");
    }

    [Fact]
    public async Task ASiblingSharingAPrefix_Should_BeOutside()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        string sibling = machine.Folder.RootPath + "-private";
        Directory.CreateDirectory(sibling);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(sibling, "a.txt"), "x", TestContext.Current.CancellationToken);
            await using McpHarness mcp = await ConnectAsync(machine);

            (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = Path.Combine(sibling, "a.txt") })).ShouldFail("Mcp.PathNotAllowed");
        }
        finally
        {
            Directory.Delete(sibling, recursive: true);
        }
    }

    [Fact]
    public async Task AFileLinkLeadingOut_Should_BeRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic links need extra rights on Windows.");
        McpMachine machine = _world.DiskMachine("laptop");
        string outside = McpWorld.NewFolder();
        string target = Path.Combine(outside, "secret.txt");
        await File.WriteAllTextAsync(target, "secret", TestContext.Current.CancellationToken);
        File.CreateSymbolicLink(Path.Combine(machine.Folder.RootPath, "innocent.txt"), target);
        await using McpHarness mcp = await ConnectAsync(machine);

        ToolResult result = await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = Path.Combine(machine.Folder.RootPath, "innocent.txt") });

        result.ShouldFail("Mcp.PathNotAllowed").Text.ShouldNotContain("secret\"");
    }

    [Fact]
    public async Task AFolderLinkLeadingOut_Should_BeRefused_AndNotSearched()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic links need extra rights on Windows.");
        McpMachine machine = _world.DiskMachine("laptop");
        string outside = McpWorld.NewFolder();
        await File.WriteAllTextAsync(Path.Combine(outside, "secret.txt"), "needle", TestContext.Current.CancellationToken);
        Directory.CreateSymbolicLink(Path.Combine(machine.Folder.RootPath, "door"), outside);
        await File.WriteAllTextAsync(Path.Combine(machine.Folder.RootPath, "here.txt"), "no match", TestContext.Current.CancellationToken);
        await using McpHarness mcp = await ConnectAsync(machine);

        (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = Path.Combine(machine.Folder.RootPath, "door", "secret.txt") }))
            .ShouldFail("Mcp.PathNotAllowed");
        (await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = Path.Combine(machine.Folder.RootPath, "door") }))
            .ShouldFail("Mcp.PathNotAllowed");

        JsonElement searched = (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = machine.Folder.RootPath, ["pattern"] = "needle" })).ShouldSucceed();
        searched.GetProperty("matches").GetArrayLength().ShouldBe(0);

        JsonElement listed = (await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = machine.Folder.RootPath })).ShouldSucceed();
        listed.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("name").GetString() == "door")
            .GetProperty("kind").GetString().ShouldBe("link");
    }

    [Fact]
    public async Task ALinkFromOutside_LeadingIn_Should_BeAllowed_AsWhereItLeads()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic links need extra rights on Windows.");
        McpMachine machine = _world.DiskMachine("laptop");
        await File.WriteAllTextAsync(Path.Combine(machine.Folder.RootPath, "a.txt"), "inside", TestContext.Current.CancellationToken);
        string outside = McpWorld.NewFolder();
        Directory.CreateSymbolicLink(Path.Combine(outside, "in"), machine.Folder.RootPath);
        await using McpHarness mcp = await ConnectAsync(machine);

        JsonElement read = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = Path.Combine(outside, "in", "a.txt") })).ShouldSucceed();

        read.GetProperty("file").GetString().ShouldBe(Path.Combine(machine.Folder.RootPath, "a.txt"));
    }

    [Fact]
    public async Task DifferingCase_Should_ResolveToTheFileOnDisk_OrNotExist()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        Directory.CreateDirectory(Path.Combine(machine.Folder.RootPath, "Logs"));
        await File.WriteAllTextAsync(Path.Combine(machine.Folder.RootPath, "Logs", "App.log"), "line", TestContext.Current.CancellationToken);
        await using McpHarness mcp = await ConnectAsync(machine);

        ToolResult result = await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = Path.Combine(machine.Folder.RootPath, "LOGS", "app.LOG") });

        if (CaseInsensitiveDisk(machine.Folder.RootPath))
        {
            result.ShouldSucceed().GetProperty("file").GetString().ShouldBe(Path.Combine(machine.Folder.RootPath, "Logs", "App.log"));
        }
        else
        {
            result.ShouldFail("Local.NotFound");
        }
    }

    [Fact]
    public async Task TheAllowedFolderInAnotherCase_Should_StillBeInside()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        Assert.SkipUnless(CaseInsensitiveDisk(machine.Folder.RootPath), "Only a disk that ignores case has another spelling of a folder.");
        await File.WriteAllTextAsync(Path.Combine(machine.Folder.RootPath, "a.txt"), "x", TestContext.Current.CancellationToken);
        await using McpHarness mcp = await ConnectAsync(machine);

        (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = Path.Combine(machine.Folder.RootPath.ToUpperInvariant(), "a.txt") }))
            .ShouldSucceed();
    }

    [Theory]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData(@"\\server\share\secret.txt")]
    [InlineData(@"\\?\C:\secret.txt")]
    [InlineData("C:secret.txt")]
    [InlineData(@"\secret.txt")]
    public async Task WindowsForms_Should_NotEscape(string typed)
    {
        McpMachine machine = _world.DiskMachine("laptop");
        await using McpHarness mcp = await ConnectAsync(machine);

        ToolResult result = await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = typed });

        // Windows: outside the allowed folder. Elsewhere a backslash is part of a name: a file inside that isn't there.
        result.ShouldFail(OperatingSystem.IsWindows() ? "Mcp.PathNotAllowed" : "Local.NotFound");
    }

    [Theory]
    [InlineData(".mysynctool")]
    [InlineData(".mysynctool.lock")]
    [InlineData(".mysynctool.log")]
    [InlineData(".mysynctool.ui")]
    [InlineData(".MySyncTool")]
    [InlineData(".mysynctool.tmp/x")]
    public async Task MysyncsOwnFiles_Should_NeverBeRead(string name)
    {
        McpMachine machine = _world.DiskMachine("laptop");
        string file = Path.Combine(machine.Folder.RootPath, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "{\"state\":1}", TestContext.Current.CancellationToken);
        await using McpHarness mcp = await ConnectAsync(machine);

        (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = file })).ShouldFail("Mcp.OwnFile");
        (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = file, ["pattern"] = "state" })).ShouldFail("Mcp.OwnFile");
    }

    [Fact]
    public async Task MysyncsOwnFiles_Should_BeLeftOutOfListingsAndSearches()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        await File.WriteAllTextAsync(Path.Combine(machine.Folder.RootPath, ".mysynctool"), "needle", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(machine.Folder.RootPath, ".mysynctool.log"), "needle", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(machine.Folder.RootPath, "a.txt"), "needle", TestContext.Current.CancellationToken);
        await using McpHarness mcp = await ConnectAsync(machine);

        JsonElement listed = (await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = machine.Folder.RootPath })).ShouldSucceed();
        listed.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("name").GetString()).ShouldBe(["a.txt"]);

        JsonElement searched = (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = machine.Folder.RootPath, ["pattern"] = "needle" })).ShouldSucceed();
        searched.GetProperty("matches").EnumerateArray().Select(match => Path.GetFileName(match.GetProperty("file").GetString())).ShouldBe(["a.txt"]);
    }

    [Fact]
    public async Task ARelativePath_Should_ResolveAgainstTheStartFolder()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        Directory.CreateDirectory(Path.Combine(machine.Folder.RootPath, "sub"));
        await File.WriteAllTextAsync(Path.Combine(machine.Folder.RootPath, "sub", "a.txt"), "x", TestContext.Current.CancellationToken);
        await using McpHarness mcp = await ConnectAsync(machine);

        JsonElement read = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = "sub/a.txt" })).ShouldSucceed();

        read.GetProperty("file").GetString().ShouldBe(Path.Combine(machine.Folder.RootPath, "sub", "a.txt"));
    }

    [Fact]
    public async Task ARelativePath_Should_BeRefused_WhenTheStartFolderIsntAllowed()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        string other = McpWorld.NewFolder();
        await using McpHarness mcp = machine.Connect(allow: [other]);
        await mcp.InitializeAsync();

        ToolResult result = await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = "." });

        result.ShouldFail("Mcp.PathNotAllowed").Text.ShouldContain("absolute path");
    }

    [Fact]
    public async Task SeveralAllowedFolders_Should_AllBeUsable()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        string other = McpWorld.NewFolder();
        await using McpHarness mcp = machine.Connect(allow: [machine.Folder.RootPath, other]);
        await mcp.InitializeAsync();

        (await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = machine.Folder.RootPath })).ShouldSucceed();
        (await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = other })).ShouldSucceed();
    }

    [Fact]
    public async Task StartedInTheHomeFolder_Should_AllowNoFolder_ButShareToolsStillWork()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        McpMachine machine = _world.Machine("laptop").Write("a.txt", "a");
        await machine.CreateAsync("next-wave");
        await using McpHarness mcp = machine.Connect(startFolder: home);
        await mcp.InitializeAsync();

        foreach ((string tool, JsonObject arguments) in PathTools(home))
        {
            ToolResult result = await mcp.CallAsync(tool, arguments);
            result.ShouldFail("Mcp.NoAllowedFolder");
            result.Text.ShouldContain("--allow");
            result.Text.ShouldContain("MYSYNC_MCP_ALLOW");
        }

        (await mcp.CallAsync("list_shares")).ShouldSucceed();
        (await mcp.CallAsync("share_info", new JsonObject { ["share"] = "next-wave" })).ShouldSucceed();
    }

    [Fact]
    public void AllowingTheHomeFolder_Should_BeRefusedAtStart()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        McpAllowedFolders.Resolve(McpWorld.Browser, [home], McpWorld.NewFolder()).Error.Code.ShouldBe("Mcp.AllowedFolderUnsafe");
        McpAllowedFolders.Resolve(McpWorld.Browser, [Path.GetPathRoot(home)!], McpWorld.NewFolder()).Error.Code.ShouldBe("Mcp.AllowedFolderUnsafe");
    }

    [Fact]
    public void AllowingAFolderThatIsntThere_Should_BeRefusedAtStart()
    {
        string start = McpWorld.NewFolder();

        McpAllowedFolders.Resolve(McpWorld.Browser, [Path.Combine(start, "missing")], start).Error.Code.ShouldBe("Mcp.AllowedFolderMissing");
        File.WriteAllText(Path.Combine(start, "a-file"), "x");
        McpAllowedFolders.Resolve(McpWorld.Browser, [Path.Combine(start, "a-file")], start).Error.Code.ShouldBe("Mcp.AllowedFolderMissing");
    }

    [Fact]
    public void AnAllowedFolder_Should_BeCanonical()
    {
        string start = McpWorld.NewFolder();
        Directory.CreateDirectory(Path.Combine(start, "work"));

        McpAllowedFolders allowed = McpAllowedFolders.Resolve(McpWorld.Browser, [Path.Combine(start, "work", "..", "work") + Path.DirectorySeparatorChar], start).Value;

        allowed.Folders.ShouldBe([Path.Combine(start, "work")]);
    }

    private static IEnumerable<(string Tool, JsonObject Arguments)> PathTools(string folder) =>
    [
        ("folder_status", new JsonObject { ["folder"] = folder }),
        ("list_local_folder", new JsonObject { ["folder"] = folder }),
        ("read_local_text", new JsonObject { ["file"] = Path.Combine(folder, "a.txt") }),
        ("search_local_text", new JsonObject { ["path"] = folder, ["pattern"] = "x" }),
    ];

    private static async Task<McpHarness> ConnectAsync(McpMachine machine)
    {
        McpHarness mcp = machine.Connect();
        await mcp.InitializeAsync();
        return mcp;
    }

    private static bool CaseInsensitiveDisk(string folder) => !string.Equals(folder, folder.ToUpperInvariant(), StringComparison.Ordinal) && Directory.Exists(folder.ToUpperInvariant());

    [Fact]
    public void TheOwnFileRule_Should_MatchEveryArtifactName() =>
        AllowedFolderRules.IsOwnFile("/a/.mysync-pull.tmp/x").ShouldBeTrue();
}
