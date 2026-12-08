using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MySync.Domain.Mcp;
using MySync.JsonContract;
using MySync.Mcp.Jobs;
using MySync.Mcp.Tools;
using SharedKernel;
using Result = SharedKernel.Result;

namespace MySync.Mcp;

/// <summary>
/// <c>mysync mcp</c>'s server (CLAUDE.md §10h): the Model Context Protocol over two streams, newline-delimited
/// JSON-RPC. The CLI hands it standard input and output; tests hand it in-memory pipes. Every tool runs
/// Application handlers from a scope of <paramref name="services"/>; nothing here writes to the console.
/// Returns when the input ends (the client has gone) or <c>cancellationToken</c> is cancelled.
/// </summary>
public static class McpConnector
{
    public static async Task RunAsync(Stream input, Stream output, IServiceProvider services, McpConnectorOptions options, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        using var sdkLoggers = new McpLoggerFactory(loggers);
        ILogger logger = loggers.CreateLogger("MySync.Mcp");
        IReadOnlyList<ToolDefinition> tools = ToolCatalog.Exposed(options);
        await using JobManager jobs = new((error, exitCode) => FailureDocument(error, options, exitCode), options.Redact, logger, TimeProvider.System);
        var byName = tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);

        var server = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "mysync", Title = "mysync", Version = options.Version },
            ServerInstructions = ServerInstructions.Text,
            Capabilities = new ServerCapabilities { Tools = new ToolsCapability { ListChanged = false } },
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = [.. tools.Select(Describe)] }),
                CallToolHandler = async (request, token) =>
                {
                    CallToolRequestParams? call = request.Params;
                    string name = call?.Name ?? "";
                    if (!byName.TryGetValue(name, out ToolDefinition? tool))
                    {
                        return Failure(McpErrors.UnknownTool(name), options);
                    }

                    Func<JobProgressJson, CancellationToken, ValueTask>? notify = null;
                    if (call?.ProgressToken is { } progressToken && request.Server is { } session)
                    {
                        notify = (progress, notifyToken) => new ValueTask(session.NotifyProgressAsync(progressToken, Notification(progress), cancellationToken: notifyToken));
                    }

                    return await CallAsync(tool, call?.Arguments, new Context(services, options, jobs, logger, notify), token);
                },
            },
        };

        var transport = new StreamServerTransport(input, output, "mysync", sdkLoggers);
        McpServer? running = null;
        bool abandoned = false;
        try
        {
            running = McpServer.Create(transport, server, sdkLoggers);
            Task serving = running.RunAsync(cancellationToken);

            // SIGTERM: a read of the process's standard input ignores cancellation, so the server may
            // never notice. Stop waiting for it then, and leave the rest to the process ending.
            TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using (cancellationToken.Register(() => stopped.TrySetResult()))
            {
                await Task.WhenAny(serving, stopped.Task);
            }

            if (serving.IsCompleted)
            {
                await jobs.StopAsync();
                await serving;
                return;
            }

            await jobs.StopAsync();

            abandoned = true;
        }
        finally
        {
            Task disposing = DisposeAsync(running, transport);
            if (!abandoned)
            {
                await disposing;
            }
            else if (await Task.WhenAny(disposing, Task.Delay(ShutdownGrace, CancellationToken.None)) != disposing)
            {
                logger.LogDebug("The input was still being read when the connector stopped");
            }
        }

        throw new OperationCanceledException(cancellationToken);
    }

    /// <summary>How long a stop waits for the server to let go of its streams.</summary>
    private static readonly TimeSpan ShutdownGrace = TimeSpan.FromSeconds(2);

    private static async Task DisposeAsync(McpServer? running, StreamServerTransport transport)
    {
        if (running is not null)
        {
            await running.DisposeAsync();
        }

        await transport.DisposeAsync();
    }

    private static Tool Describe(ToolDefinition tool) => new()
    {
        Name = tool.Name,
        Title = tool.Title,
        Description = tool.Description,
        InputSchema = tool.Schema,
        Annotations = new ToolAnnotations
        {
            Title = tool.Title,
            ReadOnlyHint = tool.Effect == ToolEffect.ReadOnly,
            DestructiveHint = tool.Effect == ToolEffect.Destructive,
            IdempotentHint = tool.Idempotent,
            OpenWorldHint = false,
        },
    };

    /// <summary>A job's progress as a progress notification: bytes when there are some to count, files otherwise.</summary>
    private static ProgressNotificationValue Notification(JobProgressJson progress)
    {
        bool bytes = progress.BytesTotal > 0;
        float? total = null;
        if (bytes)
        {
            total = progress.BytesTotal;
        }
        else if (progress.FilesTotal > 0)
        {
            total = progress.FilesTotal;
        }

        return new ProgressNotificationValue
        {
            Progress = bytes ? progress.BytesDone : progress.FilesDone,
            Total = total,
            Message = JobProgress.Describe(progress),
        };
    }

    /// <summary>What every call runs with.</summary>
    private sealed record Context(IServiceProvider Services, McpConnectorOptions Options, JobManager Jobs, ILogger Logger, Func<JobProgressJson, CancellationToken, ValueTask>? NotifyProgress);

    private static async Task<CallToolResult> CallAsync(ToolDefinition tool, IDictionary<string, JsonElement>? values, Context context, CancellationToken cancellationToken)
    {
        (IServiceProvider services, McpConnectorOptions options, JobManager jobs, ILogger logger, Func<JobProgressJson, CancellationToken, ValueTask>? notify) = context;
        // Only the tool's name is logged: an argument may be a secret (kv_set's value).
        logger.LogDebug("Tool {Tool} called", tool.Name);
        ToolArguments arguments = new(tool.Name, values is null
            ? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            : new Dictionary<string, JsonElement>(values, StringComparer.Ordinal));
        Result known = arguments.CheckKnown(tool.ArgumentNames);
        if (known.IsFailure)
        {
            return Failure(known.Error, options);
        }

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        Exception unexpected;
        try
        {
            Result<JsonElement> result = await tool.Run(new ToolCall(tool.Name, arguments, options, scope.ServiceProvider, services, jobs, notify), cancellationToken);
            logger.LogDebug("Tool {Tool} finished: {Outcome}", tool.Name, result.IsSuccess ? "success" : result.Error.Code);
            return result.IsSuccess ? Success(result.Value) : Failure(result.Error, options);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            unexpected = exception;
        }

        // Never the exception itself to the log: storage SDKs can echo secrets, so only its redacted text.
        logger.LogWarning("Tool {Tool} failed unexpectedly: {Detail}", tool.Name, options.Redact(unexpected.ToString()));
        return Failure(Error.Failure("Unexpected", options.Redact(unexpected.Message)), options, exitCode: 1);
    }

    private static CallToolResult Success(JsonElement result) => new()
    {
        StructuredContent = result,
        Content = [new TextContentBlock { Text = McpJson.Text(result) }],
    };

    /// <summary>A failed tool's document: the error, redacted, and the CLI's exit code for it.</summary>
    internal static JsonElement FailureDocument(Error error, McpConnectorOptions options, int? exitCode = null) =>
        McpJson.Element(JsonDocuments.Failure(Redacted(error, options), exitCode ?? options.ExitCodeOf(error)), McpJson.Contract.FailureJson);

    private static CallToolResult Failure(Error error, McpConnectorOptions options, int? exitCode = null)
    {
        JsonElement failure = FailureDocument(error, options, exitCode);
        return new CallToolResult
        {
            IsError = true,
            StructuredContent = failure,
            Content = [new TextContentBlock { Text = McpJson.Text(failure) }],
        };
    }

    private static Error Redacted(Error error, McpConnectorOptions options) => error is ValidationError validation
        ? new ValidationError([.. validation.Errors.Select(inner => Redacted(inner, options))])
        : new Error(error.Code, options.Redact(error.Description), error.Type);
}
