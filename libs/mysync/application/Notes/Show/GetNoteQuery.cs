using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.Notes.Show;

/// <summary><c>mysync notes show &lt;id&gt;</c>: one note, by its full ID, its short ID or at least 4 digits of it.</summary>
public sealed record GetNoteQuery(ShareReference? Share, string IdOrPrefix) : IQuery<GetNoteResponse>;

public sealed record GetNoteResponse(ShareId ShareId, Note Note);

internal sealed class GetNoteQueryHandler(ShareAccess access, INoteStore notes) : IQueryHandler<GetNoteQuery, GetNoteResponse>
{
    public async Task<Result<GetNoteResponse>> Handle(GetNoteQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Result<AccessedShare> share = await access.OpenAsync(query.Share, withName: false, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<GetNoteResponse>(share.Error);
        }

        Result<NoteId> id = await NoteLookup.FindAsync(notes, share.Value.ShareId, query.IdOrPrefix, cancellationToken);
        if (id.IsFailure)
        {
            return Result.Failure<GetNoteResponse>(id.Error);
        }

        Result<Note?> note = await notes.GetAsync(share.Value.ShareId, id.Value, cancellationToken);
        if (note.IsFailure)
        {
            return Result.Failure<GetNoteResponse>(note.Error);
        }

        return note.Value is { } found
            ? new GetNoteResponse(share.Value.ShareId, found)
            : Result.Failure<GetNoteResponse>(NoteErrors.NotFound(query.IdOrPrefix)); // deleted just now
    }
}
