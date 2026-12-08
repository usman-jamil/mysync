using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MySync.Mcp.Tools;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>
/// Standard output carries protocol messages and nothing else (CLAUDE.md §10h): every tool is called
/// with the console's output captured, and the capture must stay empty while every line the connector
/// writes is a JSON-RPC message. A new tool without arguments here fails the test.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class StdoutPurityTests
{
    /// <summary>Arguments each tool is called with; enough to run it, success or tool error.</summary>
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
        ["kv_get"] = () => new JsonObject { ["share"] = "next-wave", ["key"] = "KEY" },
        ["list_local_folder"] = () => new JsonObject { ["folder"] = "." },
        ["read_local_text"] = () => new JsonObject { ["file"] = "notes.txt" },
        ["search_local_text"] = () => new JsonObject { ["path"] = ".", ["pattern"] = "hello" },
        ["job_status"] = () => new JsonObject { ["job"] = "j1" },
        ["list_jobs"] = () => [],
        ["share_folder"] = () => new JsonObject { ["folder"] = ".", ["dry_run"] = true },
        ["sync_folder"] = () => new JsonObject { ["folder"] = ".", ["dry_run"] = true },
        ["clone_share"] = () => new JsonObject { ["share"] = "next-wave", ["folder"] = "elsewhere" },
        ["pull"] = () => new JsonObject { ["share"] = "next-wave", ["to"] = "pulled", ["dry_run"] = true },
        ["push"] = () => new JsonObject { ["share"] = "next-wave", ["paths"] = new JsonArray("notes.txt"), ["dry_run"] = true },
        ["notes_add"] = () => new JsonObject { ["share"] = "next-wave", ["text"] = "hello" },
        ["notes_delete"] = () => new JsonObject { ["share"] = "next-wave", ["id"] = "abcd" },
        ["kv_set"] = () => new JsonObject { ["share"] = "next-wave", ["key"] = "KEY", ["value"] = "v" },
        ["kv_delete"] = () => new JsonObject { ["share"] = "next-wave", ["key"] = "KEY" },
        ["delete_share"] = () => new JsonObject { ["name"] = "other", ["confirm_name"] = "different" },
        ["cancel_job"] = () => new JsonObject { ["job"] = "j1" },
    };

    [Fact]
    public void EveryTool_Should_HaveArgumentsHere() =>
        ToolCatalog.All.Select(tool => tool.Name).Except(Arguments.Keys).ShouldBeEmpty();

    [Fact]
    public async Task EveryToolCall_Should_WriteNothingButProtocolMessages()
    {
        McpWorld world = new();
        McpMachine laptop = world.Machine("laptop").Write("notes.txt", "hello");
        await laptop.CreateAsync("next-wave");

        TextWriter original = Console.Out;
        StringBuilder captured = new();
        await using StringWriter capture = new(captured);
        Console.SetOut(capture);
        try
        {
            await using McpHarness mcp = laptop.Connect();
            await mcp.InitializeAsync();
            await mcp.ToolNamesAsync();
            foreach (ToolDefinition tool in ToolCatalog.All)
            {
                await mcp.CallAsync(tool.Name, Arguments[tool.Name]());
            }

            foreach (string line in mcp.Lines)
            {
                using var message = JsonDocument.Parse(line);
                message.RootElement.GetProperty("jsonrpc").GetString().ShouldBe("2.0", line);
            }
        }
        finally
        {
            Console.SetOut(original);
        }

        captured.ToString().ShouldBeEmpty();
    }
}

/// <summary>Tests that replace the process's console don't run beside others.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleCollection
{
    public const string Name = "Console";
}
