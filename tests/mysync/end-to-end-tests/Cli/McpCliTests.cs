using System.Text.Json;
using System.Text.Json.Nodes;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>
/// <c>mysync mcp</c> as a process (CLAUDE.md §10h), with storage settings pointing at a closed local
/// port, so no test storage is needed: the storage check, standard output carrying nothing but protocol
/// messages, and the ends (input closed, SIGTERM). The tools on real storage are in the flow tests.
/// </summary>
public sealed class McpCliTests : IDisposable
{
    private static readonly Dictionary<string, string?> NoStorage = new()
    {
        ["AZURE_STORAGE_CONNECTION_STRING"] = "DefaultEndpointsProtocol=http;AccountName=nostorage;AccountKey=c2VjcmV0LWtleS1mb3ItdGVzdHM=;BlobEndpoint=http://127.0.0.1:9/nostorage",
        ["MYSYNC_CONTAINER"] = "mysync",
    };

    private readonly TempShareFolder _folder = new();

    [Fact]
    public async Task MissingStorageSettings_Should_Exit2_BeforeAnyProtocolOutput()
    {
        CliResult result = await CliProcess.RunAsync(_folder.Path, new Dictionary<string, string?>(), "mcp");

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain("AZURE_STORAGE_CONNECTION_STRING");
        result.StdOut.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnUnknownProvider_Should_Exit2_BeforeAnyProtocolOutput()
    {
        CliResult result = await CliProcess.RunAsync(_folder.Path, new Dictionary<string, string?>(NoStorage) { ["MYSYNC_PROVIDER"] = "ftp" }, "mcp");

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdOut.ShouldBeEmpty();
    }

    [Fact]
    public async Task AStartedConnector_Should_WriteOnlyProtocolMessages_AndEndWithItsInput()
    {
        await using var mcp = RunningCli.StartWithInput(_folder.Path, NoStorage, "mcp", "--verbose");

        JsonElement initialized = await RequestAsync(mcp, 1, "initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "tests", ["version"] = "1" },
        });
        initialized.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString().ShouldBe("mysync");
        await mcp.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");

        JsonElement tools = await RequestAsync(mcp, 2, "tools/list");
        tools.GetProperty("result").GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ShouldContain("list_shares");

        // The storage is unreachable: a tool error, carrying the CLI's exit code, not a protocol error.
        JsonElement call = await RequestAsync(mcp, 3, "tools/call", new JsonObject { ["name"] = "list_shares", ["arguments"] = new JsonObject() });
        JsonElement result = call.GetProperty("result");
        result.GetProperty("isError").GetBoolean().ShouldBeTrue(call.ToString());
        result.GetProperty("structuredContent").GetProperty("error").GetProperty("code").GetString().ShouldBe("Storage.Unreachable");

        mcp.CloseInput();
        (await mcp.WaitForExitAsync(TimeSpan.FromSeconds(30))).ShouldBe(0, mcp.ToString());

        // --verbose logged plenty, to stderr; stdout holds exactly the three answers.
        mcp.StdErr.ShouldNotBeEmpty();
        mcp.StdOut.Count.ShouldBe(3, mcp.ToString());
        foreach (string line in mcp.StdOut)
        {
            using var message = JsonDocument.Parse(line);
            message.RootElement.GetProperty("jsonrpc").GetString().ShouldBe("2.0", line);
        }

        mcp.StdErr.ShouldNotContain("c2VjcmV0LWtleS1mb3ItdGVzdHM=");
    }

    [Theory]
    [InlineData("TERM")]
    [InlineData("INT")]
    public async Task ASignal_Should_EndTheConnector_WithExitZero(string signal)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Signals are sent with kill.");
        await using var mcp = RunningCli.StartWithInput(_folder.Path, NoStorage, "mcp");
        await RequestAsync(mcp, 1, "ping");

        await mcp.SignalAsync(signal);

