using System.Text.Json.Nodes;
using MySync.Mcp.Tools;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>
/// A key's value never leaves through any tool but <c>kv_get</c> (CLAUDE.md §10f, §10h): a recognisable value
/// (not one the test redaction masks) is set, every other tool is called, successes and failures, with
/// every log level captured, and the value is in none of the connector's output and no log line. (A tool may
/// repeat what was typed into its own argument, an ID say; the value is never typed into one here.)
/// </summary>
public sealed class LeakTests
{
    private const string Value = "le4k-canary-7f3e91-v4lue";

    /// <summary>Arguments that run each tool as far as it goes here; the value is offered where a tool takes text.</summary>
    private static readonly Dictionary<string, Func<JsonObject>> Arguments = new(StringComparer.Ordinal)
    {
        ["list_shares"] = () => [],
        ["share_info"] = () => new JsonObject { ["share"] = "next-wave" },
        ["list_share_files"] = () => new JsonObject { ["share"] = "next-wave" },
        ["list_pushes"] = () => new JsonObject { ["share"] = "next-wave" },
        ["folder_status"] = () => new JsonObject { ["folder"] = "." },
        ["notes_list"] = () => new JsonObject { ["share"] = "next-wave" },
        ["notes_show"] = () => new JsonObject { ["share"] = "next-wave", ["id"] = "abcd" },
        ["kv_list"] = () => new JsonObject { ["share"] = "next-wave" },
        ["list_local_folder"] = () => new JsonObject { ["folder"] = "." },
        ["read_local_text"] = () => new JsonObject { ["file"] = "notes.txt" },
        ["search_local_text"] = () => new JsonObject { ["path"] = ".", ["pattern"] = "hello" },
        ["job_status"] = () => new JsonObject { ["job"] = "j1" },
        ["list_jobs"] = () => [],
        ["share_folder"] = () => new JsonObject { ["folder"] = "." },
        ["sync_folder"] = () => new JsonObject { ["folder"] = "." },
        ["clone_share"] = () => new JsonObject { ["share"] = "next-wave", ["folder"] = "elsewhere" },
        ["pull"] = () => new JsonObject { ["share"] = "next-wave", ["to"] = "pulled" },
        ["push"] = () => new JsonObject { ["share"] = "next-wave", ["paths"] = new JsonArray("notes.txt") },
        ["notes_add"] = () => new JsonObject { ["share"] = "next-wave", ["text"] = "hello" },
        ["notes_delete"] = () => new JsonObject { ["share"] = "next-wave", ["id"] = "abcd" },
        ["kv_set"] = () => new JsonObject { ["share"] = "next-wave", ["key"] = "bad key " + Value, ["value"] = Value },
        ["kv_delete"] = () => new JsonObject { ["share"] = "next-wave", ["key"] = Value + "!" },
        ["cancel_job"] = () => new JsonObject { ["job"] = "j1" },
        ["delete_share"] = () => new JsonObject { ["name"] = "next-wave", ["confirm_name"] = "next-wave" },
    };

    /// <summary>The one tool whose purpose is to return the value.</summary>
    private const string Reader = "kv_get";

    [Fact]
    public void EveryToolButTheReader_Should_HaveArgumentsHere() =>
        ToolCatalog.All.Select(tool => tool.Name).Where(name => name != Reader).Order(StringComparer.Ordinal)
            .ShouldBe(Arguments.Keys.Order(StringComparer.Ordinal));

    [Fact]
    public async Task AValue_Should_AppearInNoOutputOrLog_ButKvGets()
    {
        McpWorld world = new();
        McpMachine laptop = world.Machine("laptop").Write("notes.txt", "hello");
        await laptop.CreateAsync("next-wave");
        await using McpHarness mcp = laptop.Connect();
        await mcp.InitializeAsync();
        await mcp.ToolNamesAsync();

        (await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "DB_PASSWORD", ["value"] = Value })).ShouldSucceed();
        (await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "db_password", ["value"] = Value })).ShouldFail("Kv.CaseCollision");

        // delete_share last: the others run against a live share.
        foreach (string tool in Arguments.Keys.Where(name => name != "delete_share").Append("delete_share"))
        {
            await mcp.CallAsync(tool, Arguments[tool]());
        }

        world.Logs.Lines.ShouldNotBeEmpty();
        mcp.Lines.Where(line => line.Contains(Value, StringComparison.Ordinal)).ShouldBeEmpty();
        world.Logs.Lines.Where(line => line.Contains(Value, StringComparison.Ordinal)).ShouldBeEmpty();
    }

    [Fact]
    public async Task KvGet_Should_BeTheOneToolThatReturnsTheValue()
    {
        McpWorld world = new();
        McpMachine laptop = world.Machine("laptop").Write("notes.txt", "hello");
        await laptop.CreateAsync("next-wave");
        await using McpHarness mcp = laptop.Connect(options => options with { AllowSecretValues = true });
        await mcp.InitializeAsync();

        (await mcp.CallAsync("kv_set", new JsonObject { ["share"] = "next-wave", ["key"] = "DB_PASSWORD", ["value"] = Value })).ShouldSucceed();
        (await mcp.CallAsync(Reader, new JsonObject { ["share"] = "next-wave", ["key"] = "DB_PASSWORD" })).ShouldSucceed()
            .GetProperty("value").GetString().ShouldBe(Value);
        world.Logs.Lines.Where(line => line.Contains(Value, StringComparison.Ordinal)).ShouldBeEmpty();
    }
}
