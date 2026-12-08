using MySync.Domain.Manifests;
using MySync.Domain.Paths;

namespace MySync.Domain.Sync.Push;

/// <summary>
/// One push folder of a share, <c>&lt;host&gt;/&lt;timestamp&gt;[-n]</c> at its root (CLAUDE.md §10b), with what it holds.
/// </summary>
/// <param name="Number">The <c>-n</c> suffix of two pushes started in one second (1 without one).</param>
public sealed record PushFolder(string Host, string Folder, DateTimeOffset StartedUtc, int Number, int Files, long Bytes)
{
    /// <summary>Its share path, what <c>mysync pull &lt;share&gt; &lt;path&gt;</c> takes.</summary>
    public string Path => $"{Host}{SharePath.Separator}{Folder}";
}

/// <summary>
/// The push folders a manifest holds: a top-level folder with a child named like a push folder
/// (<see cref="PushTarget.TryParseFolderName(string, out DateTimeOffset, out int)"/>). What <c>pull --latest</c>
/// chooses from and <c>list_pushes</c> shows.
/// </summary>
public static class PushFolders
{
    /// <summary>Newest first (start time, then <c>-n</c>), then by host and folder in ordinal order.</summary>
    public static IReadOnlyList<PushFolder> Find(IReadOnlyDictionary<SharePath, ManifestEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        Dictionary<(string Host, string Folder), (DateTimeOffset Started, int Number, int Files, long Bytes)> found = [];
        foreach ((SharePath path, ManifestEntry entry) in entries)
        {
            IReadOnlyList<string> segments = path.Segments;

            // A push folder is a folder: something below it, or an empty-folder entry.
            bool isFolder = segments.Count > 2 || segments.Count == 2 && entry is DirectoryEntry;
            if (!isFolder || !PushTarget.TryParseFolderName(segments[1], out DateTimeOffset started, out int number))
            {
                continue;
            }

            (string, string) key = (segments[0], segments[1]);
            (DateTimeOffset Started, int Number, int Files, long Bytes) totals = found.GetValueOrDefault(key, (started, number, 0, 0L));
            if (entry is FileEntry file)
            {
                totals = (totals.Started, totals.Number, totals.Files + 1, totals.Bytes + file.Size);
            }

            found[key] = totals;
        }

        return [.. found
            .Select(pair => new PushFolder(pair.Key.Host, pair.Key.Folder, pair.Value.Started, pair.Value.Number, pair.Value.Files, pair.Value.Bytes))
            .OrderByDescending(push => push.StartedUtc)
            .ThenByDescending(push => push.Number)
            .ThenBy(push => push.Host, StringComparer.Ordinal)
            .ThenBy(push => push.Folder, StringComparer.Ordinal)];
    }
}
