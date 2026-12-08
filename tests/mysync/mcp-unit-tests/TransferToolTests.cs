using System.Text.Json;
using System.Text.Json.Nodes;
using MySync.Application.Shares.Clone;
using MySync.Application.Sync.Push;
using MySync.Application.Sync.Run;
using MySync.Domain.Shares;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>
/// The transfer tools (CLAUDE.md §10h): <c>share_folder</c> (init then sync), <c>sync_folder</c>, <c>clone_share</c>,
/// <c>pull</c> and <c>push</c>, their confirmations and their refusals.
/// </summary>
public sealed class TransferToolTests
{
    private static async Task<McpHarness> Connected(McpMachine machine, Func<McpConnectorOptions, McpConnectorOptions>? configure = null)
    {
        McpHarness mcp = machine.Connect(configure);
        await mcp.InitializeAsync();
        return mcp;
    }

    private static JsonObject Folder(McpMachine machine, params (string Name, JsonNode? Value)[] more)
    {
        JsonObject arguments = new() { ["folder"] = machine.Folder.RootPath };
        foreach ((string name, JsonNode? value) in more)
        {
            arguments[name] = value;
        }

        return arguments;
    }

    private static async Task<int> AliasCount(McpWorld world)
    {
        int count = 0;
        await foreach (SharedKernel.Result<AliasRecord> _ in world.Aliases.ListAsync(TestContext.Current.CancellationToken))
        {
            count++;
        }

        return count;
    }

    // share_folder

    [Fact]
    public async Task ShareFolder_InAFolderThatIsntAShare_Should_InitThenSync_AndGiveTheServerCommands()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.txt", "a").Write("docs/b.md", "bb");
        await using McpHarness mcp = await Connected(laptop);

        JsonElement shared = (await mcp.CallAsync("share_folder", Folder(laptop, ("name", "sql-scripts")))).ShouldSucceed();

