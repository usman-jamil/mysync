using MySync.Domain.State;

namespace MySync.Domain.Mcp;

/// <summary>
/// Whether a canonical local path is inside an allowed folder of <c>mysync mcp</c> (CLAUDE.md §10h).
/// Pure string rules over paths already canonicalised (<c>..</c> removed, links resolved, on-disk case),
/// for either flavour, so the Windows forms are tested on every OS.
/// </summary>
public static class AllowedFolderRules
{
    /// <summary>
    /// <paramref name="path"/> is <paramref name="folder"/> or under it: a whole-segment prefix, so
    /// <c>/work-private</c> is not under <c>/work</c>. Windows compares ignoring case and either separator,
    /// and refuses device paths (<c>\\?\</c>, <c>\\.\</c>), which skip the normalisation canonicalising relies on.
    /// </summary>
    public static bool Contains(string folder, string path, bool windows)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(path);

        if (windows && (IsDevicePath(folder) || IsDevicePath(path)))
        {
            return false;
        }

        string root = Normalise(folder, windows);
        string candidate = Normalise(path, windows);
        if (root.Length == 0 || candidate.Length == 0)
        {
            return false;
        }

        StringComparison comparison = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(root, candidate, comparison))
        {
            return true;
        }

        char separator = windows ? '\\' : '/';
        string prefix = root.EndsWith(separator) ? root : root + separator;
        return candidate.StartsWith(prefix, comparison);
    }

    /// <summary>A path naming one of mysync's own files or folders (<c>.mysynctool</c>, its lock, log, staging, the interface lock) anywhere in it.</summary>
    public static bool IsOwnFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path
            .Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Any(IsOwnName);
    }

    /// <summary>One of mysync's own names. Ignores case: on Windows and macOS <c>.MySyncTool</c> is the same file.</summary>
    public static bool IsOwnName(string name) => StateFileNames.AlwaysIgnored.Contains(name, StringComparer.OrdinalIgnoreCase);

    private static bool IsDevicePath(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)
        || path.StartsWith("//?/", StringComparison.Ordinal) || path.StartsWith("//./", StringComparison.Ordinal);

    private static string Normalise(string path, bool windows)
    {
        string normalised = windows ? path.Replace('/', '\\') : path;
        char separator = windows ? '\\' : '/';

        // "/" and "C:\" keep their separator; anything longer loses a trailing one.
        while (normalised.Length > 1 && normalised[^1] == separator && !(windows && normalised.Length == 3 && normalised[1] == ':'))
        {
            normalised = normalised[..^1];
        }

        return normalised;
    }
}
