using System.Text.Json;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>The protocol's lifecycle over in-memory streams (CLAUDE.md §10h): the SDK's, pinned here as mysync relies on it.</summary>
public sealed class LifecycleTests : IAsyncLifetime
{
    private readonly McpHarness _mcp = new McpWorld().Machine("laptop").Connect();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _mcp.DisposeAsync();

    [Fact]
    public async Task Initialize_Should_NameTheServer_AndGiveItsInstructions()
    {
        JsonElement result = await _mcp.InitializeAsync();

        result.GetProperty("protocolVersion").GetString().ShouldBe("2025-06-18");
        result.GetProperty("serverInfo").GetProperty("name").GetString().ShouldBe("mysync");
        result.GetProperty("serverInfo").GetProperty("version").GetString().ShouldBe("9.9.9");
        result.GetProperty("instructions").GetString().ShouldBe(ServerInstructions.Text);
        result.GetProperty("capabilities").TryGetProperty("tools", out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("2024-11-05")]
    [InlineData("2025-03-26")]
    [InlineData("2025-06-18")]
    public async Task ASupportedVersion_Should_BeTheOneUsed(string version) =>
        (await _mcp.InitializeAsync(version)).GetProperty("protocolVersion").GetString().ShouldBe(version);

    [Fact]
    public async Task AnUnknownVersion_Should_GetOneTheServerSupports()
    {
        string? agreed = (await _mcp.InitializeAsync("1999-01-01")).GetProperty("protocolVersion").GetString();

        agreed.ShouldNotBe("1999-01-01");
        agreed.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Ping_Should_BeAnswered()
    {
        await _mcp.InitializeAsync();

        JsonElement response = await _mcp.RequestAsync("ping");

        response.GetProperty("result").ValueKind.ShouldBe(JsonValueKind.Object);
    }

    [Fact]
    public async Task AnUnknownMethod_Should_BeMethodNotFound()
    {
        await _mcp.InitializeAsync();

        JsonElement response = await _mcp.RequestAsync("resources/list");

        response.GetProperty("error").GetProperty("code").GetInt32().ShouldBe(-32601);
    }

    [Fact]
    public async Task MalformedJson_Should_BeIgnored_AndTheConnectorKeepsAnswering()
    {
        await _mcp.InitializeAsync();
        int before = _mcp.Lines.Count;

        await _mcp.SendLineAsync("{ this is not json");
        await _mcp.SendLineAsync("[1, 2");
        JsonElement ping = await _mcp.RequestAsync("ping");

        ping.TryGetProperty("result", out _).ShouldBeTrue();
        _mcp.Lines.Count.ShouldBe(before + 1, "only the ping is answered");
        _mcp.Server.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task ARequestBeforeInitialize_Should_StillBeAnswered()
    {
        // The specification asks clients not to send anything but ping before initializing; the SDK
        // answers anyway, which is harmless here (listing tools reads nothing).
        (await _mcp.RequestAsync("ping")).TryGetProperty("result", out _).ShouldBeTrue();
        (await _mcp.ToolNamesAsync()).ShouldContain("list_shares");
    }

    [Fact]
    public async Task EndOfInput_Should_EndTheConnector()
    {
        await _mcp.InitializeAsync();

        await _mcp.CloseInputAsync();

        _mcp.Server.IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Fact]
    public void TheInstructions_Should_StayUnder200Words() =>
        ServerInstructions.Text.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries).Length.ShouldBeLessThan(200);
}
