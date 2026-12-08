using System.Text.Json;
using MySync.Mcp.Tools;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>
/// The connector's own rule (CLAUDE.md §10h): the tools it exposes are fixed by the tables of the brief
/// and CLAUDE.md, with these arguments and annotations, in every mode. A tool added, renamed or given
/// another argument fails here until the tables say so.
/// </summary>
public sealed class ToolListTests
{
    /// <summary>The read-only table: each tool and its arguments.</summary>
    private static readonly Dictionary<string, string[]> ReadOnlyTools = new(StringComparer.Ordinal)
    {
        ["list_shares"] = [],
        ["share_info"] = ["share"],
        ["list_share_files"] = ["share", "path", "limit", "cursor"],
        ["list_pushes"] = ["share", "host", "limit"],
        ["folder_status"] = ["folder"],
        ["notes_list"] = ["share", "limit"],
        ["notes_show"] = ["share", "id"],
        ["kv_list"] = ["share"],
        ["kv_get"] = ["share", "key"],
        ["list_local_folder"] = ["folder"],
        ["read_local_text"] = ["file", "start_line", "max_lines"],
        ["search_local_text"] = ["path", "pattern", "regex", "ignore_case", "max_matches"],
        ["job_status"] = ["job", "wait_seconds"],
        ["list_jobs"] = [],
    };

    /// <summary>The changing table: each tool and its arguments.</summary>
    private static readonly Dictionary<string, string[]> ChangingTools = new(StringComparer.Ordinal)
    {
        ["share_folder"] = ["folder", "name", "random_name", "compress", "confirm_large", "allow_mass_delete", "dry_run"],
        ["sync_folder"] = ["folder", "no_delete", "allow_mass_delete", "confirm_large", "dry_run"],
        ["clone_share"] = ["share", "folder", "force"],
        ["pull"] = ["share", "paths", "to", "latest", "hosts", "overwrite", "dry_run"],
        ["push"] = ["share", "paths", "create", "new_share", "host", "updated_since", "include", "exclude", "max_size", "dry_run"],
        ["notes_add"] = ["share", "text"],
        ["notes_delete"] = ["share", "id"],
        ["kv_set"] = ["share", "key", "value"],
        ["kv_delete"] = ["share", "key"],
        ["delete_share"] = ["name", "confirm_name"],
        ["cancel_job"] = ["job"],
    };

    /// <summary>Tools that delete something for good (<c>destructiveHint</c>).</summary>
    private static readonly HashSet<string> Destructive = new(StringComparer.Ordinal) { "delete_share", "notes_delete", "kv_delete" };

    private static readonly Dictionary<string, string[]> AllTools = ReadOnlyTools.Concat(ChangingTools).ToDictionary(StringComparer.Ordinal);

    /// <summary>The required arguments: the ones without a question mark in the table.</summary>
    private static readonly Dictionary<string, string[]> Required = new(StringComparer.Ordinal)
    {
        ["share_info"] = ["share"],
        ["list_share_files"] = ["share"],
        ["list_pushes"] = ["share"],
        ["folder_status"] = ["folder"],
        ["notes_list"] = ["share"],
        ["notes_show"] = ["share", "id"],
        ["kv_list"] = ["share"],
        ["kv_get"] = ["share", "key"],
        ["list_local_folder"] = ["folder"],
        ["read_local_text"] = ["file"],
        ["search_local_text"] = ["path", "pattern"],
        ["job_status"] = ["job"],
        ["share_folder"] = ["folder"],
        ["sync_folder"] = ["folder"],
        ["clone_share"] = ["share", "folder"],
        ["pull"] = ["share", "to"],
        ["push"] = ["paths"], // share may be left out with new_share: mysync makes up the name
        ["notes_add"] = ["share", "text"],
        ["notes_delete"] = ["share", "id"],
        ["kv_set"] = ["share", "key", "value"],
        ["kv_delete"] = ["share", "key"],
        ["delete_share"] = ["name", "confirm_name"],
        ["cancel_job"] = ["job"],
    };

