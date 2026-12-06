using MySync.Domain.Notes;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.Abstractions.Storage;

/// <summary>
/// A share's notes (CLAUDE.md §10e): one blob per note, <c>shares/&lt;id&gt;/notes/&lt;noteId&gt;.json</c>
/// (<c>ShareLayout.Note</c>), next to the share's files but in no manifest. Pinned by
/// <c>NoteStoreContractTests</c> against the fake and each real provider.
/// </summary>
public interface INoteStore
{
    /// <summary>Create-if-absent (<c>If-None-Match: *</c>): <c>Storage.AlreadyExists</c> when the ID is taken; the caller makes a new ID.</summary>
    Task<Result> CreateAsync(ShareId shareId, Note note, CancellationToken cancellationToken);

    /// <summary>
    /// The share's note IDs, oldest first, from the listing alone (paged; nothing is downloaded). A
    /// blob under <c>notes/</c> that isn't a note's name is a failed item (<c>Notes.Malformed</c>,
    /// naming it) and the listing goes on; any other failure ends it.
    /// </summary>
    IAsyncEnumerable<Result<NoteId>> ListIdsAsync(ShareId shareId, CancellationToken cancellationToken);

    /// <summary>The note, a <c>null</c> value when it's gone; <c>Notes.Malformed</c> or <c>Notes.UnsupportedFormat</c> for a document that can't be read.</summary>
    Task<Result<Note?>> GetAsync(ShareId shareId, NoteId id, CancellationToken cancellationToken);

    /// <summary>Unconditional; a note that's already gone is success.</summary>
    Task<Result> DeleteAsync(ShareId shareId, NoteId id, CancellationToken cancellationToken);
}
