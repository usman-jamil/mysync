namespace MySync.LocalSiteHost.Hosting;

/// <summary>
/// The parity rule (CLAUDE.md §10g, §17): every member of <c>IFolderSession</c> and the route of this
/// server that uses it. A test requires every member to be here, so a new session capability fails
/// until the page has it; its twin, <c>MySync.Tui.TuiParity</c>, does the same for the TUI.
/// </summary>
internal static class LocalSiteParity
{
    public static readonly IReadOnlyDictionary<string, string> Routes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Status"] = "GET /api/state",
        ["Running"] = "GET /api/state",
        ["TryReadEvent"] = "GET /api/events",
        ["WaitForEventAsync"] = "GET /api/events",
        ["Rescan"] = "POST /api/rescan",
        ["Sync"] = "POST /api/sync",
        ["Resolve"] = "POST /api/resolve",
        ["Push"] = "POST /api/push",
        ["Publish"] = "POST /api/publish",
        ["Unpublish"] = "POST /api/unpublish",
        ["ListPublicationsAsync"] = "GET /api/publications",
        ["ListNotesAsync"] = "GET /api/notes",
        ["AddNoteAsync"] = "POST /api/notes",
        ["DeleteNoteAsync"] = "POST /api/notes/delete",
        ["DiffAsync"] = "GET /api/diff",
        ["OpenShareFileAsync"] = "GET /api/download",

        // The same capability in the browser's form: the browser saves what the download route streams.
        ["SaveShareFileAsync"] = "GET /api/download",
        ["Cancel"] = "POST /api/cancel",

        // Quit cancels the job; the CLI waits for the session to be idle before it stops.
        ["WhenIdleAsync"] = "POST /api/quit",
    };
}