        shared.GetProperty("created").GetBoolean().ShouldBeTrue();
        shared.GetProperty("name").GetString().ShouldBe("sql-scripts");
        shared.GetProperty("init").GetProperty("command").GetString().ShouldBe("init");
        shared.GetProperty("init").GetProperty("compression").GetString().ShouldBe("gzip");
        JsonElement sync = shared.GetProperty("sync");
        sync.GetProperty("command").GetString().ShouldBe("sync");
        sync.GetProperty("revision").GetInt64().ShouldBe(2);
        sync.GetProperty("uploaded").GetProperty("files").GetInt32().ShouldBe(2);
        shared.GetProperty("serverCommands").EnumerateArray().Select(line => line.GetString()).ShouldBe(["mysync pull sql-scripts", "mysync clone sql-scripts"]);
        shared.GetProperty("exitCode").GetInt32().ShouldBe(0);
        shared.GetProperty("shareId").GetString().ShouldBe((await laptop.State.LoadAsync(TestContext.Current.CancellationToken)).Value!.ShareId.ToString());
    }

    [Fact]
    public async Task ShareFolder_WithoutAName_Should_UseTheFoldersName_AndCompressFalseStoresFilesAsTheyAre()
    {
        McpMachine laptop = new McpWorld().DiskMachine("laptop").Write("a.txt", "a");
        await using McpHarness mcp = await Connected(laptop);

        JsonElement shared = (await mcp.CallAsync("share_folder", Folder(laptop, ("compress", false)))).ShouldSucceed();

        shared.GetProperty("name").GetString().ShouldBe(ShareName.SuggestFrom(Path.GetFileName(laptop.Folder.RootPath))!.Value);
        shared.GetProperty("init").GetProperty("compression").GetString().ShouldBe("none");
    }

    [Fact]
    public async Task ShareFolder_InAFolderThatIsAShare_Should_OnlySync()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.txt", "a");
        await laptop.CreateAsync("next-wave");
        laptop.Write("b.txt", "b");
        await using McpHarness mcp = await Connected(laptop);

        JsonElement shared = (await mcp.CallAsync("share_folder", Folder(laptop, ("name", "something-else")))).ShouldSucceed();

        shared.GetProperty("created").GetBoolean().ShouldBeFalse();
        shared.GetProperty("name").GetString().ShouldBe("next-wave");
        shared.GetProperty("init").ValueKind.ShouldBe(JsonValueKind.Null);
        shared.GetProperty("sync").GetProperty("uploaded").GetProperty("files").GetInt32().ShouldBe(1);
        shared.GetProperty("warnings").EnumerateArray().ShouldHaveSingleItem().GetString()!.ShouldContain("already is the share next-wave");
        (await AliasCount(world)).ShouldBe(1);
    }

    [Fact]
    public async Task ShareFolder_WithATakenName_Should_FailAsTaken()
    {
        McpWorld world = new();
        await world.Machine("other").Write("x.txt", "x").CreateAsync("next-wave");
        McpMachine laptop = world.DiskMachine("laptop").Write("a.txt", "a");
        await using McpHarness mcp = await Connected(laptop);

        (await mcp.CallAsync("share_folder", Folder(laptop, ("name", "next-wave")))).ShouldFail("Shares.NameTaken");

        (await laptop.State.LoadAsync(TestContext.Current.CancellationToken)).Value.ShouldBeNull();
    }

    [Fact]
    public async Task ShareFolder_WithRandomName_Should_MakeUpANewName_AndTryAgainWhenItIsTaken()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.txt", "a");
        string? taken = null;
        world.Aliases.BeforeCreate = async name =>
        {
            world.Aliases.BeforeCreate = null;
            taken = name.Value;
            (await world.Aliases.CreateAsync(new AliasRecord(name, ShareId.New(), world.Clock.UtcNow, "x@y"), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
        };
        await using McpHarness mcp = await Connected(laptop);

        JsonElement shared = (await mcp.CallAsync("share_folder", Folder(laptop, ("random_name", true)))).ShouldSucceed();

        string name = shared.GetProperty("name").GetString()!;
        string prefix = ShareName.SuggestFrom(Path.GetFileName(laptop.Folder.RootPath))!.Value;
        name.ShouldMatch($"^{prefix}-[0-9a-f]{{6}}$");
        taken.ShouldNotBeNull();
        name.ShouldNotBe(taken);
        (await mcp.CallAsync("share_folder", Folder(laptop, ("name", "a-name"), ("random_name", true)))).ShouldFail("Mcp.InvalidArgument");
    }

    [Fact]
    public async Task ShareFolder_OfALargeFolder_Should_AskForTheGoAhead_ThenUploadWithConfirmLarge()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.txt", "a").Write("b.txt", "b").Write("c.txt", "c");
        await using McpHarness mcp = await Connected(laptop, options => options with { LargeFileCount = 2 });

        JsonElement asked = (await mcp.CallAsync("share_folder", Folder(laptop, ("name", "big")))).ShouldSucceed();

        asked.GetProperty("confirmationRequired").GetBoolean().ShouldBeTrue();
        asked.GetProperty("check").GetString().ShouldBe("large-first-upload");
        asked.GetProperty("retryWith").GetString().ShouldBe("confirm_large");
        asked.GetProperty("files").GetInt32().ShouldBe(3);
        asked.GetProperty("changed").GetBoolean().ShouldBeFalse();
        asked.GetProperty("description").GetString()!.ShouldContain("Ask the person");
        (await AliasCount(world)).ShouldBe(0);

        JsonElement shared = (await mcp.CallAsync("share_folder", Folder(laptop, ("name", "big"), ("confirm_large", true)))).ShouldSucceed();

        shared.GetProperty("sync").GetProperty("uploaded").GetProperty("files").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task ShareFolder_DryRun_Should_ReportWhatWouldBeUploaded_ChangingNothing()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.txt", "a").Write("b.txt", "bb");
        await using McpHarness mcp = await Connected(laptop);

        JsonElement planned = (await mcp.CallAsync("share_folder", Folder(laptop, ("name", "next-wave"), ("dry_run", true)))).ShouldSucceed();

        planned.GetProperty("dryRun").GetBoolean().ShouldBeTrue();
        planned.GetProperty("created").GetBoolean().ShouldBeFalse();
        planned.GetProperty("name").GetString().ShouldBe("next-wave");
        planned.GetProperty("filesToUpload").GetInt32().ShouldBe(2);
        planned.GetProperty("bytesToUpload").GetInt64().ShouldBe(3);
        planned.GetProperty("sync").ValueKind.ShouldBe(JsonValueKind.Null);
        (await AliasCount(world)).ShouldBe(0);
        (await laptop.State.LoadAsync(TestContext.Current.CancellationToken)).Value.ShouldBeNull();
    }

    [Fact]
    public async Task ShareFolder_Should_RefuseAFolderOutsideTheAllowedOnes_AndAFile()
    {
        McpMachine laptop = new McpWorld().DiskMachine("laptop");
        await File.WriteAllTextAsync(Path.Combine(laptop.Folder.RootPath, "file.txt"), "x", TestContext.Current.CancellationToken);
        await using McpHarness mcp = await Connected(laptop);

        (await mcp.CallAsync("share_folder", new JsonObject { ["folder"] = McpWorld.NewFolder() })).ShouldFail("Mcp.PathNotAllowed");
        (await mcp.CallAsync("share_folder", new JsonObject { ["folder"] = Path.Combine(laptop.Folder.RootPath, "file.txt") })).ShouldFail("Local.NotAFolder");
        (await mcp.CallAsync("share_folder", new JsonObject { ["folder"] = Path.Combine(laptop.Folder.RootPath, "missing") })).ShouldFail("Local.NotFound");
    }

    // sync_folder

    [Fact]
    public async Task SyncFolder_Should_ReportAConflict_WithTheCommandsThatDecideIt_AndNotResolveIt()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("report's.txt", "base");
        ShareId id = await laptop.CreateAsync("next-wave");
        McpMachine other = world.Machine("ali@server");
        (await other.Send<CloneShareCommand, SyncReport>(new CloneShareCommand(ShareReference.For(id)))).IsSuccess.ShouldBeTrue();
        other.Write("report's.txt", "theirs");
        (await other.Send<RunSyncCommand, SyncReport>(new RunSyncCommand())).IsSuccess.ShouldBeTrue();
        laptop.Write("report's.txt", "mine");
        await using McpHarness mcp = await Connected(laptop);

        JsonElement synced = (await mcp.CallAsync("sync_folder", Folder(laptop))).ShouldSucceed();

        synced.GetProperty("exitCode").GetInt32().ShouldBe(3);
        synced.GetProperty("folder").GetString().ShouldBe(laptop.Folder.RootPath);
        synced.GetProperty("sync").GetProperty("conflicts").EnumerateArray().ShouldHaveSingleItem().GetProperty("path").GetString().ShouldBe("report's.txt");
        JsonElement commands = synced.GetProperty("conflictCommands").EnumerateArray().ShouldHaveSingleItem();
        commands.GetProperty("kind").GetString().ShouldBe("modify/modify");
        commands.GetProperty("keepLocal").GetString().ShouldBe("mysync resolve 'report'\\''s.txt' --keep local");
        commands.GetProperty("keepRemote").GetString().ShouldBe("mysync resolve 'report'\\''s.txt' --keep remote");
        commands.GetProperty("diff").GetString().ShouldBe("mysync diff 'report'\\''s.txt'");
        laptop.Folder.ReadText("report's.txt").ShouldBe("mine");
    }

    [Fact]
    public async Task SyncFolder_Should_StopAtTheMassDeleteCheck_ThenGoAheadWithAllowMassDelete()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop");
        for (int i = 0; i < 12; i++)
        {
            laptop.Write($"f{i}.txt", $"{i}");
        }

        ShareId id = await laptop.CreateAsync("next-wave");
        for (int i = 0; i < 11; i++)
        {
            laptop.Folder.Remove($"f{i}.txt");
        }

        await using McpHarness mcp = await Connected(laptop);

        JsonElement asked = (await mcp.CallAsync("sync_folder", Folder(laptop))).ShouldSucceed();

        asked.GetProperty("check").GetString().ShouldBe("mass-delete");
        asked.GetProperty("retryWith").GetString().ShouldBe("allow_mass_delete");
        (await world.Store.GetManifestAsync(id, TestContext.Current.CancellationToken)).Value!.Manifest.Entries.Count.ShouldBe(12);

        JsonElement synced = (await mcp.CallAsync("sync_folder", Folder(laptop, ("allow_mass_delete", true)))).ShouldSucceed();

        synced.GetProperty("sync").GetProperty("deletedRemotely").GetInt32().ShouldBe(11);
    }

    [Fact]
    public async Task SyncFolder_Should_RefuseAFolderThatIsntAShare_AndDryRunChangesNothing()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.txt", "a");
        await using McpHarness mcp = await Connected(laptop);

        (await mcp.CallAsync("sync_folder", Folder(laptop))).ShouldFail("Shares.NotAShare");

        ShareId id = await laptop.CreateAsync("next-wave");
        laptop.Write("b.txt", "b");
        JsonElement planned = (await mcp.CallAsync("sync_folder", Folder(laptop, ("dry_run", true)))).ShouldSucceed();

        planned.GetProperty("sync").GetProperty("dryRun").GetBoolean().ShouldBeTrue();
        planned.GetProperty("sync").GetProperty("plan").EnumerateArray().ShouldHaveSingleItem().GetProperty("path").GetString().ShouldBe("b.txt");
        (await world.Store.GetManifestAsync(id, TestContext.Current.CancellationToken)).Value!.Manifest.Revision.Value.ShouldBe(2);
    }

    // clone_share

    [Fact]
    public async Task CloneShare_Should_CloneIntoAnAllowedFolder_AndRefuseOneOutside()
    {
        McpWorld world = new();
        await world.Machine("other").Write("a.txt", "hello").CreateAsync("next-wave");
        McpMachine laptop = world.DiskMachine("laptop");
        await using McpHarness mcp = await Connected(laptop);
        string target = Path.Combine(laptop.Folder.RootPath, "next-wave");

        JsonElement cloned = (await mcp.CallAsync("clone_share", new JsonObject { ["share"] = "next-wave", ["folder"] = target })).ShouldSucceed();

        cloned.GetProperty("command").GetString().ShouldBe("clone");
        cloned.GetProperty("folder").GetString().ShouldBe(target);
        cloned.GetProperty("createdFolder").GetBoolean().ShouldBeTrue();
        world.Clones[target].Folder.ReadText("a.txt").ShouldBe("hello");
        (await mcp.CallAsync("clone_share", new JsonObject { ["share"] = "next-wave", ["folder"] = Path.Combine(McpWorld.NewFolder(), "x") })).ShouldFail("Mcp.PathNotAllowed");
        (await mcp.CallAsync("clone_share", new JsonObject { ["share"] = "next-wave", ["folder"] = target + "/../../escape" })).ShouldFail("Mcp.PathNotAllowed");
    }

    // pull

    [Fact]
    public async Task Pull_Should_DownloadIntoAnAllowedFolder_AndRefuseOneOutside()
    {
        McpWorld world = new();
        await world.Machine("other").Write("a.txt", "hello").Write("docs/b.md", "b").CreateAsync("next-wave");
        McpMachine laptop = world.DiskMachine("laptop");
        await using McpHarness mcp = await Connected(laptop);
        string to = Path.Combine(laptop.Folder.RootPath, "pulled");

        JsonElement pulled = (await mcp.CallAsync("pull", new JsonObject { ["share"] = "next-wave", ["to"] = to, ["paths"] = new JsonArray("docs") })).ShouldSucceed();

        pulled.GetProperty("command").GetString().ShouldBe("pull");
        pulled.GetProperty("destination").GetString().ShouldBe(to);
        laptop.PullFolders.Folder(to).ReadText("docs/b.md").ShouldBe("b");
        laptop.PullFolders.Folder(to).Exists("a.txt").ShouldBeFalse();
        (await mcp.CallAsync("pull", new JsonObject { ["share"] = "next-wave", ["to"] = McpWorld.NewFolder() })).ShouldFail("Mcp.PathNotAllowed");
    }

    [Fact]
    public async Task Pull_Should_StopAtALocalFileWithOtherContent_ThenReplaceItWithOverwrite()
    {
        McpWorld world = new();
        await world.Machine("other").Write("a.txt", "theirs").CreateAsync("next-wave");
        McpMachine laptop = world.DiskMachine("laptop");
        string to = Path.Combine(laptop.Folder.RootPath, "pulled");
        laptop.PullFolders.Folder(to).WriteFile("a.txt", "mine");
        await using McpHarness mcp = await Connected(laptop);

        JsonElement asked = (await mcp.CallAsync("pull", new JsonObject { ["share"] = "next-wave", ["to"] = to })).ShouldSucceed();

        asked.GetProperty("check").GetString().ShouldBe("overwrite");
        asked.GetProperty("retryWith").GetString().ShouldBe("overwrite");
        laptop.PullFolders.Folder(to).ReadText("a.txt").ShouldBe("mine");

        JsonElement pulled = (await mcp.CallAsync("pull", new JsonObject { ["share"] = "next-wave", ["to"] = to, ["overwrite"] = true })).ShouldSucceed();

        pulled.GetProperty("overwritten").GetInt32().ShouldBe(1);
        laptop.PullFolders.Folder(to).ReadText("a.txt").ShouldBe("theirs");
    }

    [Fact]
    public async Task PullLatest_Should_TakeEachHostsNewestPush_OrOnlyTheHostsGiven()
    {
        McpWorld world = new();
        await world.Machine("other").Write("readme.md", "r").CreateAsync("logs");
        foreach (string server in new[] { "svc@web01", "svc@web02" })
        {
            McpMachine machine = world.Machine(server);
            machine.Sources.WriteFile("/srv/app.log", server);
            (await machine.Send<PushCommand, PushReport>(new PushCommand(ShareReference.Parse("logs").Value, ["/srv/app.log"]))).IsSuccess.ShouldBeTrue();
        }

        McpMachine laptop = world.DiskMachine("laptop");
        await using McpHarness mcp = await Connected(laptop);
        string all = Path.Combine(laptop.Folder.RootPath, "all");
        string one = Path.Combine(laptop.Folder.RootPath, "one");

        JsonElement both = (await mcp.CallAsync("pull", new JsonObject { ["share"] = "logs", ["to"] = all, ["latest"] = true })).ShouldSucceed();
        JsonElement only = (await mcp.CallAsync("pull", new JsonObject { ["share"] = "logs", ["to"] = one, ["latest"] = true, ["hosts"] = new JsonArray("web02") })).ShouldSucceed();

        both.GetProperty("selected").GetArrayLength().ShouldBe(2);
        only.GetProperty("selected").EnumerateArray().ShouldHaveSingleItem().GetProperty("sharePath").GetString()!.ShouldStartWith("web02/");
        both.GetProperty("latest").GetBoolean().ShouldBeTrue();
    }

    // push

    [Fact]
    public async Task Push_IntoAnExistingShare_Should_GiveThePullCommand_AndNoDelete()
    {
        McpWorld world = new();
        await world.Machine("other").Write("readme.md", "r").CreateAsync("logs");
        McpMachine laptop = world.DiskMachine("laptop").Write("app/a.log", "a").Write("app/b.txt", "b");
        await using McpHarness mcp = await Connected(laptop);

        JsonElement pushed = (await mcp.CallAsync("push", new JsonObject
        {
            ["share"] = "logs",
            ["paths"] = new JsonArray(Path.Combine(laptop.Folder.RootPath, "app")),
            ["exclude"] = new JsonArray("*.txt"),
        })).ShouldSucceed();

        pushed.GetProperty("command").GetString().ShouldBe("push");
        pushed.GetProperty("created").GetBoolean().ShouldBeFalse();
        pushed.GetProperty("files").GetInt32().ShouldBe(1);
        pushed.GetProperty("filteredOut").GetProperty("excluded").GetInt32().ShouldBe(1);
        pushed.GetProperty("pullCommand").GetString()!.ShouldStartWith("mysync pull logs laptop/");
        pushed.GetProperty("deleteCommand").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Push_WithCreate_Should_MakeTheShare_OrJoinAnExistingOne()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.log", "a");
        await using McpHarness mcp = await Connected(laptop);
        JsonObject Push() => new() { ["share"] = "incident-logs", ["paths"] = new JsonArray(Path.Combine(laptop.Folder.RootPath, "a.log")), ["create"] = true };

        JsonElement first = (await mcp.CallAsync("push", Push())).ShouldSucceed();
        world.Clock.Advance(TimeSpan.FromSeconds(1));
        JsonElement second = (await mcp.CallAsync("push", Push())).ShouldSucceed();

        first.GetProperty("created").GetBoolean().ShouldBeTrue();
        first.GetProperty("deleteCommand").GetString().ShouldBe("mysync delete incident-logs --yes");
        second.GetProperty("created").GetBoolean().ShouldBeFalse();
        second.GetProperty("shareId").GetString().ShouldBe(first.GetProperty("shareId").GetString());
    }

    [Fact]
    public async Task Push_WithNewShare_Should_MakeANewShare_OrFailOnATakenName_UploadingNothing()
    {
        McpWorld world = new();
        await world.Machine("other").Write("readme.md", "r").CreateAsync("logs");
        McpMachine laptop = world.DiskMachine("laptop").Write("a.log", "a");
        await using McpHarness mcp = await Connected(laptop);
        string file = Path.Combine(laptop.Folder.RootPath, "a.log");
        int uploads = world.Store.ObjectUploads;

        ToolResult taken = await mcp.CallAsync("push", new JsonObject { ["share"] = "logs", ["paths"] = new JsonArray(file), ["new_share"] = true });

        taken.ShouldFail("Shares.NameTaken");
        world.Store.ObjectUploads.ShouldBe(uploads);

        JsonElement made = (await mcp.CallAsync("push", new JsonObject { ["share"] = "fresh-logs", ["paths"] = new JsonArray(file), ["new_share"] = true })).ShouldSucceed();

        made.GetProperty("created").GetBoolean().ShouldBeTrue();
        made.GetProperty("shareName").GetString().ShouldBe("fresh-logs");
    }

    [Fact]
    public async Task Push_WithNewShareAndNoName_Should_MakeUpOne_AndTryAgainAfterLosingTheClaim()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("app/a.log", "a");
        string? lost = null;
        world.Aliases.BeforeCreate = async name =>
        {
            world.Aliases.BeforeCreate = null;
            lost = name.Value;
            (await world.Aliases.CreateAsync(new AliasRecord(name, ShareId.New(), world.Clock.UtcNow, "x@y"), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
        };
        Directory.CreateDirectory(Path.Combine(laptop.Folder.RootPath, "app"));
        await File.WriteAllTextAsync(Path.Combine(laptop.Folder.RootPath, "app", "a.log"), "a", TestContext.Current.CancellationToken); // a file: named after its folder
        await using McpHarness mcp = await Connected(laptop);

        JsonElement made = (await mcp.CallAsync("push", new JsonObject { ["paths"] = new JsonArray(Path.Combine(laptop.Folder.RootPath, "app", "a.log")), ["new_share"] = true })).ShouldSucceed();

        string name = made.GetProperty("shareName").GetString()!;
        name.ShouldMatch("^app-[0-9a-f]{6}$");
        lost.ShouldNotBeNull();
        lost.ShouldNotBe(name);
        made.GetProperty("created").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Push_WithNewShareAndAName_LosingTheClaim_Should_FailAsTaken()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.log", "a");
        world.Aliases.BeforeCreate = async name =>
        {
            world.Aliases.BeforeCreate = null;
            (await world.Aliases.CreateAsync(new AliasRecord(name, ShareId.New(), world.Clock.UtcNow, "x@y"), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
        };
        await using McpHarness mcp = await Connected(laptop);

        (await mcp.CallAsync("push", new JsonObject { ["share"] = "raced", ["paths"] = new JsonArray(Path.Combine(laptop.Folder.RootPath, "a.log")), ["new_share"] = true }))
            .ShouldFail("Shares.NameTaken");

        world.Store.ObjectUploads.ShouldBe(0);
    }

    [Fact]
    public async Task Push_Should_NeedPathsAndAShare_InsideTheAllowedFolders()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.log", "a");
        await using McpHarness mcp = await Connected(laptop);

        (await mcp.CallAsync("push", new JsonObject { ["share"] = "logs", ["paths"] = new JsonArray() })).ShouldFail("Mcp.InvalidArgument");
        (await mcp.CallAsync("push", new JsonObject { ["paths"] = new JsonArray(Path.Combine(laptop.Folder.RootPath, "a.log")) })).ShouldFail("Mcp.InvalidArgument");
        (await mcp.CallAsync("push", new JsonObject { ["share"] = "logs", ["paths"] = new JsonArray(Path.Combine(McpWorld.NewFolder(), "x")) })).ShouldFail("Mcp.PathNotAllowed");
        (await mcp.CallAsync("push", new JsonObject { ["share"] = "logs", ["paths"] = new JsonArray(Path.Combine(laptop.Folder.RootPath, ".mysynctool")) })).ShouldFail("Mcp.OwnFile");
    }

    [Fact]
    public async Task Push_DryRun_Should_UploadNothing()
    {
        McpWorld world = new();
        await world.Machine("other").Write("readme.md", "r").CreateAsync("logs");
        McpMachine laptop = world.DiskMachine("laptop").Write("a.log", "a");
        await using McpHarness mcp = await Connected(laptop);
        int uploads = world.Store.ObjectUploads;

        JsonElement planned = (await mcp.CallAsync("push", new JsonObject { ["share"] = "logs", ["paths"] = new JsonArray(Path.Combine(laptop.Folder.RootPath, "a.log")), ["dry_run"] = true })).ShouldSucceed();

        planned.GetProperty("dryRun").GetBoolean().ShouldBeTrue();
        planned.GetProperty("committed").GetBoolean().ShouldBeFalse();
        world.Store.ObjectUploads.ShouldBe(uploads);
    }
}
