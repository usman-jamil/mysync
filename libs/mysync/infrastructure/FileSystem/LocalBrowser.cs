using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using MySync.Application.Abstractions.FileSystem;
using MySync.Domain.Paths;
using MySync.Domain.Publishing;
using SharedKernel;

namespace MySync.Infrastructure.FileSystem;

/// <summary>
/// <see cref="ILocalBrowser"/> on the real disk (CLAUDE.md §10h): <c>mysync mcp</c>'s view of local files.
/// Reads only. Links are resolved when a path is canonicalised (so the caller checks where a path really
/// leads) and never followed while listing or searching (so a walk stays where it started).
/// </summary>
internal sealed class LocalBrowser : ILocalBrowser
{
    /// <summary>Links followed for one path before giving up (as the OS's <c>ELOOP</c>).</summary>
    private const int MaxLinks = 40;

    public CanonicalPath Canonicalise(string path, string relativeTo)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentException.ThrowIfNullOrEmpty(relativeTo);

        int links = 0;
        return Resolve(Path.GetFullPath(path, relativeTo), ref links);
    }

    public bool IsUnsafeRoot(string fullPath) => UnsafeRoots.IsUnsafe(fullPath);

    public Task<Result<LocalFolderListing>> ListAsync(string folder, int limit, Func<string, bool> skip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(skip);

        DirectoryInfo directory = new(folder);
        if (!directory.Exists)
        {
            return Task.FromResult(File.Exists(folder)
                ? Result.Failure<LocalFolderListing>(LocalBrowseErrors.NotAFolder(folder))
                : Result.Failure<LocalFolderListing>(LocalBrowseErrors.NotFound(folder)));
        }

        try
        {
            List<LocalItem> items = [];
            foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos("*", Options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!skip(entry.Name))
                {
                    items.Add(ToItem(entry));
                }
            }

            items.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
            return Task.FromResult(Result.Success(new LocalFolderListing([.. items.Take(limit)], items.Count)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(Result.Failure<LocalFolderListing>(LocalFileErrors.Unreadable(folder, exception.Message)));
        }
    }

    public async Task<Result<LocalTextLines>> ReadTextAsync(string file, LocalTextRead request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<FileInfo> info = OpenableFile(file);
        if (info.IsFailure)
        {
            return Result.Failure<LocalTextLines>(info.Error);
        }

        long size = info.Value.Length;
        if (size == 0)
        {
            // Never opened: FIFOs, sockets and devices report 0 too, and a read could block.
            return new LocalTextLines(request.StartLine, [], 0, More: false, "utf-8", "none", [], InvalidBytesReplaced: false, 0);
        }

        try
        {
            await using TextLines? text = await TextLines.OpenAsync(file, cancellationToken);
            if (text is null)
            {
                return Result.Failure<LocalTextLines>(LocalBrowseErrors.NotText(file, size, ContentTypeMap.For(Path.GetFileName(file))));
            }

            List<string> lines = [];
            List<long> cutLines = [];
            HashSet<string> endings = new(StringComparer.Ordinal);
            int bytes = 0;
            bool full = false;
            long total = 0;
            await foreach (TextLine line in text.ReadAsync(request.MaxLineBytes, cancellationToken))
            {
                total = line.Number;
                if (full || line.Number < request.StartLine)
                {
                    continue;
                }

                int lineBytes = Encoding.UTF8.GetByteCount(line.Text);
                if (lines.Count == request.MaxLines || lines.Count > 0 && bytes + lineBytes > request.MaxBytes)
                {
                    full = true;
                    continue;
                }

                lines.Add(line.Text);
                bytes += lineBytes;
                if (line.Cut)
                {
                    cutLines.Add(line.Number);
                }

                if (line.Ending.Length > 0)
                {
                    endings.Add(line.Ending);
                }
            }

            string style = endings.Count switch
            {
                0 => "none",
                1 => endings.Contains("\r\n") ? "crlf" : "lf",
                _ => "mixed",
            };
            bool more = total > request.StartLine - 1 + lines.Count;
            return new LocalTextLines(request.StartLine, lines, total, more, text.Encoding, style, cutLines, text.InvalidBytesReplaced, size);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result.Failure<LocalTextLines>(LocalFileErrors.Unreadable(file, exception.Message));
        }
    }

    public async Task<Result<LocalTextSearch>> SearchAsync(string path, LocalTextQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        Result<Func<string, bool>> matcher = Matcher(query);
        if (matcher.IsFailure)
        {
            return Result.Failure<LocalTextSearch>(matcher.Error);
        }

        bool isFolder = Directory.Exists(path);
        if (!isFolder && !File.Exists(path))
        {
            return Result.Failure<LocalTextSearch>(LocalBrowseErrors.NotFound(path));
        }

        Search search = new(query, matcher.Value, Stopwatch.StartNew());
        IEnumerable<string> files = isFolder ? Walk(path, query.Skip) : [path];
        foreach (string file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (search.Stopped)
            {
                break;
            }

            await search.FileAsync(file, cancellationToken);
        }

        return new LocalTextSearch(search.Matches, search.FilesSearched, search.FilesSkipped, search.More, search.TimedOut);
    }

    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    private static readonly EnumerationOptions CaseInsensitive = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        MatchCasing = MatchCasing.CaseInsensitive,
        MatchType = MatchType.Simple,
    };

    private static LocalItem ToItem(FileSystemInfo entry)
    {
        LocalEntryKind kind = entry is DirectoryInfo ? LocalEntryKind.Directory : LocalEntryKind.File;
        if (entry.LinkTarget is not null)
        {
            kind = LocalEntryKind.Other; // a link: shown, never followed
        }

        long? size = kind == LocalEntryKind.File ? ((FileInfo)entry).Length : null;
        return new LocalItem(entry.Name, kind, size, new DateTimeOffset(entry.LastWriteTimeUtc, TimeSpan.Zero));
    }

    private static Result<FileInfo> OpenableFile(string file)
    {
        if (Directory.Exists(file))
        {
            return Result.Failure<FileInfo>(LocalBrowseErrors.NotAFile(file));
        }

        FileInfo info = new(file);
        return info.Exists ? info : Result.Failure<FileInfo>(LocalBrowseErrors.NotFound(file));
    }

    // Files under a folder in ordinal order, depth first; links are not entered or read, and skipped names never.
    private static IEnumerable<string> Walk(string root, Func<string, bool> skip)
    {
        Stack<string> folders = new([root]);
        while (folders.Count > 0)
        {
            string folder = folders.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = [.. new DirectoryInfo(folder).EnumerateFileSystemInfos("*", Options)];
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            entries.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
            List<string> subfolders = [];
            foreach (FileSystemInfo entry in entries)
            {
                if (skip(entry.Name) || entry.LinkTarget is not null)
                {
                    continue;
                }

                if (entry is DirectoryInfo)
                {
                    subfolders.Add(entry.FullName);
                }
                else
                {
                    yield return entry.FullName;
                }
            }

            for (int index = subfolders.Count - 1; index >= 0; index--)
            {
                folders.Push(subfolders[index]);
            }
        }
    }

    private static Result<Func<string, bool>> Matcher(LocalTextQuery query)
    {
        if (query.Pattern.Length == 0)
        {
            return Result.Failure<Func<string, bool>>(LocalBrowseErrors.InvalidPattern("it is empty."));
        }

        if (!query.Regex)
        {
            StringComparison comparison = query.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string pattern = query.Pattern;
            return Result.Success<Func<string, bool>>(line => line.Contains(pattern, comparison));
        }

        // Without backtracking, so no pattern can take exponential time on a line (as .mysyncignore's, CLAUDE.md §7).
        RegexOptions options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | (query.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        try
        {
            Regex regex = new(query.Pattern, options, query.TimeLimit);
            return Result.Success<Func<string, bool>>(regex.IsMatch);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return Result.Failure<Func<string, bool>>(LocalBrowseErrors.InvalidPattern(exception.Message));
        }
    }

    private CanonicalPath Resolve(string fullPath, ref int links)
    {
        string root = Path.GetPathRoot(fullPath) ?? "";
        if (root.Length == 0)
        {
            return new CanonicalPath(fullPath, LocalEntryKind.None);
        }

        string current = OperatingSystem.IsWindows() && root.Length >= 2 && root[1] == ':'
            ? char.ToUpperInvariant(root[0]) + root[1..]
            : root;
        string[] segments = fullPath[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        LocalEntryKind kind = LocalEntryKind.Directory;
        for (int index = 0; index < segments.Length; index++)
        {
            FileSystemInfo? entry = Find(current, segments[index]);
            if (entry is null)
            {
                // Missing from here on: the rest as typed.
                return new CanonicalPath(Path.Combine([current, .. segments[index..]]), LocalEntryKind.None);
            }

            if (entry.LinkTarget is { } target)
            {
                if (++links > MaxLinks)
                {
                    return new CanonicalPath(Path.Combine([current, .. segments[index..]]), LocalEntryKind.Other);
                }

                CanonicalPath resolved = Resolve(Path.GetFullPath(target, current), ref links);
                if (resolved.Kind == LocalEntryKind.None && index < segments.Length - 1)
                {
                    return new CanonicalPath(Path.Combine([resolved.FullPath, .. segments[(index + 1)..]]), LocalEntryKind.None);
                }

                current = resolved.FullPath;
                kind = resolved.Kind;
                continue;
            }

            current = Path.Combine(current, entry.Name);
            kind = entry is DirectoryInfo ? LocalEntryKind.Directory : LocalEntryKind.File;
        }

        return new CanonicalPath(current, kind);
    }

    // The entry a segment names, spelled as on disk: the exact name first, else (where the disk ignores
    // case) the one the system opens. A dangling link is found too.
    private static FileSystemInfo? Find(string folder, string name)
    {
        string candidate = Path.Combine(folder, name);
        FileInfo asFile = new(candidate);
        bool exists = Path.Exists(candidate) || asFile.LinkTarget is not null;
        if (!exists)
        {
            return null;
        }

        try
        {
            bool wildcard = name.AsSpan().IndexOfAny('*', '?') >= 0;
            FileSystemInfo[] matches = [.. new DirectoryInfo(folder)
                .EnumerateFileSystemInfos(wildcard ? "*" : name, CaseInsensitive)
                .Where(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))];
            return matches.FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.Ordinal))
                ?? (matches.Length == 1 ? matches[0] : Fallback(candidate, asFile));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Fallback(candidate, asFile); // an unlistable folder: as typed
        }
    }

    private static FileSystemInfo Fallback(string candidate, FileInfo asFile) =>
        asFile.LinkTarget is null && Directory.Exists(candidate) ? new DirectoryInfo(candidate) : asFile;

    /// <summary>One search's state: matches so far, counters, the clock.</summary>
    private sealed class Search(LocalTextQuery query, Func<string, bool> isMatch, Stopwatch clock)
    {
        public List<LocalTextMatch> Matches { get; } = [];

        public int FilesSearched { get; private set; }

        public int FilesSkipped { get; private set; }

        public bool More { get; private set; }

        public bool TimedOut { get; private set; }

        public bool Stopped
        {
            get
            {
                TimedOut |= clock.Elapsed > query.TimeLimit;
                return More || TimedOut;
            }
        }

        public async Task FileAsync(string file, CancellationToken cancellationToken)
        {
            if (IsEmptyOrSpecial(file))
            {
                FilesSearched++;
                return;
            }

            try
            {
                await using TextLines? text = await TextLines.OpenAsync(file, cancellationToken);
                if (text is null)
                {
                    FilesSkipped++;
                    return;
                }

                FilesSearched++;
                await LinesAsync(file, text, cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                FilesSkipped++;
            }
        }

        private async Task LinesAsync(string file, TextLines text, CancellationToken cancellationToken)
        {
            string? previous = null;
            int waitingForAfter = -1;
            await foreach (TextLine line in text.ReadAsync(query.MaxLineBytes, cancellationToken))
            {
                if (waitingForAfter >= 0)
                {
                    Matches[waitingForAfter] = Matches[waitingForAfter] with { After = line.Text };
                    waitingForAfter = -1;
                }

                if (clock.Elapsed > query.TimeLimit)
                {
                    TimedOut = true;
                    return;
                }

                bool matched;
                try
                {
                    matched = isMatch(line.Text);
                }
                catch (RegexMatchTimeoutException)
                {
                    TimedOut = true;
                    return;
                }

                if (matched)
                {
                    if (Matches.Count == query.MaxMatches)
                    {
                        More = true;
                        return;
                    }

                    Matches.Add(new LocalTextMatch(file, line.Number, line.Text, previous, null));
                    waitingForAfter = Matches.Count - 1;
                }

                previous = line.Text;
            }
        }

        // Size 0: nothing to find, and FIFOs, sockets and devices report 0 too (a read could block).
        private static bool IsEmptyOrSpecial(string file)
        {
            try
            {
                return new FileInfo(file).Length == 0;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }
    }
}
