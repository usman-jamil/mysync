using MySync.Domain.Notes;
using SharedKernel;

namespace MySync.Application.Abstractions.Storage;

/// <summary>A note's stored document as bytes (Infrastructure, source-generated JSON), shared by every provider like the manifest's.</summary>
public interface INoteSerializer
{
    byte[] Serialize(Note note);

    /// <summary>
    /// <c>Notes.UnsupportedFormat</c> for a newer format; <c>Notes.Malformed</c> (naming <paramref name="blobName"/>,
    /// never the content) for anything unreadable, failing the Domain's rules, or whose ID isn't <paramref name="expected"/>.
    /// </summary>
    Result<Note> Deserialize(ReadOnlySpan<byte> json, NoteId expected, string blobName);
}
