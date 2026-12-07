using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using MySync.Application.Session;
using MySync.Application.Session.ShareFiles;
using MySync.Domain.Session;
using SharedKernel;

namespace MySync.LocalSiteHost.Hosting;

/// <summary>
/// <c>GET /api/download?path=</c> (CLAUDE.md §10g "The download route"): the share's version of one
/// file, always as an attachment the browser saves, never as a page in this origin. The bytes are
/// checked while they stream; a mismatch aborts the connection before the last bytes are sent, so a
/// wrong file never arrives complete.
/// </summary>
internal sealed partial class DownloadRoute(IFolderSession session, Func<LocalSiteRoutes> routes, ILogger logger) : IDisposable
{
    /// <summary>Downloads that may run at once; more is a 429.</summary>
    public const int MaxConcurrent = 4;

    private const int BufferSize = 81920;

    private readonly SemaphoreSlim _slots = new(MaxConcurrent, MaxConcurrent);

    public async Task HandleAsync(HttpContext context)
    {
        if (LocalSiteRoutes.QueryPath(context) is not { } path)
        {
            await routes().ErrorAsync(context, WebErrors.InvalidRequest("Say which file: ?path=<path in the share>."));
            return;
        }

        if (!await _slots.WaitAsync(0, context.RequestAborted))
        {
            await routes().ErrorAsync(context, WebErrors.TooManyDownloads(MaxConcurrent), StatusCodes.Status429TooManyRequests);
            return;
        }

        try
        {
            Result<ShareFileContent> opened = await session.OpenShareFileAsync(path, context.RequestAborted);
            if (opened.IsFailure)
            {
                await routes().ErrorAsync(context, opened.Error);
                return;
            }

            await using ShareFileContent file = opened.Value;
            await StreamAsync(context, file);
        }
        finally
        {
            _slots.Release();
        }
    }

    private async Task StreamAsync(HttpContext context, ShareFileContent file)
    {
        HttpResponse response = context.Response;
        response.ContentType = "application/octet-stream";
        response.ContentLength = file.Size;
        response.Headers.ContentDisposition = ContentDisposition(file.Name);
        response.Headers.ContentSecurityPolicy = "sandbox";
        response.Headers.XContentTypeOptions = "nosniff";

        // Each chunk is written only once the next read has succeeded, and the stream checks the hash on
        // the read that ends it: so a mismatch is found while the last chunk is still held back.
        byte[] current = new byte[BufferSize];
        byte[] next = new byte[BufferSize];
        try
        {
            int held = await file.Content.ReadAsync(current, context.RequestAborted);
            while (held > 0)
            {
                int read = await file.Content.ReadAsync(next, context.RequestAborted);
                await response.Body.WriteAsync(current.AsMemory(0, held), context.RequestAborted);
                (current, next) = (next, current);
                held = read;
            }
        }
        catch (IOException exception)
        {
            LogAborted(logger, file.Path, exception.Message);
            context.Abort();
        }
    }

    /// <summary>
    /// <c>attachment</c> with the file's own name (RFC 6266: <c>filename*=UTF-8''</c>, percent-encoded),
    /// and an ASCII <c>filename</c> for old clients. Separators and control characters are removed.
    /// </summary>
    internal static string ContentDisposition(string name)
    {
        StringBuilder clean = new(name.Length);
        foreach (char c in name)
        {
            if (c is not ('/' or '\\') && !char.IsControl(c))
            {
                clean.Append(c);
            }
        }

        string safe = clean.ToString().Trim();
        if (safe.Length == 0 || safe is "." or "..")
        {
            safe = "download";
        }

        StringBuilder ascii = new(safe.Length);
        foreach (char c in safe)
        {
            ascii.Append(c is >= ' ' and < (char)0x7F and not ('"' or '%' or ';') ? c : '_');
        }

        return string.Create(CultureInfo.InvariantCulture, $"attachment; filename=\"{ascii}\"; filename*=UTF-8''{Rfc5987(safe)}");
    }

    private static string Rfc5987(string value)
    {
        StringBuilder encoded = new();
        foreach (byte b in Encoding.UTF8.GetBytes(value))
        {
            bool attrChar = b is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9'
                or (byte)'!' or (byte)'#' or (byte)'$' or (byte)'&' or (byte)'+' or (byte)'-' or (byte)'.' or (byte)'^' or (byte)'_' or (byte)'`' or (byte)'|' or (byte)'~';
            if (attrChar)
            {
                encoded.Append((char)b);
            }
            else
            {
                encoded.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return encoded.ToString();
    }

    public void Dispose() => _slots.Dispose();

    [LoggerMessage(Level = LogLevel.Warning, Message = "web: the download of {Path} was stopped: {Reason}")]
    private static partial void LogAborted(ILogger logger, string path, string reason);
}
