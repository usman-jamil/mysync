using MySync.Application.Abstractions.Storage;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.Notes;

/// <summary>What a user typed for a note → its ID, from the share's listing (<see cref="NoteIdResolver"/>).</summary>
internal static class NoteLookup
{
    public static async Task<Result<NoteId>> FindAsync(INoteStore notes, ShareId shareId, string typed, CancellationToken cancellationToken)
    {
        List<NoteId> ids = [];
        await foreach (Result<NoteId> item in notes.ListIdsAsync(shareId, cancellationToken))
        {
            if (item.IsSuccess)
            {
                ids.Add(item.Value);
            }
            else if (item.Error.Code != "Notes.Malformed")
            {
                return Result.Failure<NoteId>(item.Error);
            }
        }

        return NoteIdResolver.Resolve(typed, ids);
    }
}
