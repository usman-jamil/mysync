using SharedKernel;

namespace MySync.Application.Abstractions.FileSystem;

/// <summary>
/// Looking at files anywhere on this machine, for <c>mysync mcp</c>'s local tools (CLAUDE.md §10h):
/// canonical paths, a folder's entries, lines of a text file, a text search. Everything is bounded:
/// entries and matches are capped, a read never holds more than its limit plus one line's cap, and a
/// search stops at its time limit. Reads only; links are never followed while listing or searching.
/// The caller decides which paths are allowed; this only reads what it is given.
/// </summary>
public interface ILocalBrowser
{
    /// <summary>
    /// <paramref name="path"/> made absolute against <paramref name="relativeTo"/>, with <c>..</c> removed,
    /// every link or junction on the way resolved, and each existing segment spelled as on disk. A part
    /// that doesn't exist yet is kept as typed. Never fails for a missing path.
    /// </summary>
    CanonicalPath Canonicalise(string path, string relativeTo);

    /// <summary>The home folder, a drive or volume root, or <c>/</c> (the check <c>init</c> uses).</summary>
    bool IsUnsafeRoot(string fullPath);

    /// <summary>The entries of a folder in ordinal order of their names, at most <paramref name="limit"/>; <paramref name="skip"/> leaves names out.</summary>
    Task<Result<LocalFolderListing>> ListAsync(string folder, int limit, Func<string, bool> skip, CancellationToken cancellationToken);

    /// <summary>Lines of a text file; a file that isn't text is <c>Local.NotText</c>.</summary>
    Task<Result<LocalTextLines>> ReadTextAsync(string file, LocalTextRead request, CancellationToken cancellationToken);

    /// <summary>Lines matching a pattern in a file, or in the text files of a folder and its subfolders.</summary>
    Task<Result<LocalTextSearch>> SearchAsync(string path, LocalTextQuery query, CancellationToken cancellationToken);
}

/// <param name="FullPath">Canonical and absolute.</param>
/// <param name="Kind">What is there: <see cref="LocalEntryKind.None"/> when nothing is (yet).</param>
public sealed record CanonicalPath(string FullPath, LocalEntryKind Kind);

/// <param name="Size">A file's size; <c>null</c> for anything else.</param>
public sealed record LocalItem(string Name, LocalEntryKind Kind, long? Size, DateTimeOffset ModifiedUtc);

/// <param name="Total">Every entry, also those past the limit (not those skipped).</param>
public sealed record LocalFolderListing(IReadOnlyList<LocalItem> Items, int Total);

/// <param name="StartLine">The first line to return, from 1.</param>
/// <param name="MaxBytes">The most UTF-8 bytes of line text to return; a line longer than <paramref name="MaxLineBytes"/> is cut.</param>
public sealed record LocalTextRead(int StartLine, int MaxLines, int MaxBytes, int MaxLineBytes);

/// <param name="Lines">Without their line breaks.</param>
/// <param name="TotalLines">Every line of the file (a last line without a line break counts).</param>
/// <param name="More">Lines follow the last one returned.</param>
/// <param name="LineEndings"><c>lf</c>, <c>crlf</c>, <c>mixed</c> or <c>none</c>, over the lines returned.</param>
/// <param name="CutLines">Line numbers of the lines returned that were longer than the line cap and cut.</param>
/// <param name="InvalidBytesReplaced">Bytes that weren't valid in the file's encoding were shown as U+FFFD.</param>
public sealed record LocalTextLines(
    int StartLine,
    IReadOnlyList<string> Lines,
    long TotalLines,
    bool More,
    string Encoding,
    string LineEndings,
    IReadOnlyList<long> CutLines,
    bool InvalidBytesReplaced,
    long Size);

/// <param name="Regex">A .NET regular expression, run without backtracking; otherwise a plain substring.</param>
/// <param name="Skip">Names (of files or folders, at any depth) not to search.</param>
public sealed record LocalTextQuery(string Pattern, bool Regex, bool IgnoreCase, int MaxMatches, int MaxLineBytes, TimeSpan TimeLimit, Func<string, bool> Skip);

/// <param name="File">The file's full path.</param>
/// <param name="Before">The line before (<c>null</c> on the first line).</param>
/// <param name="After">The line after (<c>null</c> on the last line).</param>
public sealed record LocalTextMatch(string File, long Line, string Text, string? Before, string? After);

/// <param name="More">More matches exist than were returned.</param>
/// <param name="TimedOut">The time limit ended the search; the matches found so far are returned.</param>
public sealed record LocalTextSearch(IReadOnlyList<LocalTextMatch> Matches, int FilesSearched, int FilesSkipped, bool More, bool TimedOut);
