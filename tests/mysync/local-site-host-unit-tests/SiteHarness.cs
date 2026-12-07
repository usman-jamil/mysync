using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MySync.LocalSiteHost.Assets;
using MySync.LocalSiteHost.Hosting;
using Shouldly;
using Xunit;

namespace MySync.LocalSiteHost.UnitTests;

/// <summary>
/// A real <see cref="LocalSiteServer"/> on a free port over one machine's session, and an
/// <see cref="HttpClient"/> playing the page: the session cookie, the page's Origin and <c>X-MySync: 1</c>.
/// </summary>
internal sealed class SiteHarness : IAsyncDisposable
{
    public const string Token = "test-token-0123456789abcdefghijklmnopqrstuvw";

    private readonly SocketsHttpHandler _pageHandler = new() { UseCookies = false, AllowAutoRedirect = false };
    private readonly SocketsHttpHandler _anonymousHandler = new() { UseCookies = false, AllowAutoRedirect = false };
    private readonly HttpClient _page;

    private SiteHarness(LocalSiteServer server, RecordingLoggerFactory logs)
    {
        Server = server;
        Logs = logs;
        _page = new HttpClient(_pageHandler, disposeHandler: false) { BaseAddress = new Uri(server.Origin) };
        _page.DefaultRequestHeaders.Add("Cookie", $"mysync-{server.Port}={Token}");
        Anonymous = new HttpClient(_anonymousHandler, disposeHandler: false) { BaseAddress = new Uri(server.Origin) };
    }

    public LocalSiteServer Server { get; }

    public RecordingLoggerFactory Logs { get; }

    /// <summary>No cookie, no Origin, no custom header.</summary>
    public HttpClient Anonymous { get; }

    public string Origin => Server.Origin;

    public static async Task<SiteHarness> StartAsync(WebMachine machine, ILocalSiteAssetSource? assets = null, int port = 0)
    {
        RecordingLoggerFactory logs = new();
        LocalSiteSettings settings = new(
            machine.Session,
            assets ?? new TestAssets(),
            logs,
            text => text.Replace("AccountKey=secret", "AccountKey=***", StringComparison.Ordinal),
            new LocalSiteOptions(port, machine.Folder.RootPath, null, null, "1.2.3-test"));
        LocalSiteServer server = (await LocalSiteServer.StartAsync(settings, SessionToken.Of(Token), TestContext.Current.CancellationToken)).Value;
        return new SiteHarness(server, logs);
    }

    public Task<HttpResponseMessage> GetAsync(string path) => _page.GetAsync(path, TestContext.Current.CancellationToken);

    public async Task<JsonElement> GetJsonAsync(string path)
    {
        using HttpResponseMessage response = await GetAsync(path);
        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement.Clone();
    }

    public async Task<HttpResponseMessage> PostAsync(string path, string? json = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, path);
        request.Headers.Add("Origin", Origin);
        request.Headers.Add("X-MySync", "1");
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return await _page.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>A GET that returns as soon as the headers are in, so the body can be read as it streams.</summary>
    public async Task<HttpResponseMessage> GetStreamingAsync(string path)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        return await _page.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);
    }

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption option = HttpCompletionOption.ResponseContentRead) =>
        _page.SendAsync(request, option, TestContext.Current.CancellationToken);

    /// <summary>Opens <c>/api/events</c> as the page's <c>EventSource</c> would.</summary>
    public async Task<EventStream> EventsAsync()
    {
        HttpResponseMessage response = await _page.GetAsync("/api/events", HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/event-stream");
        return new EventStream(response, await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken));
    }

    public async ValueTask DisposeAsync()
    {
        _page.Dispose();
        Anonymous.Dispose();
        _pageHandler.Dispose();
        _anonymousHandler.Dispose();
        await Server.DisposeAsync();
    }

    private sealed class TestAssets : ILocalSiteAssetSource
    {
        private readonly Dictionary<string, LocalSiteAsset> _assets = new(StringComparer.Ordinal)
        {
            ["index.html"] = new("index.html", "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<!doctype html><title>mysync</title><script type=\"module\" src=\"./assets/app.js\"></script>")),
            ["assets/app.js"] = new("assets/app.js", "text/javascript; charset=utf-8", Encoding.UTF8.GetBytes("console.log('page');")),
            ["assets/app.css"] = new("assets/app.css", "text/css; charset=utf-8", Encoding.UTF8.GetBytes("body{}")),
        };

        public bool IsPlaceholder => false;

        public LocalSiteAsset? Find(string path) => _assets.GetValueOrDefault(path);
    }
}

