using System.Globalization;
using MySync.Application.Abstractions.Publishing;
using MySync.Application.Conflicts.Diff;
using MySync.Application.Conflicts.List;
using MySync.Application.KeyValues.Delete;
using MySync.Application.KeyValues.Export;
using MySync.Application.KeyValues.List;
using MySync.Application.KeyValues.Set;
using MySync.Application.Maintenance.CollectGarbage;
using MySync.Application.Maintenance.Update;
using MySync.Application.Notes.Add;
using MySync.Application.Notes.Delete;
using MySync.Application.Notes.List;
using MySync.Application.Publishing.List;
using MySync.Application.Publishing.Publish;
using MySync.Application.Publishing.Unpublish;
using MySync.Application.Shares.CloneInto;
using MySync.Application.Shares.Compression;
using MySync.Application.Shares.Delete;
using MySync.Application.Shares.GetInfo;
using MySync.Application.Shares.Init;
using MySync.Application.Shares.List;
using MySync.Application.Shares.Preview;
using MySync.Application.Shares.Rename;
using MySync.Application.Sync.Pull;
using MySync.Application.Sync.Push;
using MySync.Application.Sync.Run;
using MySync.Domain.KeyValues;
using MySync.Domain.Manifests;
using MySync.Domain.Notes;
using MySync.Domain.Paths;
using MySync.Domain.Publishing;
using MySync.Domain.Shares;
using MySync.Domain.Sync;
using SharedKernel;

namespace MySync.JsonContract;

/// <summary>
/// Every command's <c>--json</c> document, built from its report (CLAUDE.md §10 "Output"). One place
/// for the CLI, which writes them to stdout, and <c>mysync mcp</c>, which returns them as tool
/// results, so the two never drift. Building only: nothing here writes anywhere.
/// </summary>
public static class JsonDocuments
{
    /// <summary><c>mysync clone</c>: the clone report, plus the folder and whether the command created it.</summary>
    public static SyncJson Clone(CloneIntoFolderResponse cloned, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(cloned);
        return Sync(cloned.Report, "clone", exitCode, cloned.Folder, cloned.CreatedFolder);
    }

    public static SyncJson Sync(SyncReport report, string command, int exitCode) => Sync(report, command, exitCode, folder: null, createdFolder: null);

    private static SyncJson Sync(SyncReport report, string command, int exitCode, string? folder, bool? createdFolder)
    {
        ArgumentNullException.ThrowIfNull(report);

        SyncJson json = new(
            command,
            report.ShareId.ToString(),
            report.Revision.Value,
            report.Committed,
            report.DryRun,
            Totals(report.Uploaded, sent: true),
            Totals(report.Downloaded),
            report.DeletedLocally,
            report.DeletedRemotely,
            [.. report.Conflicts.Select(Conflict)],
            [.. report.Skipped.Select(skip => new SkippedJson(skip.Path, CauseCode(skip.Cause), skip.Detail))],
            [.. report.Warnings],
            report.DryRun ? [.. report.Plan.Actions.Where(action => action.Kind != SyncActionKind.NoChange).Select(action => new PlannedJson(action.Path.Value, ActionCode(action.Kind)))] : null,
            command == "resolve" ? [.. report.Resolved.Select(path => path.Value)] : null,
            folder,
            createdFolder,
            exitCode);

        return json;
    }

    public static InitJson Init(InitShareResponse created, FolderPreview folder, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(created);
        ArgumentNullException.ThrowIfNull(folder);

        return new InitJson(
                "init",
                created.ShareId.ToString(),
                created.Name.Value,
                created.Compression.ToCode(),
                created.Revision,
                folder.RootPath,
                folder.FileCount,
                folder.TotalBytes,
                "mysync sync",
                $"mysync clone {created.Name}",
                exitCode);
    }

