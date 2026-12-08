using System.Text.Json;
using System.Text.Json.Nodes;
using MySync.Domain.Shares;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>
/// The changing tools beside the files (CLAUDE.md §10h): <c>notes_add</c>, <c>notes_delete</c>, <c>kv_set</c>,
/// <c>kv_delete</c> and <c>delete_share</c> with its typed-twice name.
/// </summary>
public sealed class ChangeToolTests
{
    private const string Value = "pl41n-v4lue-n0t-redacted";

    private static async Task<(McpWorld World, McpMachine Laptop, ShareId Id, McpHarness Mcp)> Shared()
    {
        McpWorld world = new();
        McpMachine laptop = world.Machine("laptop").Write("a.txt", "a");
        ShareId id = await laptop.CreateAsync("next-wave");
        McpHarness mcp = laptop.Connect();
        await mcp.InitializeAsync();
        return (world, laptop, id, mcp);
    }

    [Fact]
    public async Task NotesAdd_Then_NotesDelete_Should_AddAndRemoveTheNote()
    {
        (McpWorld world, _, ShareId id, McpHarness mcp) = await Shared();
        await using McpHarness connection = mcp;

        JsonElement added = (await mcp.CallAsync("notes_add", new JsonObject { ["share"] = "next-wave", ["text"] = "Deployed build 412." })).ShouldSucceed();
        added.GetProperty("shareId").GetString().ShouldBe(id.ToString());
        added.GetProperty("shareName").GetString().ShouldBe("next-wave");
        string shortId = added.GetProperty("shortId").GetString()!;
        world.Notes.BlobNames.Count.ShouldBe(1);

        JsonElement deleted = (await mcp.CallAsync("notes_delete", new JsonObject { ["share"] = "next-wave", ["id"] = shortId })).ShouldSucceed();
        deleted.GetProperty("shortId").GetString().ShouldBe(shortId);
        world.Notes.BlobNames.ShouldBeEmpty();
    }

    [Fact]
    public async Task NotesAdd_Should_NeedAShare_AndRefuseEmptyText()
    {
        (McpWorld world, _, _, McpHarness mcp) = await Shared();
        await using McpHarness connection = mcp;

        (await mcp.CallAsync("notes_add", new JsonObject { ["text"] = "here" })).ShouldFail("Mcp.InvalidArgument");
        (await mcp.CallAsync("notes_add", new JsonObject { ["share"] = "next-wave", ["text"] = "  \n " })).ShouldFail("Notes.Empty");
        world.Notes.BlobNames.ShouldBeEmpty();
    }

    [Fact]
    public async Task NotesDelete_OfAnUnknownNote_Should_SayNotFound()
    {
        (_, _, _, McpHarness mcp) = await Shared();
        await using McpHarness connection = mcp;

        (await mcp.CallAsync("notes_delete", new JsonObject { ["share"] = "next-wave", ["id"] = "abcd" })).ShouldFail("Notes.NotFound").ExitCode.ShouldBe(8);
    }

