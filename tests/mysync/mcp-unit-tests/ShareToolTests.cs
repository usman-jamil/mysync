using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MySync.Application.Abstractions.Storage;
using MySync.Domain.Shares;
using SharedKernel;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>The tools about shares as a whole (CLAUDE.md §10h).</summary>
public sealed class ShareToolTests
{
    [Fact]
    public async Task ListShares_Should_GiveEveryNamedShare_InTheSharesJsonShape()
    {
        McpWorld world = new();
        McpMachine laptop = world.Machine("laptop").Write("a.txt", "a");
        ShareId id = await laptop.CreateAsync("next-wave");
        await using McpHarness mcp = laptop.Connect();
        await mcp.InitializeAsync();

        JsonElement listed = (await mcp.CallAsync("list_shares")).ShouldSucceed();

        listed.GetProperty("command").GetString().ShouldBe("shares");
        JsonElement share = listed.GetProperty("shares").EnumerateArray().ShouldHaveSingleItem();
        share.GetProperty("name").GetString().ShouldBe("next-wave");
        share.GetProperty("shareId").GetString().ShouldBe(id.ToString());
        listed.GetProperty("exitCode").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task AToolResult_Should_CarryTheSameJson_AsText()
    {
        await using McpHarness mcp = new McpWorld().Machine("laptop").Connect();
        await mcp.InitializeAsync();

        ToolResult result = await mcp.CallAsync("list_shares");

        using var text = JsonDocument.Parse(result.Text);
        JsonNode.DeepEquals(JsonNode.Parse(text.RootElement.GetRawText()), JsonNode.Parse(result.Structured.GetRawText())).ShouldBeTrue();
    }

    [Fact]
    public async Task AnArgumentATool_DoesNotTake_Should_BeAToolError_WithoutItsValue()
    {
        await using McpHarness mcp = new McpWorld().Machine("laptop").Connect();
        await mcp.InitializeAsync();

        ToolResult result = await mcp.CallAsync("list_shares", new JsonObject { ["share"] = McpHarness.Secret });

        result.ShouldFail("Mcp.InvalidArgument");
        result.ExitCode.ShouldBe(2);
        result.Text.ShouldContain("'share'");
        result.Text.ShouldNotContain(McpHarness.Secret);
    }

    [Fact]
    public async Task AnUnknownTool_Should_BeAToolError_NotAProtocolError()
    {
        await using McpHarness mcp = new McpWorld().Machine("laptop").Connect();
        await mcp.InitializeAsync();

        (await mcp.CallAsync("resolve")).ShouldFail("Mcp.UnknownTool").ExitCode.ShouldBe(2);
    }

    [Fact]
    public async Task AStorageFailure_Should_BeAToolError_WithItsExitCode()
    {
        McpWorld world = new() { AliasStore = new FailingAliasStore(MySync.Domain.Storage.StorageErrors.Unauthorized) };
        await using McpHarness mcp = world.Machine("laptop").Connect();
        await mcp.InitializeAsync();

        ToolResult result = await mcp.CallAsync("list_shares");

        result.ShouldFail("Storage.Unauthorized");
    }
}

/// <summary>A name store whose every call fails with one error.</summary>
internal sealed class FailingAliasStore(Error error) : IAliasStore
{
    public Task<Result<string>> CreateAsync(AliasRecord alias, CancellationToken cancellationToken) => Task.FromResult(Result.Failure<string>(error));

    public Task<Result<AliasSnapshot?>> GetAsync(ShareName name, CancellationToken cancellationToken) => Task.FromResult(Result.Failure<AliasSnapshot?>(error));

    public async IAsyncEnumerable<Result<AliasRecord>> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        yield return Result.Failure<AliasRecord>(error);
    }

    public Task<Result<IReadOnlyList<AliasRecord>>> FindByShareAsync(ShareId shareId, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Failure<IReadOnlyList<AliasRecord>>(error));

    public Task<Result> DeleteAsync(ShareName name, string ifMatchETag, CancellationToken cancellationToken) => Task.FromResult(Result.Failure(error));
}
