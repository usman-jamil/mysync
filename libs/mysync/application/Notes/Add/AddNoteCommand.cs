using MySync.Application.Abstractions.Environment;
using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.Notes.Add;

/// <summary>
/// <c>mysync notes add</c> (CLAUDE.md §10e): a new note on the share, with this machine as its author,
/// the writer's clock as its time and HEAD's revision. Writes the note and nothing else.
/// </summary>
/// <param name="Share">A share's name or ID; <c>null</c> for this folder's share.</param>
/// <param name="Text">The text, normalised and checked by <see cref="Note.Create"/>.</param>
public sealed record AddNoteCommand(ShareReference? Share, string Text) : ICommand<AddNoteResponse>;

/// <param name="ShareName">The share's name for output; <c>null</c> for a share without one.</param>
public sealed record AddNoteResponse(ShareId ShareId, ShareName? ShareName, Note Note);

internal sealed class AddNoteCommandHandler(ShareAccess access, INoteStore notes, IMachineIdentity machine, IDateTimeProvider clock)
    : ICommandHandler<AddNoteCommand, AddNoteResponse>
{
    /// <summary>A new random ID after an ID collision (same millisecond, same 32 random bits), this many times.</summary>
    internal const int MaxIdAttempts = 5;

    public async Task<Result<AddNoteResponse>> Handle(AddNoteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // The text first: a note that can't be written needs no storage.
        Result<string> text = Note.NormaliseText(command.Text);
        if (text.IsFailure)
        {
            return Result.Failure<AddNoteResponse>(text.Error);
        }

        Result<AccessedShare> share = await access.OpenAsync(command.Share, withName: true, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<AddNoteResponse>(share.Error);
        }

        Error? last = null;
        for (int attempt = 0; attempt < MaxIdAttempts; attempt++)
        {
            var id = NoteId.New(new DateTimeOffset(clock.UtcNow, TimeSpan.Zero));
            Result<Note> note = Note.Create(id, id.CreatedUtc, machine.Name, share.Value.Head.Revision, text.Value);
            if (note.IsFailure)
            {
                return Result.Failure<AddNoteResponse>(note.Error);
            }

            Result created = await notes.CreateAsync(share.Value.ShareId, note.Value, cancellationToken);
            if (created.IsSuccess)
            {
                return new AddNoteResponse(share.Value.ShareId, share.Value.Name, note.Value);
            }

            if (created.Error.Code != "Storage.AlreadyExists")
            {
                return Result.Failure<AddNoteResponse>(created.Error);
            }

            last = created.Error;
        }

        return Result.Failure<AddNoteResponse>(last!);
    }
}
