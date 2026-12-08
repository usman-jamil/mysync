using System.Text.Json;
using System.Text.Json.Nodes;
using MySync.Application.KeyValues.Set;
using MySync.Application.Notes.Add;
using MySync.Domain.Shares;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary><c>share_info</c>, <c>list_share_files</c>, <c>list_pushes</c>, the notes and key/value reads, and the job reads.</summary>
public sealed class ShareBrowseToolTests
{
    private readonly McpWorld _world = new();

    [Fact]
    public async Task ShareInfo_Should_BeInfosJson_WithNoCredential()
    {
        McpMachine laptop = _world.Machine("laptop").Write("a.txt", "abc").Write("b/c.txt", "de");
        ShareId id = await laptop.CreateAsync("next-wave");
        await using McpHarness mcp = await ConnectAsync(laptop);

        JsonElement info = (await mcp.CallAsync("share_info", new JsonObject { ["share"] = "next-wave" })).ShouldSucceed();

        info.GetProperty("shareId").GetString().ShouldBe(id.ToString());
        info.GetProperty("names").EnumerateArray().Select(name => name.GetString()).ShouldBe(["next-wave"]);
        info.GetProperty("fileCount").GetInt32().ShouldBe(2);
        info.GetProperty("exitCode").GetInt32().ShouldBe(0);
        (await mcp.CallAsync("share_info", new JsonObject { ["share"] = id.ToString() })).ShouldSucceed();
    }

    [Fact]
    public async Task ShareInfo_Should_FailForAnUnknownOrInvalidShare()
    {
        await using McpHarness mcp = await ConnectAsync(_world.Machine("laptop"));

        (await mcp.CallAsync("share_info", new JsonObject { ["share"] = "nobody-here" })).ShouldFail("Shares.NameNotFound");
        (await mcp.CallAsync("share_info", new JsonObject { ["share"] = "Not A Name!" })).ShouldFail("Shares.InvalidReference");
        (await mcp.CallAsync("share_info", [])).ShouldFail("Mcp.InvalidArgument");
        (await mcp.CallAsync("share_info", new JsonObject { ["share"] = 42 })).ShouldFail("Mcp.InvalidArgument");
    }

