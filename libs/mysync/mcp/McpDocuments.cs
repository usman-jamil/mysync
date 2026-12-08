using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MySync.Mcp;

// The results of the tools no CLI command has (CLAUDE.md §10h). Where a command exists, a tool
// returns its --json document (MySync.JsonContract) instead, so the two never drift.

/// <param name="Path">The folder listed, <c>""</c> for the root.</param>
/// <param name="Total">Entries in the folder, also those on other pages.</param>
/// <param name="NextCursor">Pass as <c>cursor</c> for the next page; <c>null</c> on the last.</param>
public sealed record ShareFilesJson(string ShareId, string? ShareName, long Revision, string Path, List<ShareFileJson> Items, int Total, string? NextCursor);

/// <param name="Kind"><c>file</c> or <c>folder</c>.</param>
/// <param name="Files">Files under a folder; <c>null</c> for a file.</param>
/// <param name="ModifiedUtc">A file's; a folder's newest file's; <c>null</c> for a folder without files.</param>
public sealed record ShareFileJson(string Name, string Path, string Kind, long Bytes, int? Files, string? ModifiedUtc);

/// <param name="Total">Push folders matching (the host, if given), also those past the limit.</param>
public sealed record PushListJson(string ShareId, string? ShareName, long Revision, List<PushFolderJson> Pushes, int Total, bool More);

/// <param name="Folder">The <c>&lt;timestamp&gt;[-n]</c> folder; <see cref="Path"/> is what <c>pull</c> takes.</param>
public sealed record PushFolderJson(string Host, string StartedUtc, string Folder, string Path, int Files, long Bytes);

public sealed record LocalFolderJson(string Folder, List<LocalItemJson> Items, int Total, bool More);

/// <param name="Kind"><c>file</c>, <c>folder</c> or <c>link</c> (shown, never followed).</param>
public sealed record LocalItemJson(string Name, string Kind, long? Size, string ModifiedUtc);

/// <param name="EndLine">The last line returned (<c>StartLine - 1</c> when none).</param>
/// <param name="More">Lines follow; read again from <c>EndLine + 1</c>.</param>
/// <param name="CutLines">Lines longer than the line cap, returned cut.</param>
public sealed record LocalTextJson(
    string File,
    long Size,
    string Encoding,
    string LineEndings,
    int StartLine,
    long EndLine,
    long TotalLines,
    bool More,
    List<string> Lines,
    List<long> CutLines,
    bool InvalidBytesReplaced);

/// <param name="More">More lines matched than were returned.</param>
/// <param name="TimedOut">The time limit ended the search: the matches are what it found until then.</param>
/// <param name="FilesSkipped">Files that weren't text, or couldn't be read.</param>
public sealed record LocalSearchJson(string Path, List<LocalMatchJson> Matches, bool More, bool TimedOut, int FilesSearched, int FilesSkipped);

public sealed record LocalMatchJson(string File, long Line, string Text, string? Before, string? After);

public sealed record JobListJson(List<JobJson> Jobs);

/// <param name="State"><c>running</c>, <c>finished</c>, <c>failed</c> or <c>cancelled</c>.</param>
/// <param name="Result">A finished job's report (the tool's own result), or a failed one's error.</param>
public sealed record JobJson(string Job, string Tool, string State, string StartedUtc, string? FinishedUtc, JobProgressJson? Progress, JsonElement? Result);

/// <param name="Phase">What the job is doing: <c>scanning</c>, <c>uploading</c>, <c>downloading</c>, …</param>
public sealed record JobProgressJson(string? Phase, int FilesDone, int FilesTotal, long BytesDone, long BytesTotal, string? CurrentFile);

/// <summary>
/// <c>share_folder</c>: <c>init</c> (when the folder wasn't a share) then <c>sync</c>, or for a dry run of a
/// folder that isn't a share yet, what would be uploaded.
/// </summary>
/// <param name="Created">This call made the folder a new share.</param>
/// <param name="Name">The share's name; for a dry run of a new share the name it would get (<c>null</c> when generated at creation).</param>
/// <param name="FilesToUpload">A dry run of a new share: the files the first sync would upload.</param>
/// <param name="Init">What <c>mysync init --json</c> reports (its own document, as the CLI writes it), when this call made the share.</param>
/// <param name="Sync">What <c>mysync sync --json</c> reports; <c>null</c> for a dry run of a new share.</param>
/// <param name="ServerCommands">What a person runs on another machine to get the files.</param>
public sealed record ShareFolderJson(
    string Command,
    string Folder,
    string? ShareId,
    string? Name,
    bool Created,
    bool DryRun,
    int? FilesToUpload,
    long? BytesToUpload,
    JsonElement? Init,
    JsonElement? Sync,
    List<ConflictCommandsJson> ConflictCommands,
    List<string> ServerCommands,
    List<string> Warnings,
    int ExitCode);

/// <summary><c>sync_folder</c>: <c>mysync sync --json</c>, the folder, and how to decide each open conflict.</summary>
public sealed record FolderSyncJson(string Command, string Folder, JsonElement Sync, List<ConflictCommandsJson> ConflictCommands, int ExitCode);

/// <summary>An open conflict and the commands that look at and decide it, run in <see cref="FolderSyncJson.Folder"/>.</summary>
public sealed record ConflictCommandsJson(string Path, string Kind, string Diff, string KeepLocal, string KeepRemote);

/// <summary>
/// A transfer that stopped, changing nothing, because it needs the person's go-ahead: the large first
/// upload, the mass-delete check, files in the way of a pull. Calling again with <see cref="RetryWith"/>
/// set to true goes ahead; the assistant asks the person first.
/// </summary>
/// <param name="Check"><c>large-first-upload</c>, <c>mass-delete</c> or <c>overwrite</c>.</param>
public sealed record ConfirmationJson(
    string Command,
    bool ConfirmationRequired,
    string Check,
    string Description,
    string RetryWith,
    int? Files,
    long? Bytes,
    bool Changed,
    int ExitCode);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(ShareFilesJson))]
[JsonSerializable(typeof(PushListJson))]
[JsonSerializable(typeof(LocalFolderJson))]
[JsonSerializable(typeof(LocalTextJson))]
[JsonSerializable(typeof(LocalSearchJson))]
[JsonSerializable(typeof(JobListJson))]
[JsonSerializable(typeof(JobJson))]
[JsonSerializable(typeof(ShareFolderJson))]
[JsonSerializable(typeof(FolderSyncJson))]
[JsonSerializable(typeof(ConfirmationJson))]
internal sealed partial class McpDocumentsContext : JsonSerializerContext
{
    /// <summary>Compact, with the same relaxed escaping as the CLI's documents (the client parses it; it is never HTML).</summary>
    public static McpDocumentsContext Relaxed { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}