    public static PullJson Pull(PullReport report, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new PullJson(
                "pull",
                report.ShareId.ToString(),
                report.ShareName?.Value,
                report.Revision.Value,
                report.Destination,
                report.DryRun,
                report.Latest,
                [.. report.Selected.Select(selected => new PullSelectedJson(selected.SharePath, selected.LocalPath))],
                report.Files,
                report.Bytes,
                Totals(report.Downloaded),
                Totals(report.AlreadyThere),
                report.Overwritten,
                [.. report.Skipped.Select(skip => new SkippedJson(skip.Path, CauseCode(skip.Cause), skip.Detail))],
                [.. report.Warnings],
                exitCode);
    }

    public static PushJson Push(PushReport report, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new PushJson(
                "push",
                report.ShareId?.ToString(),
                report.ShareName?.Value,
                report.Target,
                report.Revision?.Value,
                report.Committed,
                report.DryRun,
                report.Created,
                report.Files,
                report.Bytes,
                Totals(report.Uploaded, sent: true),
                Totals(report.AlreadyStored),
                report.CommitAttempts,
                [.. report.Skipped.Select(skip => new SkippedJson(skip.Path, CauseCode(skip.Cause), skip.Detail))],
                [.. report.Warnings],
                report.IgnoredByShare,
                report.Compression.ToCode(),
                report.Filters is { } filters
                    ? new PushFiltersJson(
                        filters.UpdatedSinceUtc?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                        filters.UpdatedSinceSpec,
                        [.. filters.Include],
                        [.. filters.Exclude],
                        filters.MaxSizeBytes)
                    : null,
                new PushFilteredOutJson(
                    report.FilteredOut.Total, report.FilteredOut.NotChanged, report.FilteredOut.NotIncluded, report.FilteredOut.Excluded, report.FilteredOut.TooLarge),
                report.Stdin is { } stdin ? new PushStdinJson(stdin.Name, stdin.Bytes) : null,
                report.HandOff?.PullCommand,
                report.HandOff?.DeleteCommand,
                exitCode);
    }

    public static ConflictListJson Conflicts(ConflictListResponse listed, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(listed);

        return new ConflictListJson("conflicts", listed.ShareId.ToString(), [.. listed.Conflicts.Select(Conflict)], exitCode);
    }

    public static InfoJson Info(ShareInfoResponse info, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(info);

        return new InfoJson(
                "info",
                info.ShareId.ToString(),
                [.. info.Names.Select(name => name.Value)],
                info.RootPath,
                info.Location.Provider,
                info.Location.AccountName,
                info.Location.Container,
                info.BaseRevision?.Value,
                info.RemoteRevision.Value,
                info.RemoteUpdatedBy,
                Utc(info.RemoteUpdatedUtc),
                Utc(info.CreatedUtc),
                info.FileCount,
                info.TotalBytes,
                info.OpenConflicts,
                info.Compression.ToCode(),
                info.NoteCount,
                info.NewestNoteUtc is { } newest ? Utc(newest) : null,
                info.KeyCount,
                exitCode);
    }

    public static DeleteJson Delete(DeleteShareResponse deleted, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(deleted);

        return new DeleteJson(
                "delete",
                deleted.ShareId.ToString(),
                deleted.MarkerRevision?.Value,
                deleted.Deletion is { } deletion ? Utc(deletion.DeletedUtc) : null,
                deleted.Deletion?.DeletedBy,
                deleted.WasAlreadyDeleted,
                deleted.WasIncomplete,
                [.. deleted.NamesFreed.Select(name => name.Value)],
                deleted.ObjectsDeleted,
                deleted.BytesDeleted,
                deleted.HistoryRevisionsSwept,
                deleted.LocalStateRemoved,
                deleted.RecoverableCopies,
                deleted.PublicationsRemoved,
                deleted.NotesRemoved,
                deleted.KeysRemoved,
                [.. deleted.Warnings],
                exitCode);
    }

    public static PublishJson Publish(PublishReport report, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new PublishJson(
                "publish",
                report.ShareId.ToString(),
                report.PublishId.Value,
                report.Url.AbsoluteUri,
                report.Revision.Value,
                report.Title,
                report.Files,
                report.Bytes,
                report.Copies.ToDictionary(pair => CopyMethodName(pair.Key), pair => pair.Value, StringComparer.Ordinal),
                report.Verified,
                report.VerificationDetail,
                report.ShellCommand,
                report.PowerShellCommand,
                [.. report.Skipped.Select(skipped => new SkippedJson(skipped.Path.Value, "unpublishable", skipped.Reason))],
                [.. report.Warnings],
                exitCode);
    }