    [Fact]
    public async Task ListShareFiles_Should_GiveTheTopLevel_WithFoldersRolledUp()
    {
        McpMachine laptop = _world.Machine("laptop")
            .Write("readme.md", "12345")
            .Write("logs/a.log", "aa")
            .Write("logs/old/b.log", "bbb");
        await laptop.CreateAsync("next-wave");
        await using McpHarness mcp = await ConnectAsync(laptop);

        JsonElement listed = (await mcp.CallAsync("list_share_files", new JsonObject { ["share"] = "next-wave" })).ShouldSucceed();

        listed.GetProperty("path").GetString().ShouldBe("");
        listed.GetProperty("total").GetInt32().ShouldBe(2);
        listed.GetProperty("nextCursor").ValueKind.ShouldBe(JsonValueKind.Null);
        JsonElement[] items = [.. listed.GetProperty("items").EnumerateArray()];
        items.Select(item => item.GetProperty("name").GetString()).ShouldBe(["logs", "readme.md"]);
        items[0].GetProperty("kind").GetString().ShouldBe("folder");
        items[0].GetProperty("files").GetInt32().ShouldBe(2);
        items[0].GetProperty("bytes").GetInt64().ShouldBe(5);
        items[1].GetProperty("kind").GetString().ShouldBe("file");
        items[1].GetProperty("files").ValueKind.ShouldBe(JsonValueKind.Null);
        items[1].GetProperty("bytes").GetInt64().ShouldBe(5);
        items[1].GetProperty("modifiedUtc").GetString().ShouldEndWith("Z");

        JsonElement logs = (await mcp.CallAsync("list_share_files", new JsonObject { ["share"] = "next-wave", ["path"] = "./logs/" })).ShouldSucceed();
        logs.GetProperty("path").GetString().ShouldBe("logs");
        logs.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("path").GetString()).ShouldBe(["logs/a.log", "logs/old"]);
    }

    [Fact]
    public async Task ListShareFiles_Should_RefuseAFileOrAMissingFolder()
    {
        McpMachine laptop = _world.Machine("laptop").Write("readme.md", "x").Write("logs/a.log", "a");
        await laptop.CreateAsync("next-wave");
        await using McpHarness mcp = await ConnectAsync(laptop);

        (await mcp.CallAsync("list_share_files", new JsonObject { ["share"] = "next-wave", ["path"] = "readme.md" })).ShouldFail("Browse.NotAFolder");
        (await mcp.CallAsync("list_share_files", new JsonObject { ["share"] = "next-wave", ["path"] = "log" })).ShouldFail("Browse.PathNotFound");
        (await mcp.CallAsync("list_share_files", new JsonObject { ["share"] = "next-wave", ["path"] = "../x" })).ShouldFail("Paths.RelativeSegment");
    }

    [Fact]
    public async Task ListShareFiles_Should_Page_WithACursor()
    {
        McpMachine laptop = _world.Machine("laptop");
        for (int index = 0; index < 7; index++)
        {
            laptop.Write($"f{index}.txt", "x");
        }

        await laptop.CreateAsync("next-wave");
        await using McpHarness mcp = await ConnectAsync(laptop);

        List<string> names = [];
        string? cursor = null;
        int pages = 0;
        do
        {
            JsonObject arguments = new() { ["share"] = "next-wave", ["limit"] = 3 };
            if (cursor is not null)
            {
                arguments["cursor"] = cursor;
            }

            JsonElement page = (await mcp.CallAsync("list_share_files", arguments)).ShouldSucceed();
            page.GetProperty("total").GetInt32().ShouldBe(7);
            names.AddRange(page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("name").GetString()!));
            cursor = page.GetProperty("nextCursor").GetString();
            pages++;
        }
        while (cursor is not null);

        pages.ShouldBe(3);
        names.ShouldBe([.. Enumerable.Range(0, 7).Select(index => $"f{index}.txt")]);
        (await mcp.CallAsync("list_share_files", new JsonObject { ["share"] = "next-wave", ["cursor"] = "!!" })).ShouldFail("Mcp.InvalidArgument");
        (await mcp.CallAsync("list_share_files", new JsonObject { ["share"] = "next-wave", ["limit"] = 501 })).ShouldFail("Mcp.InvalidArgument");
        (await mcp.CallAsync("list_share_files", new JsonObject { ["share"] = "next-wave", ["limit"] = 0 })).ShouldFail("Mcp.InvalidArgument");
    }

    [Fact]
    public async Task ListPushes_Should_GiveThePushFolders_NewestFirst()
    {
        McpMachine laptop = _world.Machine("laptop")
            .Write("web01/20261121-051207Z/a.log", "aaa")
            .Write("web01/20261121-051207Z/b.log", "b")
            .Write("web01/20261122-051207Z/a.log", "aaaa")
            .Write("web01/20261122-051207Z-2/a.log", "a")
            .Write("db01/20261120-000000Z/x.log", "x")
            .Write("docs/readme.md", "not a push");
        await laptop.CreateAsync("next-wave");
        await using McpHarness mcp = await ConnectAsync(laptop);

        JsonElement listed = (await mcp.CallAsync("list_pushes", new JsonObject { ["share"] = "next-wave" })).ShouldSucceed();

        JsonElement[] pushes = [.. listed.GetProperty("pushes").EnumerateArray()];
        pushes.Select(push => push.GetProperty("path").GetString()).ShouldBe(
            ["web01/20261122-051207Z-2", "web01/20261122-051207Z", "web01/20261121-051207Z", "db01/20261120-000000Z"]);
        pushes[2].GetProperty("host").GetString().ShouldBe("web01");
        pushes[2].GetProperty("startedUtc").GetString().ShouldBe("2026-11-21T05:12:07Z");
        pushes[2].GetProperty("files").GetInt32().ShouldBe(2);
        pushes[2].GetProperty("bytes").GetInt64().ShouldBe(4);
        listed.GetProperty("total").GetInt32().ShouldBe(4);
        listed.GetProperty("more").GetBoolean().ShouldBeFalse();

        JsonElement db = (await mcp.CallAsync("list_pushes", new JsonObject { ["share"] = "next-wave", ["host"] = "DB01" })).ShouldSucceed();
        db.GetProperty("pushes").GetArrayLength().ShouldBe(1);

        JsonElement one = (await mcp.CallAsync("list_pushes", new JsonObject { ["share"] = "next-wave", ["limit"] = 1 })).ShouldSucceed();
        one.GetProperty("pushes").GetArrayLength().ShouldBe(1);
        one.GetProperty("more").GetBoolean().ShouldBeTrue();

        JsonElement none = (await mcp.CallAsync("list_pushes", new JsonObject { ["share"] = "next-wave", ["host"] = "nobody" })).ShouldSucceed();
        none.GetProperty("pushes").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task NotesList_Should_GiveTheNewestFirst_UpToTheLimit()
    {
        McpMachine laptop = _world.Machine("laptop").Write("a.txt", "a");
        await laptop.CreateAsync("next-wave");
        ShareReference share = ShareReference.Parse("next-wave").Value;
        foreach (string text in new[] { "first", "second", "third" })
        {
            (await laptop.Send<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(share, text))).IsSuccess.ShouldBeTrue();
            _world.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        await using McpHarness mcp = await ConnectAsync(laptop);

        JsonElement listed = (await mcp.CallAsync("notes_list", new JsonObject { ["share"] = "next-wave", ["limit"] = 2 })).ShouldSucceed();
        listed.GetProperty("total").GetInt32().ShouldBe(3);
        JsonElement[] notes = [.. listed.GetProperty("notes").EnumerateArray()];
        notes.Select(note => note.GetProperty("text").GetString()).ShouldBe(["third", "second"]);

        string shortId = notes[0].GetProperty("shortId").GetString()!;
        JsonElement shown = (await mcp.CallAsync("notes_show", new JsonObject { ["share"] = "next-wave", ["id"] = shortId[..4] })).ShouldSucceed();
        shown.GetProperty("text").GetString().ShouldBe("third");

        (await mcp.CallAsync("notes_show", new JsonObject { ["share"] = "next-wave", ["id"] = "ffffffff" })).ShouldFail("Notes.NotFound");
        (await mcp.CallAsync("notes_list", new JsonObject { ["share"] = "next-wave", ["limit"] = 101 })).ShouldFail("Mcp.InvalidArgument");
    }

    [Fact]
    public async Task KvList_Should_NeverReadAValue()
    {
        McpMachine laptop = _world.Machine("laptop").Write("a.txt", "a");
        await laptop.CreateAsync("next-wave");
        await laptop.Send<SetKvCommand, SetKvResponse>(new SetKvCommand(ShareReference.Parse("next-wave").Value, "DB_PASSWORD", McpHarness.Secret));
        _world.KeyValues.Operations.Clear();
        await using McpHarness mcp = await ConnectAsync(laptop);

        ToolResult result = await mcp.CallAsync("kv_list", new JsonObject { ["share"] = "next-wave" });

        JsonElement keys = result.ShouldSucceed().GetProperty("keys");
        keys.EnumerateArray().Select(key => key.GetProperty("key").GetString()).ShouldBe(["DB_PASSWORD"]);
        keys[0].GetProperty("size").GetInt64().ShouldBeGreaterThan(0);
        result.Text.ShouldNotContain(McpHarness.Secret);
        _world.KeyValues.Gets.ShouldBe(0);
    }

    [Fact]
    public async Task KvGet_Should_BeOff_UnlessAllowed_NamingTheCommand()
    {
        McpMachine laptop = _world.Machine("laptop").Write("a.txt", "a");
        await laptop.CreateAsync("next-wave");
        await laptop.Send<SetKvCommand, SetKvResponse>(new SetKvCommand(ShareReference.Parse("next-wave").Value, "DB_PASSWORD", McpHarness.Secret));
        _world.KeyValues.Operations.Clear();

        await using (McpHarness off = await ConnectAsync(laptop))
        {
            ToolResult refused = await off.CallAsync("kv_get", new JsonObject { ["share"] = "next-wave", ["key"] = "DB_PASSWORD" });
            refused.ShouldFail("Mcp.SecretValuesOff");
            refused.Text.ShouldContain("mysync kv get DB_PASSWORD --share next-wave");
            refused.Text.ShouldNotContain(McpHarness.Secret);
            _world.KeyValues.Gets.ShouldBe(0);

            // A value typed where the key goes is never repeated.
            ToolResult invalid = await off.CallAsync("kv_get", new JsonObject { ["share"] = "next-wave", ["key"] = "pa ss/" + McpHarness.Secret });
            invalid.ShouldFail("Kv.InvalidKey").Text.ShouldNotContain(McpHarness.Secret);
        }

        await using McpHarness on = laptop.Connect(options => options with { AllowSecretValues = true });
        await on.InitializeAsync();
        JsonElement value = (await on.CallAsync("kv_get", new JsonObject { ["share"] = "next-wave", ["key"] = "DB_PASSWORD" })).ShouldSucceed();
        value.GetProperty("value").GetString().ShouldBe(McpHarness.Secret);
        (await on.CallAsync("kv_get", new JsonObject { ["share"] = "next-wave", ["key"] = "MISSING" })).ShouldFail("Kv.NotFound");
    }

    [Fact]
    public async Task FolderStatus_Should_BeStatusesJson_ForAShareFolder()
    {
        McpMachine laptop = _world.DiskMachine("laptop").Write("a.txt", "a");
        await laptop.CreateAsync("next-wave");
        laptop.Write("new.txt", "new");
        await using McpHarness mcp = await ConnectAsync(laptop);

        JsonElement status = (await mcp.CallAsync("folder_status", new JsonObject { ["folder"] = laptop.Folder.RootPath })).ShouldSucceed();

        status.GetProperty("command").GetString().ShouldBe("status");
        status.GetProperty("dryRun").GetBoolean().ShouldBeTrue();
        status.GetProperty("plan").EnumerateArray().Select(step => step.GetProperty("path").GetString()).ShouldContain("new.txt");
    }

    [Fact]
    public async Task FolderStatus_Should_SayWhenTheFolderIsntAShare()
    {
        McpMachine laptop = _world.DiskMachine("laptop");
        string other = Path.Combine(laptop.Folder.RootPath, "elsewhere");
        Directory.CreateDirectory(other);
        await File.WriteAllTextAsync(Path.Combine(laptop.Folder.RootPath, "f.txt"), "x", TestContext.Current.CancellationToken);
        await using McpHarness mcp = await ConnectAsync(laptop);

        (await mcp.CallAsync("folder_status", new JsonObject { ["folder"] = other })).ShouldFail("Shares.NotAShare");
        (await mcp.CallAsync("folder_status", new JsonObject { ["folder"] = Path.Combine(laptop.Folder.RootPath, "f.txt") })).ShouldFail("Local.NotAFolder");
        (await mcp.CallAsync("folder_status", new JsonObject { ["folder"] = Path.Combine(laptop.Folder.RootPath, "nope") })).ShouldFail("Local.NotFound");
    }

    [Fact]
    public async Task TheJobReads_Should_WorkWithNoJobs()
    {
        await using McpHarness mcp = await ConnectAsync(_world.Machine("laptop"));

        (await mcp.CallAsync("list_jobs")).ShouldSucceed().GetProperty("jobs").GetArrayLength().ShouldBe(0);
        (await mcp.CallAsync("job_status", new JsonObject { ["job"] = "j1" })).ShouldFail("Mcp.JobNotFound");
        (await mcp.CallAsync("job_status", new JsonObject { ["job"] = "j1", ["wait_seconds"] = 31 })).ShouldFail("Mcp.InvalidArgument");
    }

    private static async Task<McpHarness> ConnectAsync(McpMachine machine)
    {
        McpHarness mcp = machine.Connect();
        await mcp.InitializeAsync();
        return mcp;
    }
}