    [Fact]
    public async Task KvSet_Should_StoreTheValue_AndNeverReturnOrLogIt()
    {
        (McpWorld world, _, ShareId id, McpHarness mcp) = await Shared();
        await using McpHarness connection = mcp;

        ToolResult set = await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "DB_PASSWORD", ["value"] = Value });
        JsonElement first = set.ShouldSucceed();
        first.GetProperty("key").GetString().ShouldBe("DB_PASSWORD");
        first.GetProperty("replaced").GetBoolean().ShouldBeFalse();
        set.Raw.GetRawText().ShouldNotContain(Value);

        JsonElement again = (await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "DB_PASSWORD", ["value"] = Value + "2" })).ShouldSucceed();
        again.GetProperty("replaced").GetBoolean().ShouldBeTrue();

        (await world.KeyValues.GetAsync(id, Domain.KeyValues.KvKey.Create("DB_PASSWORD").Value, TestContext.Current.CancellationToken)).Value!.Value.ShouldBe(Value + "2");
        mcp.Lines.ShouldAllBe(line => !line.Contains(Value, StringComparison.Ordinal));
        world.Logs.Lines.ShouldAllBe(line => !line.Contains(Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task KvSet_Should_CheckTheKeyFirst_WithoutRepeatingIt_AndAcceptAnEmptyValue_ButNotAMissingOne()
    {
        (McpWorld world, _, _, McpHarness mcp) = await Shared();
        await using McpHarness connection = mcp;

        ToolResult badKey = await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "bad key " + Value });
        badKey.ShouldFail("Kv.InvalidKey");
        badKey.Text.ShouldNotContain(Value);

        (await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "EMPTY" })).ShouldFail("Mcp.InvalidArgument");
        (await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "EMPTY", ["value"] = "" })).ShouldSucceed();
        world.KeyValues.BlobNames.Count.ShouldBe(1);
    }

    [Fact]
    public async Task KvSet_OfAKeyDifferingOnlyByCase_Should_BeRefused()
    {
        (_, _, _, McpHarness mcp) = await Shared();
        await using McpHarness connection = mcp;

        (await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "Token", ["value"] = "a" })).ShouldSucceed();
        (await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "TOKEN", ["value"] = "b" })).ShouldFail("Kv.CaseCollision");
    }

    [Fact]
    public async Task KvDelete_Should_RemoveTheKey_AndAMissingOneIsNotFound()
    {
        (McpWorld world, _, _, McpHarness mcp) = await Shared();
        await using McpHarness connection = mcp;
        (await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "API_KEY", ["value"] = Value })).ShouldSucceed();

        JsonElement deleted = (await mcp.CallAsync("kv_delete", new JsonObject { ["share"] = "next-wave", ["key"] = "API_KEY" })).ShouldSucceed();
        deleted.GetProperty("key").GetString().ShouldBe("API_KEY");
        world.KeyValues.BlobNames.ShouldBeEmpty();

        (await mcp.CallAsync("kv_delete", new JsonObject { ["share"] = "next-wave", ["key"] = "API_KEY" })).ShouldFail("Kv.NotFound").ExitCode.ShouldBe(8);
    }

    [Fact]
    public async Task DeleteShare_ByID_Should_BeRefused()
    {
        (McpWorld world, _, ShareId id, McpHarness mcp) = await Shared();
        await using McpHarness connection = mcp;

        (await mcp.CallAsync("delete_share", new JsonObject { ["name"] = id.ToString(), ["confirm_name"] = id.ToString() })).ShouldFail("Mcp.DeleteNeedsName");
        (await world.Store.GetManifestAsync(id, TestContext.Current.CancellationToken)).Value!.Manifest.IsDeleted.ShouldBeFalse();
    }

    [Theory]
    [InlineData("next-wav")]
    [InlineData("NEXT-WAVE")]
    [InlineData(" next-wave")]
    public async Task DeleteShare_WithDifferingNames_Should_BeRefused_AndChangeNothing(string confirm)
    {
        (McpWorld world, _, ShareId id, McpHarness mcp) = await Shared();
        await using McpHarness connection = mcp;

        (await mcp.CallAsync("delete_share", new JsonObject { ["name"] = "next-wave", ["confirm_name"] = confirm })).ShouldFail("Mcp.ConfirmNameMismatch").ExitCode.ShouldBe(2);
        (await mcp.CallAsync("delete_share", new JsonObject { ["name"] = "next-wave" })).ShouldFail("Mcp.InvalidArgument");
        (await world.Store.GetManifestAsync(id, TestContext.Current.CancellationToken)).Value!.Manifest.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task DeleteShare_WithTheNameTwice_Should_DeleteTheShare_FreeItsName_AndRemoveNotesAndKeys()
    {
        (McpWorld world, McpMachine laptop, ShareId id, McpHarness mcp) = await Shared();
        await using McpHarness connection = mcp;
        (await mcp.CallAsync("notes_add", new JsonObject { ["share"] = "next-wave", ["text"] = "bye" })).ShouldSucceed();
        (await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "K", ["value"] = "v" })).ShouldSucceed();

        JsonElement deleted = (await mcp.CallAsync("delete_share", new JsonObject { ["name"] = "next-wave", ["confirm_name"] = "next-wave" })).ShouldSucceed();

        deleted.GetProperty("shareId").GetString().ShouldBe(id.ToString());
        deleted.GetProperty("namesFreed").EnumerateArray().Select(name => name.GetString()).ShouldBe(["next-wave"]);
        deleted.GetProperty("notesRemoved").GetInt32().ShouldBe(1);
        deleted.GetProperty("keysRemoved").GetInt32().ShouldBe(1);
        (await world.Store.GetManifestAsync(id, TestContext.Current.CancellationToken)).Value!.Manifest.IsDeleted.ShouldBeTrue();
        (await world.Aliases.GetAsync(ShareName.Create("next-wave").Value, TestContext.Current.CancellationToken)).Value.ShouldBeNull();
        laptop.Folder.Exists("a.txt").ShouldBeTrue();

        JsonElement again = (await mcp.CallAsync("share_info", new JsonObject { ["share"] = id.ToString() })).ShouldFail("Shares.Deleted").Structured;
        again.GetProperty("exitCode").GetInt32().ShouldBe(8);
    }

    [Fact]
    public async Task DeleteShare_Should_BeAbsent_WithNoDeleteAndReadOnly()
    {
        McpWorld world = new();
        McpMachine laptop = world.Machine("laptop").Write("a.txt", "a");
        await laptop.CreateAsync("next-wave");

        await DeleteShareShouldBeAbsent(laptop, options => options with { NoDelete = true });
        await DeleteShareShouldBeAbsent(laptop, options => options with { ReadOnly = true });
    }

    private static async Task DeleteShareShouldBeAbsent(McpMachine laptop, Func<McpConnectorOptions, McpConnectorOptions> mode)
    {
        await using McpHarness mcp = laptop.Connect(mode);
        await mcp.InitializeAsync();
        (await mcp.ToolNamesAsync()).ShouldNotContain("delete_share");
        (await mcp.CallAsync("delete_share", new JsonObject { ["name"] = "next-wave", ["confirm_name"] = "next-wave" })).ShouldFail("Mcp.UnknownTool");
    }
}
