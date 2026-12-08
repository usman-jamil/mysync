using System.Text.Json;
using System.Text.Json.Nodes;
using Shouldly;

namespace MySync.EndToEndTests.Cli;

/// <summary>
/// A client playing Claude Code or Claude Desktop against <c>mysync mcp</c> as a process: JSON-RPC lines
/// on its standard input and output, notifications collected on the way to each answer.
/// </summary>
internal sealed class McpProcess(RunningCli process) : IAsyncDisposable
{
    private int _nextId;

    public RunningCli Process { get; } = process;

    /// <summary>Every notification seen so far (progress, …).</summary>
    public List<JsonElement> Notifications { get; } = [];

    public static async Task<McpProcess> StartAsync(string folder, IReadOnlyDictionary<string, string?> settings, params string[] arguments)
    {
        McpProcess mcp = new(RunningCli.StartWithInput(folder, settings, ["mcp", .. arguments]));
        JsonElement initialized = await mcp.RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "end-to-end", ["version"] = "1" },
        });
        initialized.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString().ShouldBe("mysync");
        await mcp.Process.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        return mcp;
    }

    /// <summary>Calls a tool; the result's structured content, and whether it was a tool error.</summary>
    public async Task<(bool IsError, JsonElement Content)> CallAsync(string tool, JsonObject arguments, string? progressToken = null)
    {
        JsonObject parameters = new() { ["name"] = tool, ["arguments"] = arguments };
        if (progressToken is not null)
        {
            parameters["_meta"] = new JsonObject { ["progressToken"] = progressToken };
        }

        JsonElement answer = await RequestAsync("tools/call", parameters);
        JsonElement result = answer.GetProperty("result");
        bool isError = result.TryGetProperty("isError", out JsonElement error) && error.ValueKind == JsonValueKind.True;
        return (isError, result.GetProperty("structuredContent"));
    }

    /// <summary>A tool that must succeed.</summary>
    public async Task<JsonElement> OkAsync(string tool, JsonObject arguments, string? progressToken = null)
    {
        (bool isError, JsonElement content) = await CallAsync(tool, arguments, progressToken);
        isError.ShouldBeFalse($"{tool}: {content}\n{Process}");
        return content;
    }

    /// <summary>A transfer that may come back as a job: polled with <c>job_status</c> until it ends.</summary>
    public async Task<JsonElement> OkToTheEndAsync(string tool, JsonObject arguments)
    {
        JsonElement content = await OkAsync(tool, arguments);
        while (content.TryGetProperty("job", out JsonElement job) && content.GetProperty("state").GetString() == "running")
        {
            content = await OkAsync("job_status", new JsonObject { ["job"] = job.GetString(), ["wait_seconds"] = 30 });
            if (content.GetProperty("state").GetString() != "running")
            {
                content.GetProperty("state").GetString().ShouldBe("finished", content.ToString());
                return content.GetProperty("result");
            }
        }

        return content;
    }

    public async Task<JsonElement> RequestAsync(string method, JsonObject? parameters = null)
    {
        int id = ++_nextId;
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
        if (parameters is not null)
        {
            request["params"] = parameters;
        }

        await Process.WriteLineAsync(request.ToJsonString());
        while (true)
        {
            string line = await Process.NextLineAsync(TimeSpan.FromMinutes(3));
            using var message = JsonDocument.Parse(line);
            JsonElement root = message.RootElement;
            root.GetProperty("jsonrpc").GetString().ShouldBe("2.0", line);
            if (root.TryGetProperty("id", out JsonElement answered) && answered.ValueKind == JsonValueKind.Number && answered.GetInt32() == id)
            {
                return root.Clone();
            }

            if (!root.TryGetProperty("id", out _))
            {
                Notifications.Add(root.Clone());
            }
        }
    }

    /// <summary>Closes the input and waits: the connector ends with exit 0.</summary>
    public async Task<int> CloseAsync()
    {
        Process.CloseInput();
        return await Process.WaitForExitAsync(TimeSpan.FromMinutes(1));
    }

    public ValueTask DisposeAsync() => Process.DisposeAsync();
}
