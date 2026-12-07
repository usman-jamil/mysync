using System.Globalization;
using MySync.Application.Abstractions.Progress;
using MySync.Application.Conflicts.Diff;
using MySync.Application.Notes.List;
using MySync.Application.Publishing.List;
using MySync.Application.Publishing.Publish;
using MySync.Application.Publishing.Unpublish;
using MySync.Application.Session;
using MySync.Application.Sync.Push;
using MySync.Application.Sync.Run;
using MySync.Domain.Diffing;
using MySync.Domain.Manifests;
using MySync.Domain.Notes;
using MySync.Domain.Publishing;
using MySync.Domain.Sync;
using SharedKernel;

namespace MySync.LocalSiteHost.Json;

/// <summary>Application results turned into the page's JSON. Error text always goes through the redactor.</summary>
internal sealed class LocalSiteMapping(Func<string, string> redact)
{
    public ErrorDto Error(Error error) => new(error.Code, redact(error.Description), ErrorTypeName(error.Type));

    private static string ErrorTypeName(ErrorType type) => type switch
    {
        ErrorType.Validation => "validation",
        ErrorType.Problem => "problem",
        ErrorType.NotFound => "not-found",
        ErrorType.Conflict => "conflict",
        _ => "failure",
    };

    public static string Status(FileStatus status) => status switch
    {
        FileStatus.Synced => "synced",
        FileStatus.NewHere => "new-here",
        FileStatus.ChangedHere => "changed-here",
        FileStatus.DeletedHere => "deleted-here",
        FileStatus.NewInShare => "new-in-share",
        FileStatus.ChangedInShare => "changed-in-share",
        FileStatus.DeletedInShare => "deleted-in-share",
        FileStatus.Conflict => "conflict",
        FileStatus.Ignored => "ignored",
        FileStatus.Skipped => "skipped",
        _ => status.ToString(),
    };

    /// <summary>The share's HEAD has a version of it: what a download gets.</summary>
    public static bool InShare(FolderEntry entry) => !entry.IsFolder
        && entry.Status is FileStatus.Synced or FileStatus.ChangedHere or FileStatus.DeletedHere or FileStatus.NewInShare or FileStatus.ChangedInShare or FileStatus.Conflict;

    public static StatusDto Status(FolderStatus status) => new(
        status.ShareId.ToString(),
        [.. status.Names.Select(name => name.Value)],
        new StorageDto(status.Location.Provider, status.Location.AccountName, status.Location.Container),
        status.RootPath,
        status.HeadRevision.Value,
        status.HeadUpdatedBy,
        status.HeadUpdatedUtc,
        status.Compression == CompressionSetting.Gzip ? "gzip" : "none",
        status.ShareEntryCount,
        new CountDto(status.ToUpload.Files, status.ToUpload.Bytes),
        new CountDto(status.ToDownload.Files, status.ToDownload.Bytes),
        status.ToDelete,
        status.ConflictCount,
        status.SkippedCount,
        status.PendingChanges,
        status.NoteCount,
        status.NewestNoteUtc,
        [.. status.Warnings],
        [.. status.Conflicts.Select(conflict => new ConflictDetailDto(
            conflict.Path.Value,
            conflict.Kind.ToCode(),
            ConflictSide(conflict.Local),
            ConflictSide(conflict.Remote),
            conflict.RemoteRevision.Value,
            conflict.RemoteUpdatedBy))],
        [.. status.Entries.Select(entry => new EntryDto(
            entry.Path,
            entry.IsFolder,
            Status(entry.Status),
            entry.Size,
            entry.MtimeUtc,
            entry.ChangedBy,
            entry.ChangedAt?.Value,
            entry.ConflictKind?.ToCode(),
            entry.Detail,
            entry.Status == FileStatus.Conflict && status.IsRecorded(entry.Path),
            InShare(entry),
            entry.ExistsHere))]);

    public static JobDto Job(SessionJob job) => new(Kind(job.Kind), job.Name, job.PushPath, job.PushShare, job.PublishId);

    public static string Kind(JobKind kind) => kind switch
    {
        JobKind.Rescan => "rescan",
        JobKind.Sync => "sync",
        JobKind.Resolve => "resolve",
        JobKind.Push => "push",
        JobKind.Publish => "publish",
        _ => "unpublish",
    };

    public static string Phase(SyncPhase phase) => phase switch
    {
        SyncPhase.Scanning => "scanning",
        SyncPhase.Uploading => "uploading",
        SyncPhase.Committing => "committing",
        _ => "downloading",
    };

    public static string Direction(TransferDirection direction) => direction == TransferDirection.Upload ? "upload" : "download";

    public static TransferDto Transfer(TransferTotals totals) => new(totals.Files, totals.Bytes, totals.StoredBytes);

    public static SkippedDto Skipped(SkippedPath skipped) => new(skipped.Path, SkipCauseCodes.Of(skipped.Cause), skipped.Detail);

    public static JobResultDto Result(JobResult result) => new(
        result.Status is { } status ? Status(status) : null,
        result.Sync is { } sync ? Sync(sync) : null,
        result.Push is { } push ? Push(push) : null,
        result.Publish is { } publish ? Publish(publish) : null,
        result.Unpublish is { } unpublish ? Unpublish(unpublish) : null);

    public static SyncResultDto Sync(SyncReport report) => new(
        report.Revision.Value,
        report.Committed,
        Transfer(report.Uploaded),
        Transfer(report.Downloaded),
        report.DeletedLocally,
        report.DeletedRemotely,
        [.. report.Conflicts.Select(conflict => new ConflictDto(conflict.Path.Value, conflict.Kind.ToCode()))],
        [.. report.Skipped.Select(Skipped)],
        [.. report.Warnings],
        [.. report.Resolved.Select(path => path.Value)]);

