using SharedKernel;

namespace MySync.Domain.Notes;

/// <summary>
/// What a user typed for a note (a full ID, the 8-digit short ID, or at least 4 of its first digits,
/// in any case) → one of the share's note IDs, <c>Notes.NotFound</c> or <c>Notes.AmbiguousId</c>.
/// </summary>
public static class NoteIdResolver
{
    public const int MinPrefixLength = 4;

    public static Result<NoteId> Resolve(string typed, IEnumerable<NoteId> ids)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(ids);
        string wanted = typed.Trim();

        if (NoteId.TryParse(wanted, out NoteId? full))
        {
            return ids.Contains(full) ? full : Result.Failure<NoteId>(NoteErrors.NotFound(typed));
        }

        if (wanted.Length is < MinPrefixLength or > NoteId.ShortIdLength || !wanted.All(char.IsAsciiHexDigit))
        {
            return Result.Failure<NoteId>(NoteErrors.NotFound(typed));
        }

        List<NoteId> matches = [.. NoteId.Order(ids.Where(id => id.ShortId.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)).Distinct())];
        return matches.Count switch
        {
            0 => Result.Failure<NoteId>(NoteErrors.NotFound(typed)),
            1 => matches[0],
            _ => Result.Failure<NoteId>(NoteErrors.AmbiguousId(typed, matches)),
        };
    }
}
