using System.Globalization;
using MySync.Domain.Paths;
using SharedKernel;

namespace MySync.Domain.Session;

/// <summary>Why the folder session (<c>mysync tui</c>) didn't start a job (CLAUDE.md §10d).</summary>
public static class SessionErrors
{
    /// <summary>One job at a time.</summary>
    public static Error Busy(string job) => Error.Conflict(
        "Session.Busy",
        $"Wait for the {job} to finish, or cancel it.");

    /// <summary>Pushing into the share this folder syncs with: that is what Sync is for.</summary>
    public static Error PushToOwnShare(string share) => Error.Validation(
        "Session.PushToOwnShare",
        $"This folder already syncs with {share}. Choose another share, or use Sync.");

    /// <summary>The item only exists in the share, or was deleted here.</summary>
    public static Error NothingOnDisk(string path) => Error.Validation(
        "Session.NothingOnDisk",
        $"Nothing on disk to push for '{PathErrors.Display(path)}'.");

    /// <summary>Getting the share's version of a file: the share has nothing at that path (now).</summary>
    public static Error NotInShare(string path) => Error.NotFound(
        "Session.NotInShare",
        $"The share has no file '{PathErrors.Display(path)}'.");

    /// <summary>Getting the share's version of a file, for a folder: single files only.</summary>
    public static Error FolderInShare(string path) => Error.Validation(
        "Session.FolderInShare",
        $"'{PathErrors.Display(path)}' is a folder in the share. Get a folder with mysync pull.");
}

/// <summary>Why <c>mysync tui</c> didn't open its screen (CLAUDE.md §10d).</summary>
public static class TuiErrors
{
    /// <summary>stdin or stdout is redirected. Exit 2.</summary>
    public static Error NotATerminal() => Error.Validation(
        "Tui.NotATerminal",
        "mysync tui needs an interactive terminal. Use mysync sync in scripts.");

    /// <summary>The window is smaller than 80 × 24. Exit 2.</summary>
    public static Error TooSmall(int width, int height) => Error.Validation(
        "Tui.TooSmall",
        string.Create(CultureInfo.InvariantCulture, $"mysync tui needs a window of at least 80 × 24; this one is {width} × {height}."));

    /// <summary>
    /// Another interface (<c>mysync tui</c> or <c>mysync web</c>) holds <c>.mysynctool.ui</c> in this
    /// folder: one at a time, because both run jobs on this folder's session. Exit 6.
    /// </summary>
    /// <param name="holder">The other interface's command (<c>tui</c>, <c>web</c>), when the lock file says.</param>
    /// <param name="processId">Its process ID, when readable.</param>
    /// <param name="port">The port <c>mysync web</c> listens on, when readable (never its link: that holds the token).</param>
    public static Error AlreadyRunning(string? holder, int? processId, int? port = null)
    {
        string who = holder is null ? "mysync tui or mysync web" : $"mysync {holder}";
        string details = (processId, port) switch
        {
            ({ } pid, { } p) => string.Create(CultureInfo.InvariantCulture, $" (process {pid}, port {p})"),
            ({ } pid, null) => string.Create(CultureInfo.InvariantCulture, $" (process {pid})"),
            (null, { } p) => string.Create(CultureInfo.InvariantCulture, $" (port {p})"),
            _ => "",
        };
        return Error.Conflict(
            "Tui.AlreadyRunning",
            $"{who} is already running in this folder{details}. Only one interface can be open per folder.");
    }
}

/// <summary>Why <c>mysync web</c> didn't start, or what its local server refused (CLAUDE.md §10g).</summary>
public static class WebErrors
{
    /// <summary>The lowest port <c>--port</c> accepts; the ports below need privileges.</summary>
    public const int MinPort = 1024;

    /// <summary><c>--port</c> outside 1024–65535. Exit 2.</summary>
    public static Error InvalidPort(int port) => Error.Validation(
        "Web.InvalidPort",
        string.Create(CultureInfo.InvariantCulture, $"--port must be between {MinPort} and 65535; got {port}."));

    /// <summary>Something else listens on that port. Exit 2.</summary>
    public static Error PortInUse(int port) => Error.Validation(
        "Web.PortInUse",
        string.Create(CultureInfo.InvariantCulture, $"Port {port} on 127.0.0.1 is already in use. Pick another with --port, or leave it out to get a free one."));

    /// <summary>The local server couldn't listen for another reason. Exit 2.</summary>
    public static Error CannotListen(int port, string reason) => Error.Validation(
        "Web.CannotListen",
        string.Create(CultureInfo.InvariantCulture, $"mysync web couldn't listen on 127.0.0.1:{port}: {reason}"));

    /// <summary>A Debug build without the page's build embedded. Exit 2.</summary>
    public static Error PageMissing() => Error.Validation(
        "Web.PageMissing",
        "This mysync build has no web page embedded (a development build). Run nx build mysync, or use a release.");

    /// <summary>A request body that isn't small JSON of the right shape.</summary>
    public static Error InvalidRequest(string reason) => Error.Validation("Web.InvalidRequest", reason);

    /// <summary>More downloads at once than the server allows.</summary>
    public static Error TooManyDownloads(int limit) => Error.Problem(
        "Web.TooManyDownloads",
        string.Create(CultureInfo.InvariantCulture, $"At most {limit} downloads run at once. Wait for one to finish."));
}
