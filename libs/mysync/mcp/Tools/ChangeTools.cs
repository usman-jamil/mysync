using System.Text.Json;
using MySync.Application.KeyValues.Delete;
using MySync.Application.KeyValues.Set;
using MySync.Application.Notes.Add;
using MySync.Application.Notes.Delete;
using MySync.Application.Shares.Delete;
using MySync.Domain.KeyValues;
using MySync.Domain.Mcp;
using MySync.Domain.Shares;
using MySync.JsonContract;
using SharedKernel;

namespace MySync.Mcp.Tools;

/// <summary>
/// The quick changing tools (CLAUDE.md §10h): a share's notes and key/value pairs (§10e, §10f), and
/// <c>delete_share</c>. They run within the call, not as jobs.
/// </summary>
internal static class ChangeTools
{
    public static ToolDefinition NotesAdd { get; } = new(
        "notes_add",
        "Add a note to a share",
        "Adds a short text note to a share, for everyone who has it to read (mysync notes add). Notes are beside the share's files, not in them: " +
        "no sync sees them. At most 16 KiB of text; a note can't be edited afterwards, only deleted.",
        Schema.Object(["share", "text"], Schema.Share, Schema.String("text", "The note's text.")),
        ToolEffect.Changes,
        Idempotent: false,
        async (call, cancellationToken) =>
        {
            Result<ShareReference> share = call.Share("share");
            Result<string> text = call.Arguments.RequiredString("text");
            if (Checks.First(share, text) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            return (await call.CommandAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(share.Value, text.Value), cancellationToken))
                .ToJson(added => McpJson.Element(JsonDocuments.NoteAdded(added, exitCode: 0), McpJson.Contract.NoteAddedJson));
        });

    public static ToolDefinition NotesDelete { get; } = new(
        "notes_delete",
        "Delete a note",
        "Deletes one note of a share, for everyone, by its ID, its short ID, or at least 4 of its first characters (notes_list shows them).",
        Schema.Object(["share", "id"], Schema.Share, Schema.String("id", "The note's ID, short ID, or at least 4 of its first characters.")),
        ToolEffect.Destructive,
        Idempotent: false,
        async (call, cancellationToken) =>
        {
            Result<ShareReference> share = call.Share("share");
            Result<string> id = call.Arguments.RequiredString("id");
            if (Checks.First(share, id) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            return (await call.CommandAsync<DeleteNoteCommand, DeleteNoteResponse>(new DeleteNoteCommand(share.Value, id.Value), cancellationToken))
                .ToJson(deleted => McpJson.Element(JsonDocuments.NoteDeleted(deleted, exitCode: 0), McpJson.Contract.NoteDeletedJson));
        });

    public static ToolDefinition KvSet { get; } = new(
        "kv_set",
        "Set a key's value",
        "Sets a key/value pair of a share (mysync kv set), replacing an older value. Values are often secrets: whatever value you pass here is part of " +
        "this conversation, so set one only when the person gave it to you for that. The result never repeats the value.",
        Schema.Object(
            ["share", "key", "value"],
            Schema.Share,
            Schema.String("key", "The key: a letter or '_', then letters, digits, '_', '.' or '-'; case matters."),
            Schema.String("value", "The value, exactly as it is to be stored.")),
        ToolEffect.Changes,
        Idempotent: true,
        async (call, cancellationToken) =>
        {
            Result<ShareReference> share = call.Share("share");
            Result<string> typed = call.Arguments.RequiredString("key");
            Result<string?> value = call.Arguments.OptionalString("value");
            if (Checks.First(share, typed, value) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            // The key is checked first: a value typed in the wrong place must not reach the error's text.
            Result<KvKey> key = KvKey.Create(typed.Value);
            if (key.IsFailure)
            {
                return Result.Failure<JsonElement>(key.Error);
            }

            if (value.Value is null)
            {
                return Result.Failure<JsonElement>(McpErrors.InvalidArgument(call.Tool, "'value' is required (an empty string sets an empty value)."));
            }

            return (await call.CommandAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(share.Value, key.Value.Value, value.Value), cancellationToken))
                .ToJson(set => McpJson.Element(JsonDocuments.KeySet(set, exitCode: 0), McpJson.Contract.KvSetJson));
        });

    public static ToolDefinition KvDelete { get; } = new(
        "kv_delete",
        "Delete a key",
        "Deletes one key/value pair of a share, for everyone (mysync kv delete).",
        Schema.Object(["share", "key"], Schema.Share, Schema.String("key", "The key, exactly (case matters).")),
        ToolEffect.Destructive,
        Idempotent: false,
        async (call, cancellationToken) =>
        {
            Result<ShareReference> share = call.Share("share");
            Result<string> key = call.Arguments.RequiredString("key");
            if (Checks.First(share, key) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            return (await call.CommandAsync<DeleteKvCommand, DeleteKvResponse>(new DeleteKvCommand(share.Value, key.Value), cancellationToken))
                .ToJson(deleted => McpJson.Element(JsonDocuments.KeyDeleted(deleted, exitCode: 0), McpJson.Contract.KvDeletedJson));
        });

    public static ToolDefinition DeleteShare { get; } = new(
        "delete_share",
        "Delete a share for everyone",
        "Permanently deletes a share for every machine (mysync delete): its stored files, history, publications, notes and key/value pairs. " +
        "Local copies of the files on any machine stay. It can't be undone: call it only when the person asked for this share to be deleted, " +
        "and pass the share's exact name (not its ID) in both name and confirm_name.",
        Schema.Object(
            ["name", "confirm_name"],
            Schema.String("name", "The share's name."),
            Schema.String("confirm_name", "The share's name again, exactly.")),
        ToolEffect.Destructive,
        Idempotent: true,
        async (call, cancellationToken) =>
        {
            Result<string> name = call.Arguments.RequiredString("name");
            Result<string> confirm = call.Arguments.RequiredString("confirm_name");
            if (Checks.First(name, confirm) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            Result<ShareReference> share = ShareReference.Parse(name.Value);
            Result<ShareReference> again = ShareReference.Parse(confirm.Value);
            if (Checks.First(share, again) is { IsFailure: true } unparsed)
            {
                return Result.Failure<JsonElement>(unparsed.Error);
            }

            if (share.Value.Name is null || again.Value.Name is null)
            {
                return Result.Failure<JsonElement>(McpErrors.DeleteNeedsName());
            }

            if (!string.Equals(name.Value, confirm.Value, StringComparison.Ordinal))
            {
                return Result.Failure<JsonElement>(McpErrors.ConfirmNameMismatch());
            }

            return (await call.CommandAsync<DeleteShareCommand, DeleteShareResponse>(new DeleteShareCommand(share.Value), cancellationToken))
                .ToJson(deleted => McpJson.Element(JsonDocuments.Delete(deleted, exitCode: 0), McpJson.Contract.DeleteJson));
        });
}
