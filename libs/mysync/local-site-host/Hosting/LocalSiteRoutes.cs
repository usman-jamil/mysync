using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http;
using MySync.Application.Session;
using MySync.Domain.Session;
using MySync.Domain.Sync;
using MySync.LocalSiteHost.Assets;
using MySync.LocalSiteHost.Events;
using MySync.LocalSiteHost.Json;
using SharedKernel;

namespace MySync.LocalSiteHost.Hosting;

/// <summary>
/// The routes of <c>mysync web</c> (CLAUDE.md §10g "API"), each a plain <see cref="RequestDelegate"/>
/// over <see cref="IFolderSession"/>: requests and responses through the source-generated
/// <see cref="LocalSiteJsonContext"/>, errors as the session's own <see cref="Error"/>, redacted.
/// <see cref="Table"/> is the whole list; a test checks the mapped endpoints are exactly it.
/// </summary>
internal sealed class LocalSiteRoutes(
    IFolderSession session,
    ILocalSiteAssetSource assets,
    EventPump pump,
    LocalSiteMapping mapping,
    DownloadRoute download,
    Action quit,
    CancellationToken stopping)
{
    /// <summary>The largest request body read: a 16 KiB note, JSON-escaped, fits with room to spare.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    /// <summary>How often an idle event stream gets a comment line, so nothing in between closes it.</summary>
    public static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(15);

    /// <summary>Every route the server maps: method, pattern.</summary>
    public static readonly IReadOnlyList<(string Method, string Pattern)> Table =
    [
        ("GET", "/"),
        ("GET", "/assets/{name}"),
        ("GET", "/api/state"),
        ("GET", "/api/events"),
        ("POST", "/api/rescan"),
        ("POST", "/api/sync"),
        ("POST", "/api/resolve"),
        ("GET", "/api/diff"),
        ("POST", "/api/push"),
        ("GET", "/api/publications"),
        ("POST", "/api/publish"),
        ("POST", "/api/unpublish"),
        ("GET", "/api/notes"),
        ("POST", "/api/notes"),
        ("POST", "/api/notes/delete"),
        ("GET", "/api/download"),
        ("POST", "/api/cancel"),
        ("POST", "/api/quit"),
    ];

    public RequestDelegate Handler(string method, string pattern) => (method, pattern) switch
    {
        ("GET", "/") => Index,
        ("GET", "/assets/{name}") => Asset,
        ("GET", "/api/state") => State,
        ("GET", "/api/events") => Events,
        ("POST", "/api/rescan") => Rescan,
        ("POST", "/api/sync") => Sync,
        ("POST", "/api/resolve") => Resolve,
        ("GET", "/api/diff") => Diff,
        ("POST", "/api/push") => Push,
        ("GET", "/api/publications") => Publications,
        ("POST", "/api/publish") => Publish,
        ("POST", "/api/unpublish") => Unpublish,
        ("GET", "/api/notes") => Notes,
        ("POST", "/api/notes") => AddNote,
        ("POST", "/api/notes/delete") => DeleteNote,
        ("GET", "/api/download") => download.HandleAsync,
        ("POST", "/api/cancel") => Cancel,
        ("POST", "/api/quit") => Quit,
        _ => throw new ArgumentOutOfRangeException(nameof(pattern), pattern, "Not a route of the local site."),
    };

    // ----- the page -----

    private Task Index(HttpContext context) => ServeAssetAsync(context, "index.html");

    private Task Asset(HttpContext context) => ServeAssetAsync(context, "assets/" + (context.Request.RouteValues["name"] as string ?? ""));

    /// <summary>The page's own files: revalidated by ETag (their names are fixed), never stored for other pages.</summary>
    private async Task ServeAssetAsync(HttpContext context, string path)
    {
        if (assets.Find(path) is not { } asset)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        string etag = "\"" + Convert.ToHexStringLower(SHA256.HashData(asset.Content.Span))[..32] + "\"";
        context.Response.Headers.CacheControl = "private, no-cache";
        context.Response.Headers.ETag = etag;
        if (string.Equals(context.Request.Headers.IfNoneMatch.ToString(), etag, StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        context.Response.ContentType = asset.ContentType;
        context.Response.ContentLength = asset.Content.Length;
        await context.Response.Body.WriteAsync(asset.Content, context.RequestAborted);
    }

    // ----- reads: never a scan, a write or (state, events) a storage call -----

    private Task State(HttpContext context) => JsonAsync(context, StatusCodes.Status200OK, pump.State(), LocalSiteJsonContext.Default.StateDto);

    /// <summary>Server-sent events: the snapshot first, then every event; a comment line every 15 seconds.</summary>
    private async Task Events(HttpContext context)
    {
        context.Response.ContentType = "text/event-stream; charset=utf-8";
        ChannelReader<ServerEvent> reader = pump.Subscribe();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping);
        try
        {
            await context.Response.Body.FlushAsync(linked.Token);
            while (true)
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
                wait.CancelAfter(KeepAlive);
                bool more;
                try
                {
                    more = await reader.WaitToReadAsync(wait.Token);
                }
                catch (OperationCanceledException) when (!linked.IsCancellationRequested)
                {
                    await context.Response.WriteAsync(": keep-alive\n\n", linked.Token);
                    await context.Response.Body.FlushAsync(linked.Token);
                    continue;
                }

                if (!more)
                {
                    return; // too slow, or stopping: the browser reconnects and gets the snapshot
                }

                while (reader.TryRead(out ServerEvent? next))
                {
                    await context.Response.WriteAsync($"event: {next.Type}\ndata: {next.Data}\n\n", linked.Token);
                }

                await context.Response.Body.FlushAsync(linked.Token);
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            // The page went away, or the server is stopping.
        }
        finally
        {
            pump.Unsubscribe(reader);
        }
    }

    private async Task Diff(HttpContext context)
    {
        if (QueryPath(context) is not { } path)
        {
            await ErrorAsync(context, WebErrors.InvalidRequest("Say which path: ?path=<path>."));
            return;
        }

        Result<Application.Conflicts.Diff.DiffResponse> diff = await session.DiffAsync(path, context.RequestAborted);
        await (diff.IsSuccess
            ? JsonAsync(context, StatusCodes.Status200OK, LocalSiteMapping.Diff(diff.Value), LocalSiteJsonContext.Default.DiffDto)
            : ErrorAsync(context, diff.Error));
    }

    private async Task Publications(HttpContext context)
    {
        Result<Application.Publishing.List.PublicationListResponse> list = await session.ListPublicationsAsync(context.RequestAborted);
        await (list.IsSuccess
            ? JsonAsync(context, StatusCodes.Status200OK, LocalSiteMapping.Publications(list.Value), LocalSiteJsonContext.Default.PublicationListDto)
            : ErrorAsync(context, list.Error));
    }

    private async Task Notes(HttpContext context)
    {
        Result<Application.Notes.List.NoteListResponse> list = await session.ListNotesAsync(context.RequestAborted);
        await (list.IsSuccess
            ? JsonAsync(context, StatusCodes.Status200OK, mapping.Notes(list.Value), LocalSiteJsonContext.Default.NoteListDto)
            : ErrorAsync(context, list.Error));
    }

    // ----- jobs: started at once, followed through the events -----

    private Task Rescan(HttpContext context) => StartedAsync(context, session.Rescan());

    private async Task Sync(HttpContext context)
    {
        if (await BodyAsync(context, LocalSiteJsonContext.Default.SyncRequest, new SyncRequest()) is { } request)
        {
            await StartedAsync(context, session.Sync(request.AllowMassDelete, request.NoDelete));
        }
    }

    private async Task Resolve(HttpContext context)
    {
        if (await BodyAsync(context, LocalSiteJsonContext.Default.ResolveRequest, null) is not { } request)
        {
            return;
        }

        KeepSide? keep = request.Keep?.ToUpperInvariant() switch
        {
            "LOCAL" => KeepSide.Local,
            "REMOTE" => KeepSide.Remote,
            _ => null,
        };
        IReadOnlyList<string> paths = request.Paths ?? [];
        if (keep is null || request.All == paths.Count > 0)
        {
            await ErrorAsync(context, WebErrors.InvalidRequest("Send \"keep\": \"local\" or \"remote\", with \"paths\" or \"all\": true (not both)."));
            return;
        }

        await StartedAsync(context, session.Resolve(paths, request.All, keep.Value));
    }

    private async Task Push(HttpContext context)
    {
        if (await BodyAsync(context, LocalSiteJsonContext.Default.PushRequest, null) is not { } request)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(request.Path) || string.IsNullOrWhiteSpace(request.Share))
        {
            await ErrorAsync(context, WebErrors.InvalidRequest("Send the item to push (\"path\") and the share it goes to (\"share\")."));
            return;
        }

        await StartedAsync(context, session.Push(request.Path, request.Share, request.Create));
    }

    private async Task Publish(HttpContext context)
    {
        if (await BodyAsync(context, LocalSiteJsonContext.Default.PublishRequest, new PublishRequest(null)) is { } request)
        {
            await StartedAsync(context, session.Publish(string.IsNullOrWhiteSpace(request.Title) ? null : request.Title));
        }
    }

    private async Task Unpublish(HttpContext context)
    {
        if (await BodyAsync(context, LocalSiteJsonContext.Default.UnpublishRequest, null) is not { } request)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(request.PublishId))
        {
            await ErrorAsync(context, WebErrors.InvalidRequest("Send the publication's ID (\"publishId\")."));
            return;
        }

        await StartedAsync(context, session.Unpublish(request.PublishId));
    }

    private Task Cancel(HttpContext context)
    {
        if (session.Running is not null)
        {
            pump.Cancelling();
        }

        session.Cancel();
        return JsonAsync(context, StatusCodes.Status202Accepted, new AcceptedDto(true), LocalSiteJsonContext.Default.AcceptedDto);
    }

    /// <summary>As the first Ctrl+C: a running job is cancelled safely; then the server stops (the CLI waits for the job).</summary>
    private async Task Quit(HttpContext context)
    {
        if (session.Running is not null)
        {
            pump.Cancelling();
        }

        session.Cancel();
        await JsonAsync(context, StatusCodes.Status202Accepted, new AcceptedDto(true), LocalSiteJsonContext.Default.AcceptedDto);
        await context.Response.CompleteAsync();
        quit();
    }

    // ----- notes: not jobs (allowed while one runs) -----

    private async Task AddNote(HttpContext context)
    {
        if (await BodyAsync(context, LocalSiteJsonContext.Default.NoteAddRequest, null) is not { } request)
        {
            return;
        }

        Result<Application.Notes.Add.AddNoteResponse> added = await session.AddNoteAsync(request.Text ?? "", context.RequestAborted);
        if (added.IsFailure)
        {
            await ErrorAsync(context, added.Error);
            return;
        }

        pump.Changed("notes", $"Added note {added.Value.Note.Id.ShortId}");
        await JsonAsync(
            context,
            StatusCodes.Status201Created,
            new NoteAddedDto(added.Value.ShareId.ToString(), added.Value.ShareName?.Value, LocalSiteMapping.Note(added.Value.Note)),
            LocalSiteJsonContext.Default.NoteAddedDto);
    }

    private async Task DeleteNote(HttpContext context)
    {
        if (await BodyAsync(context, LocalSiteJsonContext.Default.NoteDeleteRequest, null) is not { } request)
        {
            return;
        }

        Result<Application.Notes.Delete.DeleteNoteResponse> deleted = await session.DeleteNoteAsync(request.Id ?? "", context.RequestAborted);
        if (deleted.IsFailure)
        {
            await ErrorAsync(context, deleted.Error);
            return;
        }

        pump.Changed("notes", $"Deleted note {deleted.Value.Id.ShortId}");
        await JsonAsync(
            context,
            StatusCodes.Status200OK,
            new NoteDeletedDto(deleted.Value.ShareId.ToString(), deleted.Value.Id.Value, deleted.Value.Id.ShortId),
            LocalSiteJsonContext.Default.NoteDeletedDto);
    }

    // ----- helpers -----

    private Task StartedAsync(HttpContext context, Result started) => started.IsSuccess
        ? JsonAsync(context, StatusCodes.Status202Accepted, new AcceptedDto(true), LocalSiteJsonContext.Default.AcceptedDto)
        : ErrorAsync(context, started.Error);

    internal static string? QueryPath(HttpContext context)
    {
        string path = context.Request.Query["path"].ToString();
        return path.Length == 0 ? null : path;
    }

    /// <summary>
    /// A small JSON body, or <paramref name="empty"/> when there is none. Anything else is answered
    /// here (415, 413, 400) and <c>null</c> returned.
    /// </summary>
    private async Task<T?> BodyAsync<T>(HttpContext context, JsonTypeInfo<T> typeInfo, T? empty)
        where T : class
    {
        HttpRequest request = context.Request;
        bool hasBody = request.ContentLength is > 0 || request.ContentLength is null && request.Headers.TransferEncoding.Count > 0;
        if (!hasBody)
        {
            if (empty is null)
            {
                await ErrorAsync(context, WebErrors.InvalidRequest("This request needs a JSON body."));
            }

            return empty;
        }

        if (!IsJson(request.ContentType))
        {
            await ErrorAsync(context, WebErrors.InvalidRequest("Send JSON (Content-Type: application/json)."), StatusCodes.Status415UnsupportedMediaType);
            return null;
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            await ErrorAsync(context, WebErrors.InvalidRequest("The request is too large."), StatusCodes.Status413PayloadTooLarge);
            return null;
        }

        byte[] buffer = new byte[MaxBodyBytes + 1];
        int length = 0;
        try
        {
            int read;
            while (length < buffer.Length && (read = await request.Body.ReadAsync(buffer.AsMemory(length), context.RequestAborted)) > 0)
            {
                length += read;
            }
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException)
        {
            await ErrorAsync(context, WebErrors.InvalidRequest("The request is too large."), StatusCodes.Status413PayloadTooLarge);
            return null;
        }

        if (length > MaxBodyBytes)
        {
            await ErrorAsync(context, WebErrors.InvalidRequest("The request is too large."), StatusCodes.Status413PayloadTooLarge);
            return null;
        }

        try
        {
            T? value = JsonSerializer.Deserialize(buffer.AsSpan(0, length), typeInfo);
            if (value is null)
            {
                await ErrorAsync(context, WebErrors.InvalidRequest("The request body is empty JSON."));
            }

            return value;
        }
        catch (JsonException)
        {
            await ErrorAsync(context, WebErrors.InvalidRequest("The request body isn't valid JSON of the expected shape."));
            return null;
        }
    }

    private static bool IsJson(string? contentType) =>
        contentType is not null
        && (contentType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            || contentType.StartsWith("application/json;", StringComparison.OrdinalIgnoreCase));

    internal Task ErrorAsync(HttpContext context, Error error, int? status = null) =>
        JsonAsync(context, status ?? StatusOf(error), new ErrorEnvelope(mapping.Error(error)), LocalSiteJsonContext.Default.ErrorEnvelope);

    /// <summary>The status for an error: its type decides; <c>Session.Busy</c> is a 409 like any conflict.</summary>
    internal static int StatusOf(Error error) => error.Type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.Problem => StatusCodes.Status422UnprocessableEntity,
        _ => StatusCodes.Status500InternalServerError,
    };

    internal static async Task JsonAsync<T>(HttpContext context, int status, T value, JsonTypeInfo<T> typeInfo)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(context.Response.Body, value, typeInfo, context.RequestAborted);
    }
}