    public static PushResultDto Push(PushReport report)
    {
        PushHandOffLines handOff = new(report.HandOff?.PullCommand, report.HandOff?.DeleteCommand);
        return new PushResultDto(
            report.ShareId?.ToString(),
            report.ShareName?.Value,
            report.Target,
            report.Revision?.Value,
            report.Committed,
            report.Created,
            report.Files,
            report.Bytes,
            Transfer(report.Uploaded),
            Transfer(report.AlreadyStored),
            [.. report.Skipped.Select(Skipped)],
            [.. report.Warnings],
            handOff.Pull,
            handOff.Delete);
    }

    private sealed record PushHandOffLines(string? Pull, string? Delete);

    public static PublishResultDto Publish(PublishReport report) => new(
        report.PublishId.Value,
        report.Url.AbsoluteUri,
        report.FolderUrl.AbsoluteUri,
        report.Revision.Value,
        report.Title,
        report.Files,
        report.Bytes,
        report.Verified,
        report.VerificationDetail,
        report.ShellCommand,
        report.PowerShellCommand,
        [.. report.Skipped.Select(skipped => new PublishSkippedDto(skipped.Path.Value, skipped.Reason))],
        [.. report.Warnings]);

    public static UnpublishResultDto Unpublish(UnpublishReport report) => new(report.PublishId.Value, report.Url, report.BlobsDeleted);

    public static PublicationListDto Publications(PublicationListResponse response) => new(
        response.ShareId.ToString(),
        [.. response.Publications.OrderByDescending(publication => publication.CreatedUtc).Select(Publication)]);

    private static PublicationDto Publication(Publication publication)
    {
        Uri? folder = publication.Status == PublicationStatus.Published && Uri.TryCreate(publication.Url, UriKind.Absolute, out Uri? url)
            ? PublicationLayout.FolderOf(url)
            : null;
        return new PublicationDto(
            publication.Id.Value,
            publication.Status switch
            {
                PublicationStatus.Pending => "pending",
                PublicationStatus.Published => "published",
                _ => "failed",
            },
            publication.Title,
            publication.Revision.Value,
            publication.Files,
            publication.Bytes,
            publication.CreatedUtc,
            publication.CreatedBy,
            publication.PublishAccount,
            publication.Url,
            folder?.AbsoluteUri,
            folder is null ? null : PublicationLayout.ShellCommand(folder),
            folder is null ? null : PublicationLayout.PowerShellCommand(folder));
    }

    public static NoteDto Note(Note note) => new(note.Id.Value, note.Id.ShortId, note.CreatedUtc, note.Author, note.Revision.Value, note.Text);

    public NoteListDto Notes(NoteListResponse response) => new(
        response.ShareId.ToString(),
        response.ShareName?.Value,
        response.Total,
        [.. response.Notes.Select(Note)],
        [.. response.Warnings.Select(Error)]);

    public static DiffDto Diff(DiffResponse response) => new(response.ShareId.ToString(), [.. response.Items.Select(PathDiff)]);

    private static PathDiffDto PathDiff(PathDiff item) => new(
        item.Path.Value,
        item.Kind?.ToCode(),
        Side(item.Local),
        Side(item.Remote),
        Side(item.Base),
        [.. item.Sections.Select(Section)],
        [.. item.Notes]);

    private static DiffSideDto? Side(DiffSide? side) => side is null
        ? null
        : new DiffSideDto(TypeName(side.Type), side.Sha256?.Value, side.Size, side.MtimeUtc, side.Executable, side.Revision?.Value, side.UpdatedBy);

    private static string TypeName(EntryType type) => type == EntryType.File ? "file" : "dir";

    private static ConflictSideDto? ConflictSide(ManifestEntry? side) => side switch
    {
        FileEntry file => new ConflictSideDto("file", file.Size, file.MtimeUtc),
        null => null,
        _ => new ConflictSideDto("dir", null, null),
    };

    private static DiffSectionDto Section(DiffSection section)
    {
        (string outcome, int added, int removed, IReadOnlyList<DiffHunkDto> hunks, string? description) = section.Outcome switch
        {
            TextOutcome text => ("text", text.Added, text.Removed, (IReadOnlyList<DiffHunkDto>)[.. text.Hunks.Select(Hunk)], (string?)null),
            IdenticalOutcome => ("identical", 0, 0, [], null),
            BinaryOutcome => ("binary", 0, 0, [], null),
            TooLargeOutcome => ("too-large", 0, 0, [], null),
            EolOnlyOutcome eol => ("eol-only", 0, 0, [], $"{eol.Old} → {eol.New}"),
            ExecOnlyOutcome exec => ("exec-only", 0, 0, [], $"{(exec.OldExecutable ? "on" : "off")} → {(exec.NewExecutable ? "on" : "off")}"),
            TypeMismatchOutcome type => ("type-mismatch", 0, 0, [], type.Description),
            _ => ("unknown", 0, 0, [], null),
        };
        return new DiffSectionDto(section.Title, section.OldLabel, section.NewLabel, outcome, added, removed, hunks, description);
    }

    private static DiffHunkDto Hunk(DiffHunk hunk) => new(
        hunk.Header,
        [.. hunk.Lines.Select(line => new DiffLineDto(line.Op.ToString(CultureInfo.InvariantCulture), line.Text.TrimEnd('\r')))]);
}