    public static TheoryData<string> Modes => ["default", "read-only", "no-delete"];

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TheToolsListed_Should_BeTheTable(string mode)
    {
        await using McpHarness mcp = new McpWorld().Machine("laptop").Connect(options => mode switch
        {
            "read-only" => options with { ReadOnly = true },
            "no-delete" => options with { NoDelete = true },
            _ => options,
        });
        await mcp.InitializeAsync();

        IEnumerable<string> expected = mode switch
        {
            "read-only" => ReadOnlyTools.Keys,
            "no-delete" => AllTools.Keys.Where(name => name != "delete_share"),
            _ => AllTools.Keys,
        };
        (await mcp.ToolNamesAsync()).Order(StringComparer.Ordinal).ShouldBe(expected.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task EveryTool_Should_TakeTheArgumentsOfTheTable_AndBeAnnotated()
    {
        await using McpHarness mcp = new McpWorld().Machine("laptop").Connect();
        await mcp.InitializeAsync();

        JsonElement listed = await mcp.RequestAsync("tools/list");

        foreach (JsonElement tool in listed.GetProperty("result").GetProperty("tools").EnumerateArray())
        {
            string name = tool.GetProperty("name").GetString()!;
            tool.GetProperty("title").GetString().ShouldNotBeNullOrWhiteSpace(name);
            tool.GetProperty("description").GetString()!.Length.ShouldBeGreaterThan(40, name);

            JsonElement schema = tool.GetProperty("inputSchema");
            schema.GetProperty("type").GetString().ShouldBe("object", name);
            schema.GetProperty("additionalProperties").GetBoolean().ShouldBeFalse(name);
            schema.GetProperty("properties").EnumerateObject().Select(property => property.Name)
                .Order(StringComparer.Ordinal).ShouldBe(AllTools[name].Order(StringComparer.Ordinal), name);
            schema.GetProperty("required").EnumerateArray().Select(item => item.GetString()!)
                .Order(StringComparer.Ordinal).ShouldBe(Required.GetValueOrDefault(name, []).Order(StringComparer.Ordinal), name);
            foreach (JsonProperty property in schema.GetProperty("properties").EnumerateObject())
            {
                property.Value.GetProperty("description").GetString().ShouldNotBeNullOrWhiteSpace($"{name}.{property.Name}");
            }

            JsonElement annotations = tool.GetProperty("annotations");
            annotations.GetProperty("readOnlyHint").GetBoolean().ShouldBe(ReadOnlyTools.ContainsKey(name), name);
            annotations.GetProperty("destructiveHint").GetBoolean().ShouldBe(Destructive.Contains(name), name);
            annotations.GetProperty("openWorldHint").GetBoolean().ShouldBeFalse(name);
        }
    }

    [Fact]
    public void TheCatalog_Should_HoldEachToolOnce() =>
        ToolCatalog.All.Select(tool => tool.Name).ShouldBeUnique();

    [Theory]
    [InlineData("notes_list")]
    [InlineData("notes_show")]
    [InlineData("list_share_files")]
    [InlineData("read_local_text")]
    [InlineData("search_local_text")]
    [InlineData("list_local_folder")]
    public void ToolsReturningOtherPeoplesText_Should_SayItIsData(string name) =>
        ToolCatalog.All.Single(tool => tool.Name == name).Description.ShouldContain("data");

    [Theory]
    [InlineData("share_folder")]
    [InlineData("sync_folder")]
    [InlineData("clone_share")]
    [InlineData("pull")]
    [InlineData("push")]
    public void TransferTools_Should_SayTheyRunAsJobs_AndCancellingTheCallDoesntCancelThem(string name)
    {
        string description = ToolCatalog.All.Single(tool => tool.Name == name).Description;
        description.ShouldContain("job_status");
        description.ShouldContain("stops only the waiting");
    }

    [Theory]
    [InlineData("share_folder", "confirm_large")]
    [InlineData("share_folder", "allow_mass_delete")]
    [InlineData("sync_folder", "confirm_large")]
    [InlineData("sync_folder", "allow_mass_delete")]
    [InlineData("pull", "overwrite")]
    public void GoAheadArguments_Should_SayThePersonMustAgree(string name, string argument) =>
        ToolCatalog.All.Single(tool => tool.Name == name).Schema.GetProperty("properties").GetProperty(argument)
            .GetProperty("description").GetString()!.ShouldContain("the person's go-ahead");

    [Fact]
    public void Push_Should_SayToUseShareFolderUnlessAskedForAPush() =>
        ToolCatalog.All.Single(tool => tool.Name == "push").Description.ShouldStartWith("Use only when the person asked for a push; to upload a folder, use share_folder.");
}
