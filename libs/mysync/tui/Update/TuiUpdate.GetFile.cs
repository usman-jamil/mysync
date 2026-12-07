using System.Collections.Immutable;
using MySync.Application.Session;
using MySync.Application.Sync.Pull;
using MySync.Domain.Sync.Pull;
using MySync.Tui.Effects;
using MySync.Tui.Messages;
using MySync.Tui.Rendering;
using MySync.Tui.State;

namespace MySync.Tui.Update;

/// <summary>
/// <c>g</c>: get the share's version of the highlighted file (CLAUDE.md §10d), saved into a folder by
/// the rules <c>mysync pull</c> follows: never into this share's folder, never over a different file.
/// Not a job: it doesn't wait for one; the banner row shows its progress and Esc cancels it.
/// </summary>
public static partial class TuiUpdate
{
    private static readonly char[] PathSeparators = ['/', '\\'];

    /// <summary>The rows <c>g</c> works on: files the share has (as far as the status tells).</summary>
    internal static bool HasSharesVersion(ListRow row) => !row.IsFolder && row.Entry is { IsFolder: false } entry && IsInShare(entry);

    private static TuiState OpenGetFile(TuiState state)
    {
        if (state.Getting is not null)
        {
            return state with { Banner = new Banner("Wait for the file to be saved, or press Esc to cancel it.", Role.Muted) };
        }

        if (state.SelectedRow is not { } row)
        {
            return state;
        }

        if (row.IsFolder)
        {
            return state with { Banner = new Banner("Only a single file can be got here. Get a folder with mysync pull.", Role.Muted) };
        }

        if (!HasSharesVersion(row))
        {
            return state with { Banner = new Banner("The share has no version of this file.", Role.Muted) };
        }

        string folder = state.Options.DownloadFolder;
        return state with { Dialog = new GetFileDialog(row.Path, row.Entry?.Size, folder, GetFileError(state, folder)), Banner = null };
    }

    private static (TuiState, ImmutableArray<Effect>) OnGetFileKey(TuiState state, GetFileDialog dialog, KeyInput key)
    {
        switch (key.Code)
        {
            case KeyCode.Escape:
                return (state with { Dialog = null }, None);
            case KeyCode.Enter:
                if (dialog.Folder.Trim().Length == 0 || dialog.Error is not null || state.Getting is not null)
                {
                    return (state, None);
                }

                string full = FullFolder(state.Options, dialog.Folder.Trim());
                return (
                    state with { Dialog = null, Getting = new GetFileView(dialog.Path, full, dialog.Size, 0) },
                    [new SaveShareFile(dialog.Path, full)]);
            case KeyCode.Backspace:
                return (WithFolder(state, dialog, DropLast(dialog.Folder)), None);
            case KeyCode.Character when !char.IsControl(key.Character):
                return (WithFolder(state, dialog, dialog.Folder + key.Character), None);
            default:
                return (state, None);
        }
    }

    private static TuiState WithFolder(TuiState state, GetFileDialog dialog, string folder) =>
        state with { Dialog = dialog with { Folder = folder, Error = GetFileError(state, folder) } };

    /// <summary>
    /// The line under the folder field: a folder inside this share's folder is refused, as pull refuses
    /// it (the copy would be synced back as a new file). Pull checks again, on disk, when it runs.
    /// </summary>
    internal static string? GetFileError(TuiState state, string folder)
    {
        string text = folder.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        string full = FullFolder(state.Options, text);
        string root = Normalise(state.Options.FolderPath);
        bool inside = string.Equals(full, root, StringComparison.Ordinal)
            || full.StartsWith(root.TrimEnd('/', '\\') + Separator(root), StringComparison.Ordinal);
        return inside ? PullErrors.DestinationIsTheShare(root, state.Status?.ShareLabel ?? "this share").Description : null;
    }

    /// <summary>
    /// The folder as a full path: <c>~</c> is the home folder, a relative one is relative to this folder
    /// (where the interface was started), and <c>.</c> and <c>..</c> are worked out. No disk is read.
    /// </summary>
    internal static string FullFolder(TuiOptions options, string typed)
    {
        string path = typed;
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            path = options.HomeFolder + path[1..];
        }
        else if (!IsRooted(path))
        {
            path = options.FolderPath.TrimEnd('/', '\\') + Separator(options.FolderPath) + path;
        }

        return Normalise(path);
    }

    private static bool IsRooted(string path) =>
        path.StartsWith('/') || path.StartsWith('\\') || path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';

    private static string Separator(string path) => path.Contains('\\', StringComparison.Ordinal) && !path.Contains('/', StringComparison.Ordinal) ? "\\" : "/";

    /// <summary>A rooted path with <c>.</c>, <c>..</c> and repeated separators worked out, in its own separator style.</summary>
    private static string Normalise(string path)
    {
        string separator = Separator(path);
        string root = path.Length >= 2 && path[1] == ':' ? path[..2] : string.Empty;
        List<string> parts = [];
        foreach (string part in path[root.Length..].Split(PathSeparators))
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }

                continue;
            }

            parts.Add(part);
        }

        return root + separator + string.Join(separator, parts);
    }

    /// <summary>Where the file lands: the folder, then the file's own name.</summary>
    internal static string SavedAs(string folder, string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        return folder.TrimEnd('/', '\\') + Separator(folder) + name;
    }

    private static (TuiState, ImmutableArray<Effect>) CancelGetFile(TuiState state) =>
        state.Getting is { } getting ? (state with { Getting = getting with { Cancelling = true } }, [new CancelSave()]) : (state, None);

    private static TuiState OnShareFileProgress(TuiState state, ShareFileProgress progress) =>
        state.Getting is { } getting ? state with { Getting = getting with { BytesDone = progress.BytesDone } } : state;

    private static TuiState OnShareFileSaved(TuiState state, ShareFileSaved saved)
    {
        if (state.Getting is not { } getting)
        {
            return state;
        }

        TuiState done = state with { Getting = null };
        string savedAs = SavedAs(getting.Folder, getting.Path);
        if (saved.Cancelled)
        {
            return Note(done with { Banner = new Banner($"Stopped getting {getting.Path}. Nothing was saved.", Role.Muted) }, $"Stopped getting {getting.Path}", Role.Muted);
        }

        if (saved.Error is { } error)
        {
            return Note(done with { Banner = new Banner(error.Description, Role.Conflict) }, error.Description, Role.Conflict);
        }

        PullReport? report = saved.Report;
        if (report is not null && !report.Skipped.IsEmpty)
        {
            string why = report.Skipped[0].Detail;
            string text = $"{getting.Path} wasn't saved: {why}";
            return Note(done with { Banner = new Banner(text, Role.Conflict) }, text, Role.Conflict);
        }

        string message = report is { Downloaded.Files: 0, AlreadyThere.Files: > 0 }
            ? $"{savedAs} already has the share's version of {getting.Path}."
            : $"Saved the share's version of {getting.Path} to {savedAs}";
        return Note(done with { Banner = new Banner($"{state.Options.Symbols.Done} {message}", Role.Ok) }, message, Role.Ok);
    }
}
