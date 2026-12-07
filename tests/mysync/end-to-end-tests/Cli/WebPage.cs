using System.Net;
using System.Text;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>
/// Plays <c>mysync web</c>'s page against a running server: opens the printed link (the token is traded
/// for the session cookie and a redirect, CLAUDE.md §10g), then sends what the page sends: the cookie
/// on every request, and on a POST the page's <c>Origin</c> and <c>X-MySync: 1</c>.
/// </summary>
internal sealed class WebPage : IDisposable
{
    private readonly HttpClientHandler _handler;
    private readonly HttpClient _client;

    private WebPage(HttpClientHandler handler, HttpClient client, string origin)
    {
        _handler = handler;
        _client = client;
        Origin = origin;
    }

    public string Origin { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Opens the link as a browser would: the token answered with a cookie and a redirect to <c>/</c>, which then loads.</summary>
    public static async Task<WebPage> OpenAsync(string url)
    {
        Uri link = new(url);
        string origin = link.GetLeftPart(UriPartial.Authority);
        HttpClientHandler handler = new() { CookieContainer = new CookieContainer(), AllowAutoRedirect = false, CheckCertificateRevocationList = true };
        HttpClient client = new(handler) { BaseAddress = new Uri(origin) };
        WebPage page = new(handler, client, origin);

        using HttpResponseMessage exchanged = await client.GetAsync(link, Ct);
        exchanged.StatusCode.ShouldBe(HttpStatusCode.SeeOther);
        exchanged.Headers.Location!.ToString().ShouldBe("/");
        handler.CookieContainer.GetCookies(link).Count.ShouldBe(1);

        using HttpResponseMessage index = await client.GetAsync("/", Ct);
        index.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await index.Content.ReadAsStringAsync(Ct)).ShouldContain("<script type=\"module\"");
        return page;
    }

    public async Task<JsonElement> GetJsonAsync(string path)
    {
        using HttpResponseMessage response = await _client.GetAsync(path, Ct);
        string body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        using var json = JsonDocument.Parse(body);
        return json.RootElement.Clone();
    }

    public Task<JsonElement> StateAsync() => GetJsonAsync("/api/state");

    public async Task<HttpResponseMessage> PostAsync(string path, object? body = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, path);
        request.Headers.Add("Origin", Origin);
        request.Headers.Add("X-MySync", "1");
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions.Web), Encoding.UTF8, "application/json");
        }

        return await _client.SendAsync(request, Ct);
    }

    /// <summary>A POST that must be accepted (202, a job started, or 200).</summary>
    public async Task<JsonElement> PostOkAsync(string path, object? body = null)
    {
        using HttpResponseMessage response = await PostAsync(path, body);
        string text = await response.Content.ReadAsStringAsync(Ct);
        ((int)response.StatusCode).ShouldBeInRange(200, 202, text);
        using var json = JsonDocument.Parse(text);
        return json.RootElement.Clone();
    }

    /// <summary>A POST that must be refused with this error code.</summary>
    public async Task<JsonElement> PostRefusedAsync(string path, object? body, string code)
    {
        using HttpResponseMessage response = await PostAsync(path, body);
        string text = await response.Content.ReadAsStringAsync(Ct);
        ((int)response.StatusCode).ShouldBeGreaterThanOrEqualTo(400, text);
        using var json = JsonDocument.Parse(text);
        JsonElement error = json.RootElement.GetProperty("error").Clone();
        error.GetProperty("code").GetString().ShouldBe(code, text);
        return error;
    }

    public async Task<byte[]> DownloadAsync(string path)
    {
        using HttpResponseMessage response = await _client.GetAsync($"/api/download?path={Uri.EscapeDataString(path)}", Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        response.Content.Headers.ContentDisposition!.DispositionType.ShouldBe("attachment");
        return await response.Content.ReadAsByteArrayAsync(Ct);
    }

    /// <summary>Opens <c>/api/events</c> as the page's <c>EventSource</c> does.</summary>
    public async Task<WebEvents> EventsAsync()
    {
        HttpResponseMessage response = await _client.GetAsync("/api/events", HttpCompletionOption.ResponseHeadersRead, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/event-stream");
        return new WebEvents(response, await response.Content.ReadAsStreamAsync(Ct));
    }

    /// <summary>The status's entry for a path, or <c>null</c>.</summary>
    public static JsonElement? Entry(JsonElement state, string path)
    {
        foreach (JsonElement entry in state.GetProperty("status").GetProperty("entries").EnumerateArray())
        {
            if (entry.GetProperty("path").GetString() == path)
            {
                return entry;
            }
        }

        return null;
    }

    public static string? StatusOf(JsonElement state, string path) => Entry(state, path)?.GetProperty("status").GetString();

    public void Dispose()
    {
        _client.Dispose();
        _handler.Dispose();
    }

    private static class JsonOptions
    {
        public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    }
}

/// <summary>One server-sent event.</summary>
internal sealed record WebEvent(string Type, JsonElement Data)
{
    public string? Kind => Data.TryGetProperty("event", out JsonElement e) ? e.GetString() : null;

    public string? JobKind => Data.TryGetProperty("job", out JsonElement job) ? job.GetProperty("kind").GetString() : null;
}

/// <summary>Reads <c>text/event-stream</c>, keeping every event it has read.</summary>
internal sealed class WebEvents(HttpResponseMessage response, Stream body) : IAsyncDisposable
{
    private readonly StreamReader _reader = new(body, Encoding.UTF8);

    public List<WebEvent> Seen { get; } = [];

    public async Task<WebEvent> NextAsync(TimeSpan timeout)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        wait.CancelAfter(timeout);
        string? type = null;
        StringBuilder data = new();
        while (true)
        {
            string line = await _reader.ReadLineAsync(wait.Token) ?? throw new EndOfStreamException("The event stream ended.");
            if (line.Length == 0)
            {
                if (type is not null)
                {
                    using var json = JsonDocument.Parse(data.ToString());
                    WebEvent next = new(type, json.RootElement.Clone());
                    Seen.Add(next);
                    return next;
                }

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

    /// <summary>The <c>job</c> event that ends a job of this kind (finished, failed or cancelled).</summary>
    public async Task<WebEvent> JobEndedAsync(string kind, TimeSpan? timeout = null)
    {
        DateTime until = DateTime.UtcNow + (timeout ?? TimeSpan.FromMinutes(3));
        while (true)
        {
            TimeSpan left = until - DateTime.UtcNow;
            left.ShouldBeGreaterThan(TimeSpan.Zero, $"No end of a {kind} job; seen: {string.Join(", ", Seen.Select(e => $"{e.Type}:{e.Kind}:{e.JobKind}"))}");
            WebEvent next = await NextAsync(left);
            if (next.Type == "job" && next.JobKind == kind && next.Kind is "finished" or "failed" or "cancelled")
            {
                return next;
            }
        }
    }

    /// <summary>A job of this kind that finished (not failed or cancelled); its <c>result</c>.</summary>
    public async Task<JsonElement> JobFinishedAsync(string kind)
    {
        WebEvent ended = await JobEndedAsync(kind);
        ended.Kind.ShouldBe("finished", ended.Data.ToString());
        return ended.Data.GetProperty("result");
    }

    /// <summary>The next <c>job</c> start of this kind.</summary>
    public async Task JobStartedAsync(string kind)
    {
        while (true)
        {
            WebEvent next = await NextAsync(TimeSpan.FromMinutes(1));
            if (next.Type == "job" && next.JobKind == kind && next.Kind == "started")
            {
                return;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _reader.Dispose();
        response.Dispose();
        await Task.CompletedTask;
    }
}
