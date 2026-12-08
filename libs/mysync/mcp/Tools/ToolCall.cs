using Microsoft.Extensions.DependencyInjection;
using MySync.Application.Abstractions.FileSystem;
using MySync.Application.Abstractions.Messaging;
using MySync.Domain.Shares;
using MySync.Mcp.Jobs;
using SharedKernel;

namespace MySync.Mcp.Tools;

/// <summary>One call of one tool: its arguments, the connector's options, and the handlers of the scope it runs in.</summary>
internal sealed class ToolCall(
    string tool,
    ToolArguments arguments,
    McpConnectorOptions options,
    IServiceProvider services,
    IServiceProvider root,
    JobManager jobs,
    Func<JobProgressJson, CancellationToken, ValueTask>? notifyProgress)
{
    /// <summary>The tool's name.</summary>
    public string Tool { get; } = tool;

    public JobManager Jobs { get; } = jobs;

    /// <summary>The connector's own services: a job outlives this call's scope, so it makes its own from these.</summary>
    public IServiceProvider Root { get; } = root;

    /// <summary>Sends a progress notification; <c>null</c> when the client sent no progress token.</summary>
    public Func<JobProgressJson, CancellationToken, ValueTask>? NotifyProgress { get; } = notifyProgress;

    public ILocalBrowser Browser => Services.GetRequiredService<ILocalBrowser>();

    /// <summary>A share argument (a name or an ID), parsed as every command parses one.</summary>
    public Result<ShareReference> Share(string name)
    {
        Result<string> typed = Arguments.RequiredString(name);
        return typed.IsSuccess ? ShareReference.Parse(typed.Value) : Result.Failure<ShareReference>(typed.Error);
    }

    /// <summary>A local path argument through the one resolver: canonical, inside an allowed folder, not mysync's own.</summary>
    public Result<CanonicalPath> LocalPath(string name)
    {
        Result<string> typed = Arguments.RequiredString(name);
        return typed.IsSuccess ? Options.Allowed.Check(Browser, typed.Value) : Result.Failure<CanonicalPath>(typed.Error);
    }

    /// <summary>A list of local paths, each through the one resolver.</summary>
    public Result<IReadOnlyList<CanonicalPath>> LocalPaths(string name)
    {
        Result<IReadOnlyList<string>> typed = Arguments.OptionalStrings(name);
        if (typed.IsFailure)
        {
            return Result.Failure<IReadOnlyList<CanonicalPath>>(typed.Error);
        }

        List<CanonicalPath> paths = [];
        foreach (string path in typed.Value)
        {
            Result<CanonicalPath> checkedPath = Options.Allowed.Check(Browser, path);
            if (checkedPath.IsFailure)
            {
                return Result.Failure<IReadOnlyList<CanonicalPath>>(checkedPath.Error);
            }

            paths.Add(checkedPath.Value);
        }

        return paths;
    }

    public ToolArguments Arguments { get; } = arguments;

    public McpConnectorOptions Options { get; } = options;

    public IServiceProvider Services { get; } = services;

    public Task<Result<TResponse>> QueryAsync<TQuery, TResponse>(TQuery query, CancellationToken cancellationToken)
        where TQuery : IQuery<TResponse> =>
        QueryAsync<TQuery, TResponse>(Services, query, cancellationToken);

    /// <summary>A query run with other services (a folder's, <see cref="Application.Abstractions.Composition.IFolderScopes"/>).</summary>
    public static Task<Result<TResponse>> QueryAsync<TQuery, TResponse>(IServiceProvider services, TQuery query, CancellationToken cancellationToken)
        where TQuery : IQuery<TResponse> =>
        services.GetRequiredService<IQueryHandler<TQuery, TResponse>>().Handle(query, cancellationToken);

    public Task<Result<TResponse>> CommandAsync<TCommand, TResponse>(TCommand command, CancellationToken cancellationToken)
        where TCommand : ICommand<TResponse> =>
        CommandAsync<TCommand, TResponse>(Services, command, cancellationToken);

    /// <summary>A command run with other services (a job's scope, a folder's).</summary>
    public static Task<Result<TResponse>> CommandAsync<TCommand, TResponse>(IServiceProvider services, TCommand command, CancellationToken cancellationToken)
        where TCommand : ICommand<TResponse> =>
        services.GetRequiredService<ICommandHandler<TCommand, TResponse>>().Handle(command, cancellationToken);
}
