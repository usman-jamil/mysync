using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>
/// The connector over in-memory pipes, driven as a client would: newline-delimited JSON-RPC in, every
/// line it writes kept. No process, no console.
/// </summary>
internal sealed class McpHarness : IAsyncDisposable
{
    /// <summary>A recognisable secret: the redaction in these tests masks it, and leak tests look for it.</summary>
    public const string Secret = "s3cr3t-Value-0f-a-K3y";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly Pipe _toServer = new();
    private readonly Pipe _fromServer = new();
    private readonly Stream _input;
    private readonly List<string> _lines = [];
    private readonly SemaphoreSlim _arrived = new(0);
    private readonly CancellationTokenSource _stop = new();
    private Task _server = Task.CompletedTask;
    private Task _reader = Task.CompletedTask;
    private int _nextId;

    private McpHarness() => _input = _toServer.Writer.AsStream();

    /// <summary>Every line the connector wrote, in order.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_lines)
            {
                return [.. _lines];
            }
        }
    }

    /// <summary>The connector's own task: completes when it returns.</summary>
    public Task Server => _server;

    public static McpHarness Start(IServiceProvider services, McpConnectorOptions options, ILoggerFactory? loggers = null)
    {
        McpHarness harness = new();
        harness._server = Task.Run(() => McpConnector.RunAsync(
            harness._toServer.Reader.AsStream(),
            harness._fromServer.Writer.AsStream(),
            services,
            options,
            loggers ?? NullLoggerFactory.Instance,
            harness._stop.Token));
        harness._reader = Task.Run(harness.ReadAsync);
        return harness;
    }

    public async Task SendLineAsync(string line)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
        await _input.WriteAsync(bytes, TestContext.Current.CancellationToken);
        await _input.FlushAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Sends a request and waits for its response (the whole JSON-RPC message).</summary>
    public async Task<JsonElement> RequestAsync(string method, JsonNode? parameters = null)
    {
        int id = Interlocked.Increment(ref _nextId);
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
        if (parameters is not null)
        {
            request["params"] = parameters;
        }

        await SendLineAsync(request.ToJsonString());
        return await ResponseAsync(id);
    }

    public Task NotifyAsync(string method) => SendLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method }.ToJsonString());

    /// <summary>The handshake: <c>initialize</c>, then <c>notifications/initialized</c>. Returns the initialize result.</summary>
    public async Task<JsonElement> InitializeAsync(string version = "2025-06-18")
    {
        JsonElement response = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "tests", ["version"] = "1" },
        });
        await NotifyAsync("notifications/initialized");
        return response.GetProperty("result");
    }

    /// <summary><c>tools/call</c>: the call's result (<c>content</c>, <c>structuredContent</c>, <c>isError</c>).</summary>
    public async Task<ToolResult> CallAsync(string tool, JsonObject? arguments = null)
    {
        JsonElement response = await RequestAsync("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments ?? [] });
        response.TryGetProperty("error", out _).ShouldBeFalse($"tools/call {tool} answered with a protocol error: {response}");
        return new ToolResult(response.GetProperty("result"));
    }

    public async Task<IReadOnlyList<string>> ToolNamesAsync()
    {
        JsonElement response = await RequestAsync("tools/list");
        return [.. response.GetProperty("result").GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()!)];
    }

    /// <summary>Closes the connector's input, as a client that has gone, and waits for it to return.</summary>
    public async Task CloseInputAsync()
    {
        await _toServer.Writer.CompleteAsync();
        await _server.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    public async Task<JsonElement> ResponseAsync(int id)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(Patience);
        while (true)
        {
            foreach (string line in Lines)
            {
                using var document = JsonDocument.Parse(line);
                if (document.RootElement.TryGetProperty("id", out JsonElement found) && found.ValueKind == JsonValueKind.Number && found.GetInt32() == id)
                {
                    return document.RootElement.Clone();
                }
            }

            if (_server.IsCompleted)
            {
                throw new ShouldAssertException($"The connector ended without answering request {id}: {_server.Exception?.GetBaseException().Message ?? "no error"}");
            }

            await _arrived.WaitAsync(TimeSpan.FromMilliseconds(100), timeout.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _toServer.Writer.CompleteAsync();
        try
        {
            await _server.WaitAsync(Patience, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // Stopped by the token, as SIGTERM would.
        }

        await _fromServer.Writer.CompleteAsync();
        await _reader;
        _stop.Dispose();
        _arrived.Dispose();
    }

    private async Task ReadAsync()
    {
        using StreamReader reader = new(_fromServer.Reader.AsStream(), Encoding.UTF8);
        while (await reader.ReadLineAsync() is { } line)
        {
            lock (_lines)
            {
                _lines.Add(line);
            }

            _arrived.Release();
        }
    }
}

/// <summary>A <c>tools/call</c> result.</summary>
internal sealed record ToolResult(JsonElement Raw)
{
    public bool IsError => Raw.TryGetProperty("isError", out JsonElement error) && error.ValueKind == JsonValueKind.True;

    public JsonElement Structured => Raw.GetProperty("structuredContent");

    public string Text => Raw.GetProperty("content")[0].GetProperty("text").GetString()!;

    /// <summary>A failed call's error code.</summary>
    public string ErrorCode => Structured.GetProperty("error").GetProperty("code").GetString()!;

    /// <summary>The error's description, unescaped (a Windows path in <see cref="Text"/> has its backslashes doubled).</summary>
    public string ErrorDescription => Structured.GetProperty("error").GetProperty("description").GetString()!;

    public int ExitCode => Structured.GetProperty("exitCode").GetInt32();

    public JsonElement ShouldSucceed()
    {
        IsError.ShouldBeFalse(Text);
        return Structured;
    }

    public ToolResult ShouldFail(string code)
    {
        IsError.ShouldBeTrue(Text);
        ErrorCode.ShouldBe(code, Text);
        return this;
    }
}