    public static PublicationsJson Publications(PublicationListResponse listed, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(listed);

        return new PublicationsJson(
                "publications",
                listed.ShareId.ToString(),
                [.. listed.Publications.Select(publication => new PublicationJson(
                    publication.Id.Value,
                    publication.Status switch
                    {
                        PublicationStatus.Published => "published",
                        PublicationStatus.Pending => "pending",
                        _ => "failed",
                    },
                    publication.Title,
                    publication.Revision.Value,
                    publication.Files,
                    publication.Bytes,
                    Utc(publication.CreatedUtc),
                    publication.CreatedBy,
                    publication.PublishAccount,
                    publication.Url,
                    publication.SiteAssetsVersion))],
                exitCode);
    }

    public static CompressionJson Compression(CompressionResponse compression, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(compression);

        return new CompressionJson(
                "compression",
                compression.ShareId.ToString(),
                compression.Name?.Value,
                compression.Setting.ToCode(),
                compression.Revision.Value,
                compression.FormatVersion,
                compression.Changed,
                exitCode);
    }

    /// <param name="resolveCommand">The <c>mysync resolve</c> line for a path and <c>local</c> / <c>remote</c>, quoted for this machine's shell (the CLI's).</param>
    public static DiffJson Diff(DiffResponse diff, bool statOnly, int exitCode, Func<SharePath, string, string> resolveCommand)
    {
        ArgumentNullException.ThrowIfNull(diff);

        return new DiffJson("diff", diff.ShareId.ToString(), [.. diff.Items.Select(item => DiffItem(item, statOnly, resolveCommand))], exitCode);
    }

    private static DiffItemJson DiffItem(PathDiff item, bool statOnly, Func<SharePath, string, string> resolveCommand) => new(
        item.Path.Value,
        item.Kind?.ToCode(),
        DiffSide(item.Local),
        DiffSide(item.Remote),
        DiffSide(item.Base),
        [.. item.Sections.Select(section => DiffSection(section, statOnly))],
        [.. item.Notes],
        item.Kind is null ? null : new ResolveJson(resolveCommand(item.Path, "local"), resolveCommand(item.Path, "remote")));

    private static DiffSideJson? DiffSide(DiffSide? side)
    {
        if (side is null)
        {
            return null;
        }

        string? mtime = side.MtimeUtc is { } value ? Utc(value) : null;
        return new DiffSideJson(
            side.Type == EntryType.Directory ? "dir" : "file",
            side.Sha256?.Value,
            side.Size,
            mtime,
            side.Executable,
            side.Revision?.Value,
            side.UpdatedBy);
    }

    private static DiffSectionJson DiffSection(DiffSection section, bool statOnly)
    {
        DiffSectionJson empty = new(section.Title, section.OldLabel, section.NewLabel, "identical", null, null, null, null, null, null, null, null, null, null);
        return section.Outcome switch
        {
            TextOutcome text => empty with
            {
                Outcome = "text",
                Added = text.Added,
                Removed = text.Removed,
                Hunks = statOnly ? null : [.. text.Hunks.Select(Hunk)],
            },
            BinaryOutcome => empty with { Outcome = "binary" },
            TooLargeOutcome large => empty with { Outcome = "too-large", OldSize = large.OldSize, NewSize = large.NewSize },
            EolOnlyOutcome eol => empty with { Outcome = "eol-only", OldEol = Eol(eol.Old), NewEol = Eol(eol.New) },
            ExecOnlyOutcome exec => empty with { Outcome = "exec-only", OldExec = exec.OldExecutable, NewExec = exec.NewExecutable },
            TypeMismatchOutcome type => empty with { Outcome = "type-mismatch", Description = type.Description },
            _ => empty,
        };
    }

