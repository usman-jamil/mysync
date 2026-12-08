using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using SharedKernel;

namespace MySync.Domain.Shares.Browse;

public enum ShareItemKind
{
    File,
    Folder,
}

/// <summary>
/// One entry directly under a folder of a share: a file, or a folder with what is under it rolled up.
/// </summary>
/// <param name="Path">Its share path.</param>
/// <param name="Bytes">A file's size; for a folder, the sum of every file under it.</param>
/// <param name="FileCount">1 for a file; for a folder, every file under it.</param>
/// <param name="ModifiedUtc">A file's mtime; for a folder, the newest file's under it (<c>null</c> when it holds none).</param>
public sealed record ShareFolderItem(string Name, string Path, ShareItemKind Kind, long Bytes, int FileCount, DateTimeOffset? ModifiedUtc);

/// <summary>The entries directly under one folder of a manifest, in ordinal order of their names (CLAUDE.md §10h, <c>list_share_files</c>).</summary>
public static class ShareFolderListing
{
    /// <param name="folder">A folder of the share; <c>null</c> for its root.</param>
    public static Result<IReadOnlyList<ShareFolderItem>> List(IReadOnlyDictionary<SharePath, ManifestEntry> entries, SharePath? folder)
    {
        ArgumentNullException.ThrowIfNull(entries);

        int depth = folder?.Segments.Count ?? 0;
        bool found = folder is null;
        Dictionary<string, Accumulator> items = new(StringComparer.Ordinal);
        foreach ((SharePath path, ManifestEntry entry) in entries)
        {
            if (folder is not null && path.Equals(folder))
            {
                if (entry is FileEntry)
                {
                    return Result.Failure<IReadOnlyList<ShareFolderItem>>(BrowseErrors.NotAFolder(folder.Value));
                }

                found = true;
                continue;
            }

            if (folder is not null && !path.IsUnder(folder))
            {
                continue;
            }

            found = true;
            IReadOnlyList<string> segments = path.Segments;
            string name = segments[depth];
            bool direct = segments.Count == depth + 1;
            if (!items.TryGetValue(name, out Accumulator? item))
            {
                string itemPath = folder is null ? name : $"{folder.Value}{SharePath.Separator}{name}";
                item = new Accumulator(name, itemPath, direct && entry is FileEntry ? ShareItemKind.File : ShareItemKind.Folder);
                items.Add(name, item);
            }

            if (entry is FileEntry file)
            {
                item.Add(file);
            }
        }

        if (!found)
        {
            return Result.Failure<IReadOnlyList<ShareFolderItem>>(BrowseErrors.PathNotFound(folder!.Value));
        }

        return Result.Success<IReadOnlyList<ShareFolderItem>>([.. items.Values
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .Select(item => item.ToItem())]);
    }

    private sealed class Accumulator(string name, string path, ShareItemKind kind)
    {
        private long _bytes;
        private int _files;
        private DateTimeOffset? _modified;

        public string Name { get; } = name;

        public void Add(FileEntry file)
        {
            _bytes += file.Size;
            _files++;
            if (_modified is null || file.MtimeUtc > _modified)
            {
                _modified = file.MtimeUtc;
            }
        }

        public ShareFolderItem ToItem() => new(Name, path, kind, _bytes, _files, _modified);
    }
}

/// <summary>Why a share folder couldn't be listed.</summary>
public static class BrowseErrors
{
    /// <summary>Neither a folder with entries nor an empty-folder entry in HEAD. Exit 2.</summary>
    public static Error PathNotFound(string path) => Error.Validation(
        "Browse.PathNotFound",
        $"The share has no folder '{PathErrors.Display(path)}'. List its root (no path) to see what it holds.");

    /// <summary>The path is a file. Exit 2.</summary>
    public static Error NotAFolder(string path) => Error.Validation(
        "Browse.NotAFolder",
        $"'{PathErrors.Display(path)}' is a file in the share, not a folder. List its folder instead.");
}
