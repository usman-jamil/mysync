using System.Text.Json.Serialization;

namespace MySync.JsonContract;

/// <param name="StoredBytes">Uploads only: what went over the wire (less than <paramref name="Bytes"/> when sent compressed).</param>
public sealed record TotalsJson(int Files, long Bytes, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? StoredBytes = null);

public sealed record SkippedJson(string Path, string Cause, string Detail);

public sealed record PlannedJson(string Path, string Action);

public sealed record EntryJson(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sha256,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Size,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MtimeUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Exec);

public sealed record ConflictJson(
    string Path,
    string Kind,
    EntryJson? Base,
    EntryJson? Local,
    EntryJson? Remote,
    long RemoteRevision,
    string RemoteUpdatedBy,
    string FirstDetectedUtc,
    string LastSeenUtc);

public sealed record SyncJson(
    string Command,
    string ShareId,
    long Revision,
    bool Committed,
    bool DryRun,
    TotalsJson Uploaded,
    TotalsJson Downloaded,
    int DeletedLocally,
    int DeletedRemotely,
    List<ConflictJson> Conflicts,
    List<SkippedJson> Skipped,
    List<string> Warnings,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<PlannedJson>? Plan,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<string>? Resolved,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Folder,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CreatedFolder,
    int ExitCode);

public sealed record ConflictListJson(string Command, string ShareId, List<ConflictJson> Conflicts, int ExitCode);

public sealed record InfoJson(
    string Command,
    string ShareId,
    List<string> Names,
    string? RootPath,
    string Provider,
    string AccountName,
    string Container,
    long? BaseRevision,
    long RemoteRevision,
    string RemoteUpdatedBy,
    string RemoteUpdatedUtc,
    string CreatedUtc,
    int FileCount,
    long TotalBytes,
    int? OpenConflicts,
    string Compression,
    int? NoteCount,
    string? NewestNoteUtc,
    int? KeyCount,
    int ExitCode);

public sealed record DeleteJson(
    string Command,
    string ShareId,
    long? MarkerRevision,
    string? DeletedUtc,
    string? DeletedBy,
    bool WasAlreadyDeleted,
    bool WasIncomplete,
    List<string> NamesFreed,
    int ObjectsDeleted,
    long BytesDeleted,
    long HistoryRevisionsSwept,
    bool LocalStateRemoved,
    int RecoverableCopies,
    int PublicationsRemoved,
    int NotesRemoved,
    int KeysRemoved,
    List<string> Warnings,
    int ExitCode);

public sealed record PublishJson(
    string Command,
    string ShareId,
    string PublishId,
    string Url,
    long Revision,
    string Title,
    int Files,
    long Bytes,
    Dictionary<string, int> Copies,
    bool Verified,
    string? VerificationDetail,
    string ShellCommand,
    string PowerShellCommand,
    List<SkippedJson> Skipped,
    List<string> Warnings,
    int ExitCode);

public sealed record PublicationJson(
    string Id,
    string Status,
    string Title,
    long Revision,
    int Files,
    long Bytes,
    string CreatedUtc,
    string CreatedBy,
    string PublishAccount,
    string Url,
    string SiteAssetsVersion);

public sealed record PublicationsJson(string Command, string ShareId, List<PublicationJson> Publications, int ExitCode);

public sealed record CompressionJson(string Command, string ShareId, string? Name, string Compression, long Revision, int FormatVersion, bool Changed, int ExitCode);

public sealed record DiffJson(string Command, string ShareId, List<DiffItemJson> Items, int ExitCode);

public sealed record DiffItemJson(
    string Path,
    string? Kind,
    DiffSideJson? Local,
    DiffSideJson? Remote,
    DiffSideJson? Base,
    List<DiffSectionJson> Sections,
    List<string> Notes,
    ResolveJson? Resolve);

public sealed record DiffSideJson(
    string Type,
    string? Sha256,
    long? Size,
    string? MtimeUtc,
    bool Exec,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Revision,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UpdatedBy);

