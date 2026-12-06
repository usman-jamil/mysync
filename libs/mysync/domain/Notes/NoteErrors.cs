using System.Globalization;
using SharedKernel;

namespace MySync.Domain.Notes;

/// <summary>Why a note couldn't be added, found or read (CLAUDE.md §10e). No message ever quotes a note's text.</summary>
public static class NoteErrors
{
    public static readonly Error Empty = Error.Validation(
        "Notes.Empty", "The note is empty. Give the text, pipe it in, or use --file.");

    public static Error TooLong(int limitBytes) => Error.Validation(
        "Notes.TooLong",
        string.Create(CultureInfo.InvariantCulture, $"The note is too long: at most {limitBytes / 1024} KiB of text."));

    /// <summary>Control characters (other than line breaks and tabs), or text that isn't text.</summary>
    public static Error InvalidText(string detail) => Error.Validation(
        "Notes.InvalidText", $"That can't be a note: {detail}.");

    public static Error NotFound(string typed) => Error.NotFound(
        "Notes.NotFound", $"No note '{Shown(typed)}' in this share. List them with: mysync notes --all");

    public static Error AmbiguousId(string prefix, IReadOnlyList<NoteId> matches)
    {
        ArgumentNullException.ThrowIfNull(matches);
        return Error.Validation(
            "Notes.AmbiguousId",
            $"'{Shown(prefix)}' matches {matches.Count} notes ({string.Join(", ", matches.Select(id => id.Value))}). Type more of the ID.");
    }

    /// <summary>A stored note that can't be read, or whose ID isn't its blob's name. Reported (naming the blob, never its content), not fatal.</summary>
    public static Error Malformed(string blobName) => Error.Problem(
        "Notes.Malformed", $"'{blobName}' isn't a note this mysync can read; it was skipped.");

    public static Error UnsupportedFormat(string blobName, int format) => Error.Problem(
        "Notes.UnsupportedFormat",
        string.Create(CultureInfo.InvariantCulture, $"'{blobName}' uses note format {format}, which is newer than this mysync supports. Upgrade mysync."));

    // What the user typed, made safe to print: control characters as \uXXXX, cut at 40.
    private static string Shown(string typed)
    {
        string cut = typed.Length > 40 ? typed[..40] + "…" : typed;
        return string.Concat(cut.Select(c => char.IsControl(c) ? string.Create(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}") : c.ToString()));
    }
}
