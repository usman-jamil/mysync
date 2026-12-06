using FluentValidation;
using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Application.Sync;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.Notes.List;

/// <summary>
/// <c>mysync notes</c> (CLAUDE.md §10e): the newest notes first, how many there are, and the ones
/// that couldn't be read as warnings. Only the notes returned are downloaded, a few at once.
/// </summary>
/// <param name="Limit">The newest this many; <c>null</c> for all.</param>
public sealed record ListNotesQuery(ShareReference? Share = null, int? Limit = null) : IQuery<NoteListResponse>;

/// <param name="Total">Every note in the share (what the listing found), not just those returned.</param>
/// <param name="Notes">Newest first. A note deleted while it was listed is left out, without a warning.</param>
/// <param name="Warnings">Notes that couldn't be read (<c>Notes.Malformed</c>, <c>Notes.UnsupportedFormat</c>), naming the blob.</param>
public sealed record NoteListResponse(ShareId ShareId, ShareName? ShareName, int Total, IReadOnlyList<Note> Notes, IReadOnlyList<Error> Warnings);

internal sealed class ListNotesQueryValidator : AbstractValidator<ListNotesQuery>
{
    public ListNotesQueryValidator()
    {
        RuleFor(query => query.Limit).GreaterThan(0).When(query => query.Limit is not null).WithMessage("--limit must be at least 1.");
    }
}

internal sealed class ListNotesQueryHandler(ShareAccess access, INoteStore notes, SyncOptions options) : IQueryHandler<ListNotesQuery, NoteListResponse>
{
    public async Task<Result<NoteListResponse>> Handle(ListNotesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Result<AccessedShare> share = await access.OpenAsync(query.Share, withName: true, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<NoteListResponse>(share.Error);
        }

        ShareId shareId = share.Value.ShareId;
        List<NoteId> ids = [];
        List<Error> warnings = [];
        await foreach (Result<NoteId> item in notes.ListIdsAsync(shareId, cancellationToken))
        {
            if (item.IsSuccess)
            {
                ids.Add(item.Value);
            }
            else if (item.Error.Code == "Notes.Malformed")
            {
                warnings.Add(item.Error);
            }
            else
            {
                return Result.Failure<NoteListResponse>(item.Error);
            }
        }

        List<NoteId> wanted = [.. NoteId.Order(ids).Reverse().Take(query.Limit ?? int.MaxValue)];
        var read = new Result<Note?>[wanted.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, wanted.Count),
            new ParallelOptions { MaxDegreeOfParallelism = options.MaxParallelism, CancellationToken = cancellationToken },
            async (index, token) => read[index] = await notes.GetAsync(shareId, wanted[index], token));

        List<Note> found = [];
        foreach (Result<Note?> note in read)
        {
            if (note.IsFailure)
            {
                if (note.Error.Code is not ("Notes.Malformed" or "Notes.UnsupportedFormat"))
                {
                    return Result.Failure<NoteListResponse>(note.Error);
                }

                warnings.Add(note.Error);
            }
            else if (note.Value is { } value)
            {
                found.Add(value);
            }
        }

        return new NoteListResponse(shareId, share.Value.Name, ids.Count, found, warnings);
    }
}
