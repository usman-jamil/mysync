using System.Text;
using MySync.Domain.Manifests;
using MySync.Domain.Text;
using SharedKernel;

namespace MySync.Domain.Notes;

/// <summary>
/// A note on a share (CLAUDE.md §10e): text anyone with the share can add and read. Fixed once
/// written: it can be deleted, never edited. Not a file: not in any manifest or revision.
/// </summary>
public sealed record Note
{
    /// <summary>The most a note's text may be, in UTF-8 bytes.</summary>
    public const int MaxTextBytes = 16 * 1024;

    /// <summary>The most a stored note document is read; anything larger is malformed, never buffered whole.</summary>
    public const int MaxDocumentBytes = 1024 * 1024;

    /// <summary>The stored document's format; a reader refuses a higher one.</summary>
    public const int FormatVersion = 1;

    private Note(NoteId id, DateTimeOffset createdUtc, string author, Revision revision, string text)
    {
        Id = id;
        CreatedUtc = createdUtc;
        Author = author;
        Revision = revision;
        Text = text;
    }

    public NoteId Id { get; }

    public DateTimeOffset CreatedUtc { get; }

    /// <summary>Who wrote it: <c>user@MACHINE</c>.</summary>
    public string Author { get; }

    /// <summary>The share's revision (HEAD) when it was written.</summary>
    public Revision Revision { get; }

    /// <summary>Normalised: <c>\n</c> line endings, no leading blank lines, no trailing white space.</summary>
    public string Text { get; }

    /// <summary>The first line of the text, for lists.</summary>
    public string FirstLine
    {
        get
        {
            int end = Text.IndexOf('\n', StringComparison.Ordinal);
            return end < 0 ? Text : Text[..end];
        }
    }

    /// <summary>
    /// The one place a note's text is checked and normalised, for a new note and for one read back:
    /// line endings become <c>\n</c>; leading blank lines and trailing white space go; control
    /// characters other than <c>\n</c> and <c>\t</c> (and unpaired surrogates) are refused, so a note
    /// can never carry terminal escape sequences; empty is refused; more than 16 KiB of UTF-8 is refused.
    /// </summary>
    public static Result<Note> Create(NoteId id, DateTimeOffset createdUtc, string author, Revision revision, string text)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(author);
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(text);

        Result<string> normalised = NormaliseText(text);
        return normalised.IsSuccess
            ? new Note(id, createdUtc, author, revision, normalised.Value)
            : Result.Failure<Note>(normalised.Error);
    }

    /// <summary>The text as <see cref="Create"/> would store it, or why it can't be a note.</summary>
    public static Result<string> NormaliseText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        if (TextChecks.HasUnpairedSurrogate(lines))
        {
            return Result.Failure<string>(NoteErrors.InvalidText("it isn't valid text"));
        }

        if (lines.Any(c => c is not ('\n' or '\t') && char.IsControl(c)))
        {
            return Result.Failure<string>(NoteErrors.InvalidText("it contains control characters"));
        }

        string trimmed = TrimLeadingBlankLines(lines).TrimEnd();
        if (trimmed.Length == 0)
        {
            return Result.Failure<string>(NoteErrors.Empty);
        }

        return Encoding.UTF8.GetByteCount(trimmed) > MaxTextBytes
            ? Result.Failure<string>(NoteErrors.TooLong(MaxTextBytes))
            : trimmed;
    }

    private static string TrimLeadingBlankLines(string text)
    {
        int start = 0;
        while (true)
        {
            int end = text.IndexOf('\n', start);
            if (end < 0 || !string.IsNullOrWhiteSpace(text[start..end]))
            {
                return text[start..];
            }

            start = end + 1;
        }
    }
}