    private static HunkJson Hunk(Domain.Diffing.DiffHunk hunk) => new(
        hunk.OldStart,
        hunk.OldLines,
        hunk.NewStart,
        hunk.NewLines,
        [.. hunk.Lines.Select(line => new HunkLineJson(line.Op.ToString(), line.Text))],
        new NoNewlineJson(hunk.OldNoNewlineAtEnd, hunk.NewNoNewlineAtEnd));

    private static string Eol(Domain.Diffing.LineEndingStyle style) => style switch
    {
        Domain.Diffing.LineEndingStyle.CrLf => "crlf",
        Domain.Diffing.LineEndingStyle.Lf => "lf",
        Domain.Diffing.LineEndingStyle.Cr => "cr",
        Domain.Diffing.LineEndingStyle.Mixed => "mixed",
        _ => "none",
    };

    public static ShareListJson Shares(ShareListResponse listed, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(listed);

        return new ShareListJson(
                "shares",
                [.. listed.Shares.Select(alias => new ShareJson(alias.Name.Value, alias.ShareId.ToString(), Utc(alias.CreatedUtc), alias.CreatedBy))],
                [.. listed.Warnings],
                exitCode);
    }

    public static RenameJson Rename(RenameShareResponse renamed, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(renamed);

        return new RenameJson("rename", renamed.ShareId.ToString(), renamed.Name.Value, [.. renamed.Previous.Select(name => name.Value)], renamed.Unchanged, exitCode);
    }

    public static UnpublishJson Unpublish(UnpublishReport report, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new UnpublishJson("unpublish", report.ShareId.ToString(), report.PublishId.Value, report.Url, report.BlobsDeleted, exitCode);
    }

    private static string CopyMethodName(CopyMethod method) => method switch
    {
        CopyMethod.PutBlobFromUrl => "put-blob-from-url",
        CopyMethod.BlocksFromUrl => "blocks-from-url",
        _ => "streamed",
    };

    public static UpdateJson Update(UpdateReport report, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(report);

        string status = report.Status switch
        {
            UpdateStatus.UpToDate => "up-to-date",
            UpdateStatus.Available => "available",
            _ => "updated",
        };
        return new UpdateJson("update", status, report.Current.ToString(), report.Target.ToString(), report.Downgrade, report.SignificantChange, report.NotesUrl, report.ExecutablePath, report.Source, exitCode);
    }

    public static GcJson Gc(GarbageReport report, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new GcJson(
                "gc",
                report.ShareId.ToString(),
                report.DryRun,
                report.Head.Value,
                [.. report.KeptRevisions.Select(revision => revision.Value)],
                [.. report.DeletedObjects.Select(item => new GcObjectJson(item.Hash.Value, item.Size, Utc(item.LastModifiedUtc)))],
                report.DeletedBytes,
                report.KeptObjects,
                report.ProtectedByGrace,
                [.. report.DeletedHistory.Select(revision => revision.Value)],
                exitCode);
    }

    /// <param name="leftBehind">A failed <c>mysync clone</c>: what its clean-up couldn't remove, as <c>Clone.LeftBehind</c> details.</param>
    public static FailureJson Failure(Error error, int exitCode, IReadOnlyList<string>? leftBehind = null)
    {
        ArgumentNullException.ThrowIfNull(error);

        IEnumerable<Error> details = error is ValidationError validation ? validation.Errors : [];
        details = details.Concat((leftBehind ?? []).Select(left => Error.Failure("Clone.LeftBehind", left)));
        return new FailureJson(new ErrorJson(error.Code, error.Description, [.. details.Select(inner => new ErrorJson(inner.Code, inner.Description, null))]), exitCode);
    }

    public static string CauseCode(SkipCause cause) => SkipCauseCodes.Of(cause);

    public static string ActionCode(SyncActionKind kind) => kind switch
    {
        SyncActionKind.Download => "download",
        SyncActionKind.UpdateLocalMode => "update-local-mode",
        SyncActionKind.CreateLocalDirectory => "create-local-directory",
        SyncActionKind.DeleteLocal => "delete-local",
        SyncActionKind.Upload => "upload",
        SyncActionKind.UpdateRemoteMode => "update-remote-mode",
        SyncActionKind.AddRemoteDirectory => "add-remote-directory",
        SyncActionKind.RemoveRemote => "remove-remote",
        SyncActionKind.Conflict => "conflict",
        SyncActionKind.Skip => "skip",
        _ => "no-change",
    };

