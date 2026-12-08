using SharedKernel;

namespace MySync.Domain.Mcp;

/// <summary>Why a <c>mysync mcp</c> tool call was refused (CLAUDE.md §10h).</summary>
public static class McpErrors
{
    /// <summary>The client called a tool this connector doesn't expose (in this mode). Exit 2.</summary>
    public static Error UnknownTool(string name) => Error.Validation(
        "Mcp.UnknownTool",
        $"There is no tool '{name}' here. List the tools again: some are left out with --read-only or --no-delete.");

    /// <summary>An argument is missing, of the wrong type, out of range, or not one the tool takes. Exit 2.</summary>
    public static Error InvalidArgument(string tool, string detail) => Error.Validation(
        "Mcp.InvalidArgument",
        $"{tool}: {detail}");

    /// <summary>A local path was given, but no folder is allowed (the connector started in a home folder or a root, without <c>--allow</c>). Exit 2.</summary>
    public static Error NoAllowedFolder(string startFolder) => Error.Validation(
        "Mcp.NoAllowedFolder",
        $"No local folder is allowed: the connector was started in {startFolder}, a home folder or a drive root, and without --allow. " +
        "Ask the person to add the folders you may use to the connector's configuration: mysync mcp --allow <folder> (or MYSYNC_MCP_ALLOW), then restart it.");

    /// <summary>A local path outside every allowed folder (after <c>..</c> and links are resolved). Exit 2.</summary>
    public static Error PathNotAllowed(string path, IReadOnlyList<string> allowed) => Error.Validation(
        "Mcp.PathNotAllowed",
        $"{path} is outside the folders this connector may use ({string.Join(", ", allowed)}). " +
        "Use a path inside one of them, or ask the person to add the folder with mysync mcp --allow <folder>.");

    /// <summary>A path naming one of mysync's own files (<c>.mysynctool</c>, its lock, log, staging, the interface lock). Exit 2.</summary>
    public static Error OwnFile(string path) => Error.Validation(
        "Mcp.OwnFile",
        $"{path} is one of mysync's own files; it can't be read or written through this connector. folder_status tells what a folder's sync would do.");

    /// <summary>An <c>--allow</c> folder that is a home folder, a drive or volume root, or <c>/</c>. Exit 2, at start.</summary>
    public static Error AllowedFolderUnsafe(string path) => Error.Validation(
        "Mcp.AllowedFolderUnsafe",
        $"--allow {path}: a home folder or a drive root can't be allowed. Allow the folders inside it you mean.");

    /// <summary>An <c>--allow</c> folder that doesn't exist or isn't a folder. Exit 2, at start.</summary>
    public static Error AllowedFolderMissing(string path) => Error.Validation(
        "Mcp.AllowedFolderMissing",
        $"--allow {path}: there is no such folder.");

    /// <summary><c>kv_get</c> without <c>--allow-secret-values</c>. Exit 2.</summary>
    public static Error SecretValuesOff(string command) => Error.Validation(
        "Mcp.SecretValuesOff",
        "This connector was started without --allow-secret-values, so it doesn't read values: a value read here becomes part of the conversation. " +
        $"The person can read it in a terminal with: {command}");

    /// <summary>No job of that ID in this process. Exit 2.</summary>
    public static Error JobNotFound(string job) => Error.Validation(
        "Mcp.JobNotFound",
        $"There is no job '{job}' in this connector. list_jobs shows them; jobs end with the connector.");

    /// <summary>A list cut at the connector's cap: carried as a warning in the result, not a failure.</summary>
    public static Error ListCut(string what, int shown, int total, string command) => Error.Problem(
        "Mcp.ListCut",
        $"Only the first {shown} of {total} {what} are listed here; {command} in a terminal lists them all.");

    /// <summary>A relative path while the start folder isn't allowed. Exit 2.</summary>
    public static Error RelativePathNotAllowed(string path, string startFolder, IReadOnlyList<string> allowed) => Error.Validation(
        "Mcp.PathNotAllowed",
        $"'{path}' is relative, and the folder the connector started in ({startFolder}) isn't one it may use. " +
        $"Give an absolute path inside {string.Join(", ", allowed)}.");

    /// <summary>
    /// A Windows path rooted but not fully qualified (<c>C:secret.txt</c>, <c>\secret.txt</c>): its meaning
    /// depends on a drive's own current folder, so it isn't guessed. Exit 2.
    /// </summary>
    public static Error DriveRelativePathNotAllowed(string path, IReadOnlyList<string> allowed) => Error.Validation(
        "Mcp.PathNotAllowed",
        $"'{path}' depends on a drive's current folder. Give a full path (C:\\…) inside {string.Join(", ", allowed)}.");

    /// <summary>A transfer while <paramref name="maxJobs"/> jobs already run. Exit 6, like a busy folder: try again later.</summary>
    public static Error TooManyJobs(int maxJobs) => Error.Conflict(
        "Mcp.TooManyJobs",
        $"{maxJobs} transfers are already running in this connector. Wait for one with job_status, or cancel one with cancel_job, then try again.");

    /// <summary>A transfer into a folder another job of this connector is using. Exit 6, like the folder lock.</summary>
    public static Error FolderBusy(string folder, string job) => Error.Conflict(
        "Mcp.FolderBusy",
        $"Job {job} is already working in {folder}. Wait for it with job_status, or cancel it with cancel_job.");

    /// <summary>A job cancelled (<c>cancel_job</c>, or the connector stopping) before it finished. Exit 130.</summary>
    public static Error JobCancelled(string job) => Error.Failure(
        "Mcp.JobCancelled",
        $"Job {job} was cancelled. Nothing half-done was committed; running the same tool again continues where it stopped.");

    /// <summary><c>delete_share</c> given a share ID: only a name, typed twice, deletes. Exit 2.</summary>
    public static Error DeleteNeedsName() => Error.Validation(
        "Mcp.DeleteNeedsName",
        "delete_share takes the share's name, not its ID, in both name and confirm_name. list_shares and share_info give the name.");

    /// <summary><c>delete_share</c> whose two names differ. Exit 2.</summary>
    public static Error ConfirmNameMismatch() => Error.Validation(
        "Mcp.ConfirmNameMismatch",
        "name and confirm_name differ. Both must be the exact name of the share to delete; nothing was deleted.");

    /// <summary><c>--print-config</c> for a client it has no snippet for. Exit 2.</summary>
    public static Error UnknownClient(string client) => Error.Validation(
        "Mcp.UnknownClient",
        $"--print-config takes claude-code or claude-desktop, not '{client}'.");

    /// <summary>A hidden <c>--job-wait</c> outside 1–20 seconds. Exit 2.</summary>
    public static Error InvalidJobWait() => Error.Validation(
        "Mcp.InvalidJobWait",
        "--job-wait is a whole number of seconds from 1 to 20.");
}
