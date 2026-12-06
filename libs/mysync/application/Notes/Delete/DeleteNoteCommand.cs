using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.Notes.Delete;

/// <summary><c>mysync notes delete &lt;id&gt;</c>: removes one note at once (mysync never asks).</summary>
public sealed record DeleteNoteCommand(ShareReference? Share, string IdOrPrefix) : ICommand<DeleteNoteResponse>;

public sealed record DeleteNoteResponse(ShareId ShareId, NoteId Id);

internal sealed class DeleteNoteCommandHandler(ShareAccess access, INoteStore notes) : ICommandHandler<DeleteNoteCommand, DeleteNoteResponse>
{
    public async Task<Result<DeleteNoteResponse>> Handle(DeleteNoteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        Result<AccessedShare> share = await access.OpenAsync(command.Share, withName: false, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<DeleteNoteResponse>(share.Error);
        }

        Result<NoteId> id = await NoteLookup.FindAsync(notes, share.Value.ShareId, command.IdOrPrefix, cancellationToken);
        if (id.IsFailure)
        {
            return Result.Failure<DeleteNoteResponse>(id.Error);
        }

        Result deleted = await notes.DeleteAsync(share.Value.ShareId, id.Value, cancellationToken);
        return deleted.IsSuccess ? new DeleteNoteResponse(share.Value.ShareId, id.Value) : Result.Failure<DeleteNoteResponse>(deleted.Error);
    }
}
