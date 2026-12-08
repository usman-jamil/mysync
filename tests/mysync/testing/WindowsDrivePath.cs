namespace MySync.Testing;

/// <summary>
/// The fakes model Unix paths (<c>/srv/app</c>); a test on Windows that mixes them with real temp folders
/// hands them drive paths (<c>C:\Users\…\Temp\…</c>). These let a fake take one as absolute.
/// Unix-style paths are untouched, so a backslash in a Unix name stays part of the name.
/// </summary>
internal static class WindowsDrivePath
{
    /// <summary><c>C:\…</c> or <c>C:/…</c>.</summary>
    public static bool IsDrivePath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';

    /// <summary>A drive path with <c>/</c> separators; anything else as it is.</summary>
    public static string ToSlashes(string path) => IsDrivePath(path) ? path.Replace('\\', '/') : path;
}
