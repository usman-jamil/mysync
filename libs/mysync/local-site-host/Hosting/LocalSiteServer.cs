using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySync.Application.Session;
using MySync.Domain.Session;
using MySync.LocalSiteHost.Assets;
using MySync.LocalSiteHost.Events;
using MySync.LocalSiteHost.Json;
using SharedKernel;

namespace MySync.LocalSiteHost.Hosting;

/// <summary>What the server shows before the first rescan, and where it listens.</summary>
/// <param name="Port">0 for a free port the OS picks.</param>
public sealed record LocalSiteOptions(int Port, string FolderPath, string? ShareId, string? ShareName, string MysyncVersion);

/// <summary>What the server is built from: the CLI's session, page, logging and redaction.</summary>
public sealed record LocalSiteSettings(
    IFolderSession Session,
    ILocalSiteAssetSource Assets,
    ILoggerFactory Loggers,
    Func<string, string> Redact,
    LocalSiteOptions Options,
    TimeProvider? Time = null);

/// <summary>
/// <c>mysync web</c>'s server (CLAUDE.md §10g): Kestrel on 127.0.0.1 only, HTTP/1.1, the security
/// middleware in front of every route, and one event pump reading the session. Started by
/// <see cref="StartAsync"/>; the CLI waits for Ctrl+C or <see cref="QuitRequested"/>, then disposes it.
/// </summary>
public sealed class LocalSiteServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly SessionToken _token;
    private readonly CancellationTokenSource _stopping;
    private readonly TaskCompletionSource _quit;
    private readonly DownloadRoute _download;
    private readonly Task _pump;
    private bool _disposed;

    private LocalSiteServer(WebApplication app, SessionToken token, CancellationTokenSource stopping, TaskCompletionSource quit, DownloadRoute download, Task pump, int port)
    {
        _app = app;
        _token = token;
        _stopping = stopping;
        _quit = quit;
        _download = download;
        _pump = pump;
        Port = port;
    }

    /// <summary>The port it listens on (the OS's choice when <see cref="LocalSiteOptions.Port"/> was 0).</summary>
    public int Port { get; }

    /// <summary><c>http://127.0.0.1:&lt;port&gt;</c>.</summary>
    public string Origin => SecurityMiddleware.OriginOf(Port);

    /// <summary>The link to open, with the token: printed once, never logged.</summary>
    public string Url => $"{Origin}/?t={_token.Value}";

    /// <summary>Completes when the page's Quit was pressed (after the running job was asked to cancel).</summary>
    public Task QuitRequested => _quit.Task;

    /// <summary>The routes actually mapped, as <c>METHOD /pattern</c>: for the test that keeps them to <see cref="LocalSiteRoutes.Table"/>.</summary>
    internal IReadOnlyList<string> MappedEndpoints() =>
    [
        .. ((IEndpointRouteBuilder)_app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => $"{method} {endpoint.RoutePattern.RawText}")),
    ];

    public static Task<Result<LocalSiteServer>> StartAsync(LocalSiteSettings settings, CancellationToken cancellationToken) =>
        StartAsync(settings, SessionToken.New(), cancellationToken);

    internal static async Task<Result<LocalSiteServer>> StartAsync(LocalSiteSettings settings, SessionToken token, CancellationToken cancellationToken)
    {
        LocalSiteOptions options = settings.Options;
        TimeProvider time = settings.Time ?? TimeProvider.System;
#pragma warning disable CA2000 // Wraps the CLI's factory; disposing it does nothing.
        var loggers = new LocalSiteLoggerFactory(settings.Loggers);
#pragma warning restore CA2000
        ILogger logger = loggers.CreateLogger("MySync.LocalSiteHost");

        WebApplicationBuilder builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ILoggerFactory>(loggers);
        builder.Services.AddRoutingCore();
        builder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(host => host.ShutdownTimeout = TimeSpan.FromSeconds(2));
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = LocalSiteRoutes.MaxBodyBytes;
            kestrel.Listen(IPAddress.Loopback, options.Port, listen => listen.Protocols = HttpProtocols.Http1);
        });

        WebApplication app = builder.Build();
        var stopping = new CancellationTokenSource();
        var quit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mapping = new LocalSiteMapping(settings.Redact);
        var pump = new EventPump(settings.Session, mapping, new ShareInfoDto(options.ShareId, options.ShareName, options.FolderPath, options.MysyncVersion), time);
        LocalSiteRoutes? routes = null;
        var download = new DownloadRoute(settings.Session, () => routes!, logger);
        routes = new LocalSiteRoutes(settings.Session, settings.Assets, pump, mapping, download, () => quit.TrySetResult(), stopping.Token);

        var security = new SecurityMiddleware(token, logger);
        app.Use(next => context => security.InvokeAsync(context, next));
        app.UseRouting();
        foreach ((string method, string pattern) in LocalSiteRoutes.Table)
        {
            app.MapMethods(pattern, [method], routes.Handler(method, pattern));
        }

        try
        {
            await app.StartAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or AddressInUseException)
        {
            download.Dispose();
            await DisposeQuietlyAsync(app, stopping);
            return Result.Failure<LocalSiteServer>(exception is AddressInUseException || exception.InnerException is AddressInUseException
                ? WebErrors.PortInUse(options.Port)
                : WebErrors.CannotListen(options.Port, exception.Message));
        }

        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var pumping = Task.Run(() => pump.RunAsync(stopping.Token), CancellationToken.None);
        return new LocalSiteServer(app, token, stopping, quit, download, pumping, new Uri(address).Port);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _stopping.CancelAsync();
        await _app.StopAsync(CancellationToken.None);
        await _pump;
        await _app.DisposeAsync();
        _download.Dispose();
        _stopping.Dispose();
    }

    private static async Task DisposeQuietlyAsync(WebApplication app, CancellationTokenSource stopping)
    {
        await app.DisposeAsync();
        stopping.Dispose();
    }
}
