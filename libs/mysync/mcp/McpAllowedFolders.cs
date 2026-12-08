using MySync.Application.Abstractions.FileSystem;
using MySync.Domain.Mcp;
using SharedKernel;

namespace MySync.Mcp;

/// <summary>What a tool's local path is for: what must be there.</summary>
internal enum PathUse
{
    /// <summary>An existing file or folder.</summary>
    Existing,

    /// <summary>A folder that may not exist yet (a clone's or pull's destination).</summary>
    Destination,
}

/// <summary>
/// The local folders <c>mysync mcp</c>'s tools may use (CLAUDE.md §10h), canonical, and the one resolver
/// every local path argument goes through: made absolute against the start folder, <c>..</c>, links and
/// case resolved, then it must be inside one of them and not one of mysync's own files.
/// </summary>
public sealed class McpAllowedFolders
{
    private McpAllowedFolders(IReadOnlyList<string> folders, string startFolder)
    {
        Folders = folders;
        StartFolder = startFolder;
    }

    /// <summary>Canonical. Empty when the connector started in a home folder or a root without <c>--allow</c>.</summary>
    public IReadOnlyList<string> Folders { get; }

    /// <summary>Where the connector was started, canonical: relative paths are resolved against it.</summary>
    public string StartFolder { get; }

    /// <summary>
    /// The folders for <paramref name="requested"/> (<c>--allow</c> and <c>MYSYNC_MCP_ALLOW</c>): each must
    /// exist and not be a home folder or root (<c>Mcp.AllowedFolderMissing</c>, <c>Mcp.AllowedFolderUnsafe</c>:
    /// the CLI exits 2). None requested → the start folder, unless it is a home folder or a root: then none.
    /// </summary>
    public static Result<McpAllowedFolders> Resolve(ILocalBrowser browser, IReadOnlyList<string> requested, string startFolder)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(requested);

        string start = browser.Canonicalise(startFolder, startFolder).FullPath;
        if (requested.Count == 0)
        {
            return new McpAllowedFolders(browser.IsUnsafeRoot(start) ? [] : [start], start);
        }

        List<string> folders = [];
        foreach (string typed in requested.Where(typed => !string.IsNullOrWhiteSpace(typed)))
        {
            CanonicalPath folder = browser.Canonicalise(typed.Trim(), start);
            if (folder.Kind != LocalEntryKind.Directory)
            {
                return Result.Failure<McpAllowedFolders>(McpErrors.AllowedFolderMissing(typed));
            }

            if (browser.IsUnsafeRoot(folder.FullPath))
            {
                return Result.Failure<McpAllowedFolders>(McpErrors.AllowedFolderUnsafe(folder.FullPath));
            }

            if (!folders.Contains(folder.FullPath, StringComparer.Ordinal))
            {
                folders.Add(folder.FullPath);
            }
        }

        return new McpAllowedFolders(folders, start);
    }

    /// <summary>A tool's local path, canonical, if it may be used.</summary>
    internal Result<CanonicalPath> Check(ILocalBrowser browser, string typed)
    {
        if (Folders.Count == 0)
        {
            return Result.Failure<CanonicalPath>(McpErrors.NoAllowedFolder(StartFolder));
        }

        bool windows = OperatingSystem.IsWindows();
        if (windows && Path.IsPathRooted(typed) && !Path.IsPathFullyQualified(typed))
        {
            return Result.Failure<CanonicalPath>(McpErrors.DriveRelativePathNotAllowed(typed, Folders));
        }

        if (!Path.IsPathFullyQualified(typed) && !Folders.Any(folder => AllowedFolderRules.Contains(folder, StartFolder, windows)))
        {
            return Result.Failure<CanonicalPath>(McpErrors.RelativePathNotAllowed(typed, StartFolder, Folders));
        }

        CanonicalPath path = browser.Canonicalise(typed, StartFolder);
        if (!Folders.Any(folder => AllowedFolderRules.Contains(folder, path.FullPath, windows)))
        {
            return Result.Failure<CanonicalPath>(McpErrors.PathNotAllowed(path.FullPath, Folders));
        }

        // Checked on the path as typed too: a link named like mysync's file still names it.
        if (AllowedFolderRules.IsOwnFile(path.FullPath) || AllowedFolderRules.IsOwnFile(typed))
        {
            return Result.Failure<CanonicalPath>(McpErrors.OwnFile(path.FullPath));
        }

        return path;
    }
}