/// <summary>One server-sent event as the page reads it.</summary>
internal sealed record SiteEvent(string Type, JsonElement Data);

/// <summary>Reads <c>text/event-stream</c>: <c>event:</c> and <c>data:</c> lines, a blank line ends one; comments skipped.</summary>
internal sealed class EventStream(HttpResponseMessage response, Stream body) : IAsyncDisposable
{
    private readonly StreamReader _reader = new(body, Encoding.UTF8);

    public async Task<SiteEvent> NextAsync(TimeSpan? timeout = null)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancel.CancelAfter(timeout ?? TimeSpan.FromSeconds(10));
        string? type = null;
        var data = new StringBuilder();
        while (true)
        {
            string? line = await _reader.ReadLineAsync(cancel.Token) ?? throw new EndOfStreamException("The event stream ended.");
            if (line.Length == 0)
            {
                if (type is not null)
                {
                    return new SiteEvent(type, JsonDocument.Parse(data.ToString()).RootElement.Clone());
                }

                continue;
            }

            if (line.StartsWith(':'))
            {
                continue;
            }

            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                type = line["event: ".Length..];
            }
            else if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                data.Append(line["data: ".Length..]);
            }
        }
    }

    /// <summary>The next event of this type, skipping others.</summary>
    public async Task<SiteEvent> NextAsync(string type, Func<SiteEvent, bool>? where = null)
    {
        while (true)
        {
            SiteEvent next = await NextAsync();
            if (next.Type == type && (where is null || where(next)))
            {
                return next;
            }
        }
    }

    /// <summary>The <c>job</c> event that ends a job of this kind.</summary>
    public Task<SiteEvent> JobEndedAsync(string kind) =>
        NextAsync("job", e => e.Data.GetProperty("job").GetProperty("kind").GetString() == kind && e.Data.GetProperty("event").GetString() != "started");

    public async ValueTask DisposeAsync()
    {
        _reader.Dispose();
        response.Dispose();
        await Task.CompletedTask;
    }
}

/// <summary>Every log line, formatted, at every level.</summary>
internal sealed class RecordingLoggerFactory : ILoggerFactory
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private sealed class Logger(RecordingLoggerFactory factory, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            factory.Lines.Enqueue(string.Create(CultureInfo.InvariantCulture, $"{logLevel} {category}: {formatter(state, exception)} {exception}"));
    }
}

/// <summary>A download that waits until it is released (or cancelled): holds a sync mid-download, or a download open.</summary>
internal sealed class HeldStream(byte[] bytes, TaskCompletionSource started, Task release) : Stream
{
    private readonly MemoryStream _inner = new(bytes, writable: false);

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => bytes.Length;

    public override long Position { get => _inner.Position; set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        started.TrySetResult();
        await release.WaitAsync(cancellationToken);
        return await _inner.ReadAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count)
    {
        started.TrySetResult();
        release.Wait();
        return _inner.Read(buffer, offset, count);
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }
}

internal static class Json
{
    public static string Kind(this SiteEvent e) => e.Data.GetProperty("event").GetString()!;

    public static MediaTypeHeaderValue? Type(this HttpResponseMessage response) => response.Content.Headers.ContentType;
}
