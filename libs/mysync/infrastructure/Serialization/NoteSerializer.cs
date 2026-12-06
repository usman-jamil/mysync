using System.Text.Json;
using System.Text.Json.Serialization;
using MySync.Application.Abstractions.Storage;
using MySync.Domain.Manifests;
using MySync.Domain.Notes;
using SharedKernel;

namespace MySync.Infrastructure.Serialization;

/// <summary>
/// <c>shares/&lt;id&gt;/notes/&lt;noteId&gt;.json</c> (CLAUDE.md §10e): compact, source-generated,
/// properties in a fixed order. Read strictly: the format first, then every field, then the Domain's
/// rules (<see cref="Note.Create"/>) and the ID against the blob's name. Errors name the blob, never the text.
/// </summary>
internal sealed class NoteSerializer : INoteSerializer
{
    public byte[] Serialize(Note note)
    {
        ArgumentNullException.ThrowIfNull(note);
        NoteJson json = new(Note.FormatVersion, note.Id.Value, note.CreatedUtc, note.Author, note.Revision.Value, note.Text);
        return JsonSerializer.SerializeToUtf8Bytes(json, NoteJsonContext.Default.NoteJson);
    }

    public Result<Note> Deserialize(ReadOnlySpan<byte> json, NoteId expected, string blobName)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(blobName);
        NoteJson? parsed;
        try
        {
            DocumentFormatJson? probe = JsonSerializer.Deserialize(json, NoteJsonContext.Default.DocumentFormatJson);
            if (probe?.Format > Note.FormatVersion)
            {
                return Result.Failure<Note>(NoteErrors.UnsupportedFormat(blobName, probe.Format.Value));
            }

            parsed = JsonSerializer.Deserialize(json, NoteJsonContext.Default.NoteJson);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return Result.Failure<Note>(NoteErrors.Malformed(blobName)); // the exception's text may quote the document
        }

        if (parsed is not { Format: Note.FormatVersion, Id: { } id, CreatedUtc: { } createdUtc, Author: { } author, Revision: { } revisionValue, Text: { } text }
            || !string.Equals(id, expected.Value, StringComparison.Ordinal)
            || !Revision.TryCreate(revisionValue, out Revision? revision))
        {
            return Result.Failure<Note>(NoteErrors.Malformed(blobName));
        }

        Result<Note> note = Note.Create(expected, createdUtc, author, revision, text);
        return note.IsSuccess ? note : Result.Failure<Note>(NoteErrors.Malformed(blobName));
    }
}

internal sealed record NoteJson(int? Format, string? Id, DateTimeOffset? CreatedUtc, string? Author, long? Revision, string? Text);

/// <summary>Read first: a newer format is refused before anything else is checked.</summary>
internal sealed record DocumentFormatJson(int? Format);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, Converters = [typeof(UtcTimestampConverter)])]
[JsonSerializable(typeof(NoteJson))]
[JsonSerializable(typeof(DocumentFormatJson))]
internal sealed partial class NoteJsonContext : JsonSerializerContext;
