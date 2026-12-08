using SharedKernel;

namespace MySync.Domain.Paths;

/// <summary>Why a local file or folder couldn't be listed, read or searched (<c>mysync mcp</c>'s local tools, CLAUDE.md §10h).</summary>
public static class LocalBrowseErrors
{
    /// <summary>Nothing at that path. Exit 2.</summary>
    public static Error NotFound(string path) => Error.Validation(
        "Local.NotFound",
        $"There is no file or folder at {path}.");

    /// <summary>A folder was named where a file is read. Exit 2.</summary>
    public static Error NotAFile(string path) => Error.Validation(
        "Local.NotAFile",
        $"{path} is a folder, not a file. list_local_folder lists it.");

    /// <summary>A file was named where a folder is listed. Exit 2.</summary>
    public static Error NotAFolder(string path) => Error.Validation(
        "Local.NotAFolder",
        $"{path} is a file, not a folder. read_local_text reads it.");

    /// <summary>A file that isn't text (a NUL near the start, or not UTF-8 or UTF-16 with a BOM). Exit 2.</summary>
    public static Error NotText(string path, long size, string contentType) => Error.Validation(
        "Local.NotText",
        $"{path} isn't a text file ({size} bytes, {contentType}); only text files are read here.");

    /// <summary>A search pattern that isn't a valid regular expression, or is too long. Exit 2.</summary>
    public static Error InvalidPattern(string detail) => Error.Validation(
        "Local.InvalidPattern",
        $"The pattern isn't usable: {detail}");
}
