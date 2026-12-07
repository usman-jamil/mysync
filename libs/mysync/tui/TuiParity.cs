namespace MySync.Tui;

/// <summary>
/// The parity rule (CLAUDE.md §10d, §17): every member of <c>IFolderSession</c> and the key and
/// screen of <c>mysync tui</c> that uses it. A test requires every member to be here, so a new session
/// capability fails until the TUI has it; its twin, the web host's <c>LocalSiteParity</c>, does the
/// same for the page.
/// </summary>
public static class TuiParity
{
    public static IReadOnlyDictionary<string, string> Keys { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Status"] = "main screen (the list, the summary)",
        ["Running"] = "main screen (the header, the progress view)",
        ["TryReadEvent"] = "the runtime's event loop (progress view, banners)",
        ["WaitForEventAsync"] = "the runtime's event loop (progress view, banners)",
        ["Rescan"] = "r, main screen",
        ["Sync"] = "s, main screen (y after a mass-delete confirmation)",
        ["Resolve"] = "m / t / M / T, conflicts screen",
        ["Push"] = "p, push dialog",
        ["Publish"] = "n, publications screen (P)",
        ["Unpublish"] = "u, publications screen (P)",
        ["ListPublicationsAsync"] = "P, publications screen",
        ["ListNotesAsync"] = "n, notes screen",
        ["AddNoteAsync"] = "a, notes screen",
        ["DeleteNoteAsync"] = "d, notes screen",
        ["DiffAsync"] = "d, conflicts screen",

        // The same capability in a terminal's form: the share's version is saved into a folder.
        ["OpenShareFileAsync"] = "g, get-file dialog",
        ["SaveShareFileAsync"] = "g, get-file dialog",
        ["Cancel"] = "Esc / Ctrl+C during a job",
        ["WhenIdleAsync"] = "q during a job (quit waits for the cancelled job)",
    };
}
