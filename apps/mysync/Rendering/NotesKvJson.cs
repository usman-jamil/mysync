using MySync.Application.KeyValues.Delete;
using MySync.Application.KeyValues.Export;
using MySync.Application.KeyValues.List;
using MySync.Application.KeyValues.Set;
using MySync.Application.Notes.Add;
using MySync.Application.Notes.Delete;
using MySync.Application.Notes.List;
using MySync.Domain.KeyValues;
using MySync.Domain.Notes;
using MySync.Domain.Shares;

namespace MySync.Cli.Rendering;

/// <summary><c>--json</c> for <c>notes</c> and <c>kv</c> (CLAUDE.md §10e, §10f). Only <c>kv get</c> and <c>kv export</c> carry values.</summary>
internal static partial class JsonOutput
{
    public static int Write(NoteListResponse listed, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(listed);
        Emit(
            new NoteListJson("notes", listed.ShareId.ToString(), listed.ShareName?.Value, listed.Total, [.. listed.Notes.Select(NoteItem)], [.. listed.Warnings.Select(w => w.Description)], exitCode),
            Context.NoteListJson);
        return exitCode;
    }

    public static int Write(AddNoteResponse added, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(added);
        Note note = added.Note;
        Emit(
            new NoteAddedJson("notes add", added.ShareId.ToString(), added.ShareName?.Value, note.Id.Value, note.Id.ShortId, Utc(note.CreatedUtc), note.Author, note.Revision.Value, exitCode),
            Context.NoteAddedJson);
        return exitCode;
    }

    public static int Write(ShareId shareId, Note note, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(note);
        Emit(
            new NoteJson("notes show", shareId.ToString(), note.Id.Value, note.Id.ShortId, Utc(note.CreatedUtc), note.Author, note.Revision.Value, note.Text, exitCode),
            Context.NoteJson);
        return exitCode;
    }

    public static int Write(DeleteNoteResponse deleted, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(deleted);
        Emit(new NoteDeletedJson("notes delete", deleted.ShareId.ToString(), deleted.Id.Value, deleted.Id.ShortId, exitCode), Context.NoteDeletedJson);
        return exitCode;
    }

    public static int Write(KvListResponse listed, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(listed);
        Emit(
            new KvListJson(
                "kv",
                listed.ShareId.ToString(),
                listed.ShareName?.Value,
                [.. listed.Keys.Select(key => new KvKeyJson(key.Key.Value, key.Size, Utc(key.LastModifiedUtc)))],
                [.. listed.Warnings.Select(w => w.Description)],
                exitCode),
            Context.KvListJson);
        return exitCode;
    }

    public static int Write(SetKvResponse set, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(set);
        Emit(
            new KvSetJson("kv set", set.ShareId.ToString(), set.ShareName?.Value, set.Key.Value, set.Replaced, Utc(set.UpdatedUtc), set.UpdatedBy, exitCode),
            Context.KvSetJson);
        return exitCode;
    }

    public static int Write(KvEntry entry, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Emit(new KvGetJson("kv get", entry.Key.Value, entry.Value, Utc(entry.UpdatedUtc), entry.UpdatedBy, exitCode), Context.KvGetJson);
        return exitCode;
    }

    public static int Write(DeleteKvResponse deleted, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(deleted);
        Emit(new KvDeletedJson("kv delete", deleted.ShareId.ToString(), deleted.Key.Value, exitCode), Context.KvDeletedJson);
        return exitCode;
    }

    public static int Write(KvExportResponse export, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(export);
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (KvEntry entry in export.Values)
        {
            values[entry.Key.Value] = entry.Value;
        }

        Emit(new KvExportJson("kv export", export.ShareId.ToString(), values, [.. export.Warnings.Select(w => w.Description)], exitCode), Context.KvExportJson);
        return exitCode;
    }

    private static NoteItemJson NoteItem(Note note) =>
        new(note.Id.Value, note.Id.ShortId, Utc(note.CreatedUtc), note.Author, note.Revision.Value, note.Text);
}

internal sealed record NoteItemJson(string Id, string ShortId, string CreatedUtc, string Author, long Revision, string Text);

internal sealed record NoteListJson(string Command, string ShareId, string? ShareName, int Total, List<NoteItemJson> Notes, List<string> Warnings, int ExitCode);

internal sealed record NoteAddedJson(string Command, string ShareId, string? ShareName, string Id, string ShortId, string CreatedUtc, string Author, long Revision, int ExitCode);

internal sealed record NoteJson(string Command, string ShareId, string Id, string ShortId, string CreatedUtc, string Author, long Revision, string Text, int ExitCode);

internal sealed record NoteDeletedJson(string Command, string ShareId, string Id, string ShortId, int ExitCode);

internal sealed record KvKeyJson(string Key, long Size, string UpdatedUtc);

internal sealed record KvListJson(string Command, string ShareId, string? ShareName, List<KvKeyJson> Keys, List<string> Warnings, int ExitCode);

internal sealed record KvSetJson(string Command, string ShareId, string? ShareName, string Key, bool Replaced, string UpdatedUtc, string UpdatedBy, int ExitCode);

internal sealed record KvGetJson(string Command, string Key, string Value, string UpdatedUtc, string UpdatedBy, int ExitCode)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Key = ").Append(Key).Append(", Value = ***");
        return true;
    }
}

internal sealed record KvDeletedJson(string Command, string ShareId, string Key, int ExitCode);

internal sealed record KvExportJson(string Command, string ShareId, Dictionary<string, string> Values, List<string> Warnings, int ExitCode);