        (await mcp.WaitForExitAsync(TimeSpan.FromSeconds(30))).ShouldBe(0, mcp.ToString());
    }

    [Theory]
    [InlineData("claude-code")]
    [InlineData("claude-desktop")]
    public async Task PrintConfig_Should_NeedNoStorage_AndNeverPrintASecret(string client)
    {
        Dictionary<string, string?> secrets = new()
        {
            ["AZURE_STORAGE_CONNECTION_STRING"] = "DefaultEndpointsProtocol=https;AccountName=leaky;AccountKey=bGVha3kta2V5LXZhbHVl;EndpointSuffix=core.windows.net",
            ["AWS_SECRET_ACCESS_KEY"] = "leaky-aws-secret-value",
            ["AWS_ACCESS_KEY_ID"] = "AKIALEAKYKEYID",
        };

        CliResult result = await CliProcess.RunAsync(_folder.Path, secrets, "mcp", "--print-config", client);
        CliResult s3 = await CliProcess.RunAsync(_folder.Path, new Dictionary<string, string?>(secrets) { ["MYSYNC_PROVIDER"] = "s3" }, "mcp", "--print-config", client);

        foreach (CliResult printed in new[] { result, s3 })
        {
            printed.ExitCode.ShouldBe(0, printed.ToString());
            printed.StdOut.ShouldContain("mcp");
            foreach (string secret in new[] { "bGVha3kta2V5LXZhbHVl", "leaky", "AKIALEAKYKEYID" })
            {
                printed.StdOut.ShouldNotContain(secret);
                printed.StdErr.ShouldNotContain(secret);
            }
        }

        if (client == "claude-desktop")
        {
            using var json = JsonDocument.Parse(result.StdOut);
            json.RootElement.GetProperty("mcpServers").GetProperty("mysync").GetProperty("env").EnumerateObject().Select(p => p.Name).ShouldBe(["AZURE_STORAGE_CONNECTION_STRING"]);
            using var s3Json = JsonDocument.Parse(s3.StdOut);
            s3Json.RootElement.GetProperty("mcpServers").GetProperty("mysync").GetProperty("env").GetProperty("MYSYNC_PROVIDER").GetString().ShouldBe("s3");
        }
        else
        {
            result.StdOut.ShouldStartWith("claude mcp add --transport stdio mysync -- ");
        }
    }

    [Fact]
    public async Task PrintConfig_ForAnotherClient_Should_Exit2()
    {
        CliResult result = await CliProcess.RunAsync(_folder.Path, new Dictionary<string, string?>(), "mcp", "--print-config", "vscode");

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain("claude-code or claude-desktop");
        result.StdOut.ShouldBeEmpty();
    }

    [Fact]
    public async Task OptionsWithValues_Should_ParseInAnyOrder_BesideRepeatedAllow()
    {
        string other = Directory.CreateDirectory(Path.Combine(_folder.Path, "other")).FullName;

        // --allow is gathered and moved; the values of --print-config and --job-wait must stay with them.
        CliResult printed = await CliProcess.RunAsync(_folder.Path, new Dictionary<string, string?>(), "mcp", "--allow", other, "--print-config", "claude-desktop");
        printed.ExitCode.ShouldBe(0, printed.ToString());
        printed.StdOut.ShouldContain("\"mcpServers\"");

        await using var mcp = RunningCli.StartWithInput(_folder.Path, NoStorage, "mcp", "--allow", _folder.Path, "--allow", other, "--job-wait", "1");
        await RequestAsync(mcp, 1, "ping");
        mcp.CloseInput();
        (await mcp.WaitForExitAsync(TimeSpan.FromSeconds(30))).ShouldBe(0, mcp.ToString());
    }

    public void Dispose() => _folder.Dispose();

    private static async Task<JsonElement> RequestAsync(RunningCli mcp, int id, string method, JsonObject? parameters = null)
    {
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
        if (parameters is not null)
        {
            request["params"] = parameters;
        }

        await mcp.WriteLineAsync(request.ToJsonString());
        while (true)
        {
            string line = await mcp.NextLineAsync(TimeSpan.FromSeconds(60));
            using var message = JsonDocument.Parse(line);
            if (message.RootElement.TryGetProperty("id", out JsonElement answered) && answered.GetInt32() == id)
            {
                return message.RootElement.Clone();
            }
        }
    }
}