public sealed record DiffSectionJson(
    string Title,
    string OldLabel,
    string NewLabel,
    string Outcome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Added,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Removed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<HunkJson>? Hunks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OldEol,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NewEol,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? OldExec,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? NewExec,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? OldSize,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? NewSize,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description);

public sealed record HunkJson(int OldStart, int OldLines, int NewStart, int NewLines, List<HunkLineJson> Lines, NoNewlineJson NoNewlineAtEnd);

public sealed record HunkLineJson(string Op, string Text);

public sealed record NoNewlineJson(bool Old, bool New);

public sealed record ResolveJson(string KeepLocal, string KeepRemote);

public sealed record ShareJson(string Name, string ShareId, string CreatedUtc, string CreatedBy);

public sealed record ShareListJson(string Command, List<ShareJson> Shares, List<string> Warnings, int ExitCode);

public sealed record RenameJson(string Command, string ShareId, string Name, List<string> Previous, bool Unchanged, int ExitCode);

public sealed record UnpublishJson(string Command, string ShareId, string PublishId, string Url, int BlobsDeleted, int ExitCode);

public sealed record UpdateJson(
    string Command,
    string Status,
    string CurrentVersion,
    string TargetVersion,
    bool Downgrade,
    bool SignificantChange,
    string? NotesUrl,
    string ExecutablePath,
    string Source,
    int ExitCode);

public sealed record GcObjectJson(string Sha256, long Size, string LastModifiedUtc);

public sealed record GcJson(
    string Command,
    string ShareId,
    bool DryRun,
    long HeadRevision,
    List<long> KeptRevisions,
    List<GcObjectJson> DeletedObjects,
    long DeletedBytes,
    int KeptObjects,
    int ProtectedByGrace,
    List<long> DeletedHistory,
    int ExitCode);

/// <param name="FileCount">Files in the folder that the first sync will upload (nothing is uploaded by init).</param>
public sealed record InitJson(
    string Command,
    string ShareId,
    string Name,
    string Compression,
    long Revision,
    string RootPath,
    int FileCount,
    long TotalBytes,
    string SyncCommand,
    string CloneCommand,
    int ExitCode);

/// <param name="ShareId"><c>null</c> only for a dry run of <c>--create</c>.</param>
/// <param name="PullCommand">What fetches the pushed files on another machine (<c>PushHandOff</c>); <c>null</c> when nothing was pushed, or the folder can't be written for every shell.</param>
/// <param name="DeleteCommand">What removes the share afterwards: only when this push created it.</param>
public sealed record PushJson(
    string Command,
    string? ShareId,
    string? ShareName,
    string Target,
    long? Revision,
    bool Committed,
    bool DryRun,
    bool Created,
    int Files,
    long Bytes,
    TotalsJson Uploaded,
    TotalsJson AlreadyStored,
    int CommitAttempts,
    List<SkippedJson> Skipped,
    List<string> Warnings,
    int IgnoredByShare,
    string Compression,
    PushFiltersJson? Filters,
    PushFilteredOutJson FilteredOut,
    PushStdinJson? Stdin,
    string? PullCommand,
    string? DeleteCommand,
    int ExitCode);

/// <param name="UpdatedSince">The resolved cutoff (UTC, to the second), or <c>null</c>.</param>
/// <param name="UpdatedSinceSpec"><c>--updated-since</c> as typed, or <c>null</c>.</param>
public sealed record PushFiltersJson(string? UpdatedSince, string? UpdatedSinceSpec, List<string> Include, List<string> Exclude, long? MaxSizeBytes);

public sealed record PushFilteredOutJson(int Total, int NotChanged, int NotIncluded, int Excluded, int TooLarge);

/// <summary><c>--stdin</c>: the file standard input was pushed as, and how many bytes arrived; <c>null</c> without it.</summary>
public sealed record PushStdinJson(string Name, long Bytes);

