namespace MySync.LocalSiteHost.Json;

// The JSON the page reads and sends (CLAUDE.md §10g). Plain records of primitives: every value object
// is turned into its string form by LocalSiteMapping, and nothing here holds a secret.

public sealed record ErrorDto(string Code, string Description, string Type);

public sealed record ErrorEnvelope(ErrorDto Error);

public sealed record AcceptedDto(bool Accepted);

public sealed record StorageDto(string Provider, string Account, string Container);

public sealed record CountDto(int Files, long Bytes);

public sealed record TransferDto(int Files, long Bytes, long StoredBytes);

public sealed record EntryDto(
    string Path,
    bool IsFolder,
    string Status,
    long? Size,
    DateTimeOffset? MtimeUtc,
    string? ChangedBy,
    long? ChangedAt,
    string? ConflictKind,
    string? Detail,
    bool Recorded,
    bool InShare,
    bool OnDisk);

public sealed record StatusDto(
    string ShareId,
    IReadOnlyList<string> Names,
    StorageDto Storage,
    string RootPath,
    long HeadRevision,
    string? HeadUpdatedBy,
    DateTimeOffset? HeadUpdatedUtc,
    string Compression,
    int ShareEntryCount,
    CountDto ToUpload,
    CountDto ToDownload,
    int ToDelete,
    int Conflicts,
    int Skipped,
    int PendingChanges,
    int? NoteCount,
    DateTimeOffset? NewestNoteUtc,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<ConflictDetailDto> ConflictDetails,
    IReadOnlyList<EntryDto> Entries);

/// <summary>One side of a conflict: a file (size, modified), a folder, or <c>null</c> when that side deleted it.</summary>
public sealed record ConflictSideDto(string Type, long? Size, DateTimeOffset? MtimeUtc);

/// <summary>Both sides of an open conflict, as <c>mysync tui</c>'s conflicts screen compares them.</summary>
public sealed record ConflictDetailDto(string Path, string Kind, ConflictSideDto? Local, ConflictSideDto? Remote, long RemoteRevision, string RemoteUpdatedBy);

public sealed record JobDto(string Kind, string Name, string? PushPath, string? PushShare, string? PublishId);

public sealed record SkippedDto(string Path, string Cause, string Detail);

public sealed record ConflictDto(string Path, string Kind);

public sealed record SyncResultDto(
    long Revision,
    bool Committed,
    TransferDto Uploaded,
    TransferDto Downloaded,
    int DeletedLocally,
    int DeletedRemotely,
    IReadOnlyList<ConflictDto> Conflicts,
    IReadOnlyList<SkippedDto> Skipped,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Resolved);

public sealed record PushResultDto(
    string? ShareId,
    string? ShareName,
    string Target,
    long? Revision,
    bool Committed,
    bool Created,
    int Files,
    long Bytes,
    TransferDto Uploaded,
    TransferDto AlreadyStored,
    IReadOnlyList<SkippedDto> Skipped,
    IReadOnlyList<string> Warnings,
    string? PullCommand,
    string? DeleteCommand);

public sealed record PublishSkippedDto(string Path, string Reason);

public sealed record PublishResultDto(
    string PublishId,
    string Url,
    string FolderUrl,
    long Revision,
    string Title,
    int Files,
    long Bytes,
    bool Verified,
    string? VerificationDetail,
    string ShellCommand,
    string PowerShellCommand,
    IReadOnlyList<PublishSkippedDto> Skipped,
    IReadOnlyList<string> Warnings);

public sealed record UnpublishResultDto(string PublishId, string Url, int BlobsDeleted);

/// <summary>What a finished job produced: one of these is set.</summary>
public sealed record JobResultDto(StatusDto? Status, SyncResultDto? Sync, PushResultDto? Push, PublishResultDto? Publish, UnpublishResultDto? Unpublish);

public sealed record DirectionDto(int Files, long Bytes, int FilesDone, long BytesDone, long Rate, string? Current);

/// <summary>The running job and how far it has got: what a reloaded page shows.</summary>
public sealed record RunningDto(JobDto Job, string? Phase, DirectionDto? Upload, DirectionDto? Download, IReadOnlyList<string> Finished, bool Cancelling);

/// <summary>How the last job ended.</summary>
public sealed record OutcomeDto(JobDto Job, string Outcome, JobResultDto? Result, ErrorDto? Error, DateTimeOffset Time);

/// <summary>One line of this session's activity (newest first).</summary>
public sealed record ActivityDto(DateTimeOffset Time, string Kind, string Text, string Tone);

public sealed record ShareInfoDto(string? ShareId, string? ShareName, string FolderPath, string MysyncVersion);

public sealed record StateDto(
    ShareInfoDto Share,
    StatusDto? Status,
    ErrorDto? Problem,
    RunningDto? Running,
    OutcomeDto? Last,
    IReadOnlyList<ActivityDto> Activity);

// ----- events -----

public sealed record JobEventDto(string Event, JobDto Job, JobResultDto? Result, ErrorDto? Error);

public sealed record PhaseEventDto(string Phase);

public sealed record PlannedEventDto(string Direction, int Files, long Bytes);

public sealed record ProgressEventDto(string Direction, long BytesDone, long BytesPerSecond);

public sealed record FileEventDto(string Direction, string Path);

public sealed record ChangedEventDto(string What);

// ----- reads -----

public sealed record PublicationDto(
    string Id,
    string Status,
    string Title,
    long Revision,
    int Files,
    long Bytes,
    DateTimeOffset CreatedUtc,
    string CreatedBy,
    string PublishAccount,
    string Url,
    string? FolderUrl,
    string? ShellCommand,
    string? PowerShellCommand);

public sealed record PublicationListDto(string ShareId, IReadOnlyList<PublicationDto> Publications);

public sealed record NoteDto(string Id, string ShortId, DateTimeOffset CreatedUtc, string Author, long Revision, string Text);

public sealed record NoteListDto(string ShareId, string? ShareName, int Total, IReadOnlyList<NoteDto> Notes, IReadOnlyList<ErrorDto> Warnings);

public sealed record NoteAddedDto(string ShareId, string? ShareName, NoteDto Note);

public sealed record NoteDeletedDto(string ShareId, string Id, string ShortId);

public sealed record DiffSideDto(string Type, string? Sha256, long? Size, DateTimeOffset? MtimeUtc, bool Executable, long? Revision, string? UpdatedBy);

public sealed record DiffLineDto(string Op, string Text);

public sealed record DiffHunkDto(string Header, IReadOnlyList<DiffLineDto> Lines);

public sealed record DiffSectionDto(string Title, string OldLabel, string NewLabel, string Outcome, int Added, int Removed, IReadOnlyList<DiffHunkDto> Hunks, string? Description);

public sealed record PathDiffDto(string Path, string? Kind, DiffSideDto? Local, DiffSideDto? Remote, DiffSideDto? Base, IReadOnlyList<DiffSectionDto> Sections, IReadOnlyList<string> Notes);

public sealed record DiffDto(string ShareId, IReadOnlyList<PathDiffDto> Items);

// ----- requests -----

public sealed record SyncRequest(bool AllowMassDelete = false, bool NoDelete = false);

public sealed record ResolveRequest(IReadOnlyList<string>? Paths, bool All, string? Keep);

public sealed record PushRequest(string? Path, string? Share, bool Create);

public sealed record PublishRequest(string? Title);

public sealed record UnpublishRequest(string? PublishId);

public sealed record NoteAddRequest(string? Text);

public sealed record NoteDeleteRequest(string? Id);