    private static TotalsJson Totals(TransferTotals totals, bool sent = false) => new(totals.Files, totals.Bytes, sent ? totals.StoredBytes : null);

    private static ConflictJson Conflict(Conflict conflict) => new(
        conflict.Path.Value,
        conflict.Kind.ToCode(),
        Entry(conflict.Base),
        Entry(conflict.Local),
        Entry(conflict.Remote),
        conflict.RemoteRevision.Value,
        conflict.RemoteUpdatedBy,
        Utc(conflict.FirstDetectedUtc),
        Utc(conflict.LastSeenUtc));

    private static EntryJson? Entry(ManifestEntry? entry) => entry switch
    {
        FileEntry file => new EntryJson("file", file.Sha256.Value, file.Size, Utc(file.MtimeUtc), file.Executable),
        DirectoryEntry => new EntryJson("dir", null, null, null, null),
        _ => null,
    };

    /// <summary>A UTC time as every document writes it (ISO 8601, <c>Z</c>, no trailing zeros).</summary>
    public static string Utc(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);

    public static NoteListJson Notes(NoteListResponse listed, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(listed);
        return new NoteListJson("notes", listed.ShareId.ToString(), listed.ShareName?.Value, listed.Total, [.. listed.Notes.Select(NoteItem)], [.. listed.Warnings.Select(w => w.Description)], exitCode);
    }

    public static NoteAddedJson NoteAdded(AddNoteResponse added, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(added);
        Note note = added.Note;
        return new NoteAddedJson("notes add", added.ShareId.ToString(), added.ShareName?.Value, note.Id.Value, note.Id.ShortId, Utc(note.CreatedUtc), note.Author, note.Revision.Value, exitCode);
    }

    public static NoteJson Note(ShareId shareId, Note note, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(note);
        return new NoteJson("notes show", shareId.ToString(), note.Id.Value, note.Id.ShortId, Utc(note.CreatedUtc), note.Author, note.Revision.Value, note.Text, exitCode);
    }

    public static NoteDeletedJson NoteDeleted(DeleteNoteResponse deleted, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(deleted);
        return new NoteDeletedJson("notes delete", deleted.ShareId.ToString(), deleted.Id.Value, deleted.Id.ShortId, exitCode);
    }

    public static KvListJson Keys(KvListResponse listed, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(listed);
        return new KvListJson(
                "kv",
                listed.ShareId.ToString(),
                listed.ShareName?.Value,
                [.. listed.Keys.Select(key => new KvKeyJson(key.Key.Value, key.Size, Utc(key.LastModifiedUtc)))],
                [.. listed.Warnings.Select(w => w.Description)],
                exitCode);
    }

    public static KvSetJson KeySet(SetKvResponse set, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(set);
        return new KvSetJson("kv set", set.ShareId.ToString(), set.ShareName?.Value, set.Key.Value, set.Replaced, Utc(set.UpdatedUtc), set.UpdatedBy, exitCode);
    }

    public static KvGetJson KeyValue(KvEntry entry, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new KvGetJson("kv get", entry.Key.Value, entry.Value, Utc(entry.UpdatedUtc), entry.UpdatedBy, exitCode);
    }

    public static KvDeletedJson KeyDeleted(DeleteKvResponse deleted, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(deleted);
        return new KvDeletedJson("kv delete", deleted.ShareId.ToString(), deleted.Key.Value, exitCode);
    }

    public static KvExportJson Export(KvExportResponse export, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(export);
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (KvEntry entry in export.Values)
        {
            values[entry.Key.Value] = entry.Value;
        }

        return new KvExportJson("kv export", export.ShareId.ToString(), values, [.. export.Warnings.Select(w => w.Description)], exitCode);
    }

    private static NoteItemJson NoteItem(Note note) =>
        new(note.Id.Value, note.Id.ShortId, Utc(note.CreatedUtc), note.Author, note.Revision.Value, note.Text);
}