/// <param name="Selected">Each share path taken and where it landed, relative to <paramref name="Destination"/> (empty strings: the whole share, the destination root).</param>
public sealed record PullJson(
    string Command,
    string ShareId,
    string? ShareName,
    long Revision,
    string Destination,
    bool DryRun,
    bool Latest,
    List<PullSelectedJson> Selected,
    int Files,
    long Bytes,
    TotalsJson Downloaded,
    TotalsJson AlreadyThere,
    int Overwritten,
    List<SkippedJson> Skipped,
    List<string> Warnings,
    int ExitCode);

public sealed record PullSelectedJson(string SharePath, string LocalPath);

public sealed record ErrorJson(
    string Code,
    string Description,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<ErrorJson>? Details);

public sealed record FailureJson(ErrorJson Error, int ExitCode);

public sealed record NoteItemJson(string Id, string ShortId, string CreatedUtc, string Author, long Revision, string Text);

public sealed record NoteListJson(string Command, string ShareId, string? ShareName, int Total, List<NoteItemJson> Notes, List<string> Warnings, int ExitCode);

public sealed record NoteAddedJson(string Command, string ShareId, string? ShareName, string Id, string ShortId, string CreatedUtc, string Author, long Revision, int ExitCode);

public sealed record NoteJson(string Command, string ShareId, string Id, string ShortId, string CreatedUtc, string Author, long Revision, string Text, int ExitCode);

public sealed record NoteDeletedJson(string Command, string ShareId, string Id, string ShortId, int ExitCode);

public sealed record KvKeyJson(string Key, long Size, string UpdatedUtc);

public sealed record KvListJson(string Command, string ShareId, string? ShareName, List<KvKeyJson> Keys, List<string> Warnings, int ExitCode);

public sealed record KvSetJson(string Command, string ShareId, string? ShareName, string Key, bool Replaced, string UpdatedUtc, string UpdatedBy, int ExitCode);

public sealed record KvGetJson(string Command, string Key, string Value, string UpdatedUtc, string UpdatedBy, int ExitCode)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Key = ").Append(Key).Append(", Value = ***");
        return true;
    }
}

public sealed record KvDeletedJson(string Command, string ShareId, string Key, int ExitCode);

public sealed record KvExportJson(string Command, string ShareId, Dictionary<string, string> Values, List<string> Warnings, int ExitCode);

public sealed record WebJson(string Command, string Url, int Port, string Folder, string ShareId, string? ShareName);

/// <summary>Source-generated serialization of every document (camelCase, indented with two spaces, LF).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, IndentSize = 2, NewLine = "\n")]
[JsonSerializable(typeof(SyncJson))]
[JsonSerializable(typeof(InitJson))]
[JsonSerializable(typeof(PushJson))]
[JsonSerializable(typeof(PullJson))]
[JsonSerializable(typeof(FailureJson))]
[JsonSerializable(typeof(ConflictListJson))]
[JsonSerializable(typeof(InfoJson))]
[JsonSerializable(typeof(GcJson))]
[JsonSerializable(typeof(DeleteJson))]
[JsonSerializable(typeof(UpdateJson))]
[JsonSerializable(typeof(PublishJson))]
[JsonSerializable(typeof(PublicationsJson))]
[JsonSerializable(typeof(UnpublishJson))]
[JsonSerializable(typeof(ShareListJson))]
[JsonSerializable(typeof(DiffJson))]
[JsonSerializable(typeof(CompressionJson))]
[JsonSerializable(typeof(RenameJson))]
[JsonSerializable(typeof(NoteListJson))]
[JsonSerializable(typeof(NoteAddedJson))]
[JsonSerializable(typeof(NoteJson))]
[JsonSerializable(typeof(NoteDeletedJson))]
[JsonSerializable(typeof(KvListJson))]
[JsonSerializable(typeof(KvSetJson))]
[JsonSerializable(typeof(KvGetJson))]
[JsonSerializable(typeof(KvDeletedJson))]
[JsonSerializable(typeof(KvExportJson))]
[JsonSerializable(typeof(WebJson))]
[JsonSerializable(typeof(System.Text.Json.JsonElement))]
public sealed partial class JsonContractContext : JsonSerializerContext;
