using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace MySync.LocalSiteHost.Hosting;

/// <summary>
/// Every request passes here first (CLAUDE.md §10g "Security"): the headers every response carries,
/// the Host check (DNS rebinding), the token exchange, the session cookie, and the Origin plus custom
/// header on every POST (cross-site requests). Nothing is routed until all of them pass.
/// </summary>
internal sealed partial class SecurityMiddleware(SessionToken token, ILogger logger)
{
    /// <summary>The publication page's policy plus <c>connect-src 'self'</c> for the API and the events.</summary>
    public const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; font-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    public const string CustomHeader = "X-MySync";

    private const string TokenParameter = "t";

    /// <summary>The cookie's name carries the port: cookies ignore ports, and two folders' servers mustn't share one.</summary>
    public static string CookieName(int port) => string.Create(CultureInfo.InvariantCulture, $"mysync-{port}");

    public static string OriginOf(int port) => string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}");

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        HttpRequest request = context.Request;
        HttpResponse response = context.Response;
        int port = context.Connection.LocalPort;
        LogRequest(logger, request.Method, request.Path.Value ?? "");

        response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers.CacheControl = "no-store";

        if (!string.Equals(request.Headers.Host.ToString(), string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{port}"), StringComparison.Ordinal))
        {
            await PlainAsync(response, StatusCodes.Status400BadRequest, "This server only answers to its own address, 127.0.0.1.");
            return;
        }

        if (HttpMethods.IsGet(request.Method) && request.Path == "/" && request.Query.ContainsKey(TokenParameter))
        {
            await ExchangeAsync(context, port);
            return;
        }

        if (!token.Matches(request.Cookies[CookieName(port)]))
        {
            await PlainAsync(response, StatusCodes.Status401Unauthorized, "Open this page with the link mysync web printed in the terminal.");
            return;
        }

        if (HttpMethods.IsPost(request.Method)
            && (!string.Equals(request.Headers.Origin.ToString(), OriginOf(port), StringComparison.Ordinal)
                || !string.Equals(request.Headers[CustomHeader].ToString(), "1", StringComparison.Ordinal)))
        {
            await PlainAsync(response, StatusCodes.Status403Forbidden, "Refused: this request didn't come from the mysync page.");
            return;
        }

        await next(context);
    }

    /// <summary><c>GET /?t=…</c>: the right token sets the cookie and sends the browser to <c>/</c>, so the token leaves the address bar.</summary>
    private async Task ExchangeAsync(HttpContext context, int port)
    {
        if (!token.Matches(context.Request.Query[TokenParameter].ToString()))
        {
            await PlainAsync(context.Response, StatusCodes.Status401Unauthorized, "This link isn't valid (mysync web makes a new one every time it starts). Use the link it printed in the terminal.");
            return;
        }

        context.Response.Cookies.Append(CookieName(port), token.Value, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Secure = false, // plain http on loopback: a Secure cookie wouldn't be sent back
            IsEssential = true,
        });
        context.Response.StatusCode = StatusCodes.Status303SeeOther;
        context.Response.Headers.Location = "/";
    }

    internal static Task PlainAsync(HttpResponse response, int status, string text)
    {
        response.StatusCode = status;
        response.ContentType = "text/plain; charset=utf-8";
        return response.WriteAsync(text, Encoding.UTF8);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "web: {Method} {Path}")]
    private static partial void LogRequest(ILogger logger, string method, string path);
}
