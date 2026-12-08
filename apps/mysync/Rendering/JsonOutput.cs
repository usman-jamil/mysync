using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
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
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using MySync.Domain.Sync;
using MySync.JsonContract;
using SharedKernel;

namespace MySync.Cli.Rendering;

/// <summary>
/// <c>--json</c>: exactly one JSON document on stdout per command, success or failure (CLAUDE.md §4).
/// The documents themselves are <c>MySync.JsonContract</c>'s (shared with <c>mysync mcp</c>); this
/// class only writes them. Every document carries the <c>exitCode</c> the process ends with.
/// </summary>
internal static class JsonOutput
{
    private static readonly JsonContractContext Context = new(new JsonSerializerOptions(JsonContractContext.Default.Options)
    {
        // Paths are printed as written (é, not é); control characters are still escaped.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    public static int Write(CloneIntoFolderResponse cloned, int exitCode) => Emit(JsonDocuments.Clone(cloned, exitCode), Context.SyncJson, exitCode);

    public static int Write(SyncReport report, string command, int exitCode) => Emit(JsonDocuments.Sync(report, command, exitCode), Context.SyncJson, exitCode);

    public static int Write(InitShareResponse created, FolderPreview folder) => Emit(JsonDocuments.Init(created, folder, ExitCodes.Success), Context.InitJson, ExitCodes.Success);

    public static int Write(PullReport report, int exitCode) => Emit(JsonDocuments.Pull(report, exitCode), Context.PullJson, exitCode);

    public static int Write(PushReport report, int exitCode) => Emit(JsonDocuments.Push(report, exitCode), Context.PushJson, exitCode);

    public static int Write(ConflictListResponse listed, int exitCode) => Emit(JsonDocuments.Conflicts(listed, exitCode), Context.ConflictListJson, exitCode);

    public static int Write(ShareInfoResponse info, int exitCode) => Emit(JsonDocuments.Info(info, exitCode), Context.InfoJson, exitCode);

    public static int Write(DeleteShareResponse deleted, int exitCode) => Emit(JsonDocuments.Delete(deleted, exitCode), Context.DeleteJson, exitCode);

    public static int Write(PublishReport report, int exitCode) => Emit(JsonDocuments.Publish(report, exitCode), Context.PublishJson, exitCode);

    public static int Write(PublicationListResponse listed, int exitCode) => Emit(JsonDocuments.Publications(listed, exitCode), Context.PublicationsJson, exitCode);

    public static int Write(CompressionResponse compression, int exitCode) => Emit(JsonDocuments.Compression(compression, exitCode), Context.CompressionJson, exitCode);

    public static int Write(DiffResponse diff, bool statOnly, int exitCode) =>
        Emit(JsonDocuments.Diff(diff, statOnly, exitCode, DiffView.ResolveCommand), Context.DiffJson, exitCode);

    public static int Write(ShareListResponse listed, int exitCode) => Emit(JsonDocuments.Shares(listed, exitCode), Context.ShareListJson, exitCode);

    public static int Write(RenameShareResponse renamed, int exitCode) => Emit(JsonDocuments.Rename(renamed, exitCode), Context.RenameJson, exitCode);

    public static int Write(UnpublishReport report, int exitCode) => Emit(JsonDocuments.Unpublish(report, exitCode), Context.UnpublishJson, exitCode);

    public static int Write(UpdateReport report, int exitCode) => Emit(JsonDocuments.Update(report, exitCode), Context.UpdateJson, exitCode);

    public static int Write(GarbageReport report, int exitCode) => Emit(JsonDocuments.Gc(report, exitCode), Context.GcJson, exitCode);

    /// <param name="leftBehind">A failed <c>mysync clone</c>: what its clean-up couldn't remove, as <c>Clone.LeftBehind</c> details.</param>
    public static int Write(Error error, int exitCode, IReadOnlyList<string>? leftBehind = null) =>
        Emit(JsonDocuments.Failure(error, exitCode, leftBehind), Context.FailureJson, exitCode);

    public static int Write(NoteListResponse listed, int exitCode) => Emit(JsonDocuments.Notes(listed, exitCode), Context.NoteListJson, exitCode);

    public static int Write(AddNoteResponse added, int exitCode) => Emit(JsonDocuments.NoteAdded(added, exitCode), Context.NoteAddedJson, exitCode);

    public static int Write(ShareId shareId, Note note, int exitCode) => Emit(JsonDocuments.Note(shareId, note, exitCode), Context.NoteJson, exitCode);

    public static int Write(DeleteNoteResponse deleted, int exitCode) => Emit(JsonDocuments.NoteDeleted(deleted, exitCode), Context.NoteDeletedJson, exitCode);

    public static int Write(KvListResponse listed, int exitCode) => Emit(JsonDocuments.Keys(listed, exitCode), Context.KvListJson, exitCode);

    public static int Write(SetKvResponse set, int exitCode) => Emit(JsonDocuments.KeySet(set, exitCode), Context.KvSetJson, exitCode);

    public static int Write(KvEntry entry, int exitCode) => Emit(JsonDocuments.KeyValue(entry, exitCode), Context.KvGetJson, exitCode);

    public static int Write(DeleteKvResponse deleted, int exitCode) => Emit(JsonDocuments.KeyDeleted(deleted, exitCode), Context.KvDeletedJson, exitCode);

    public static int Write(KvExportResponse export, int exitCode) => Emit(JsonDocuments.Export(export, exitCode), Context.KvExportJson, exitCode);

    /// <summary>
    /// <c>mysync web --json</c> (CLAUDE.md §10g): written when the server listens, not when it ends, so
    /// it carries no <c>exitCode</c>. The <c>url</c> holds the session token by design: it is the link to open.
    /// </summary>
    public static void WriteWebStarted(string url, int port, string folder, string shareId, string? shareName) =>
        Emit(new WebJson("web", url, port, folder, shareId, shareName), Context.WebJson, 0);

    public static string CauseCode(SkipCause cause) => SkipCauseCodes.Of(cause);

    private static int Emit<T>(T value, JsonTypeInfo<T> type, int exitCode)
    {
        Console.Out.Write(JsonSerializer.Serialize(value, type));
        Console.Out.Write('\n');
        Console.Out.Flush();
        return exitCode;
    }
}
