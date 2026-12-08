namespace MySync.Mcp.Tools;

/// <summary>
/// Every tool <c>mysync mcp</c> has, in the order <c>tools/list</c> gives them (CLAUDE.md §10h). The
/// tool-list test compares this with the tables in CLAUDE.md, in each mode.
/// </summary>
internal static class ToolCatalog
{
    public static IReadOnlyList<ToolDefinition> All { get; } =
    [
        ShareTools.ListShares,
        ShareTools.ShareInfo,
        ShareTools.ListShareFiles,
        ShareTools.ListPushes,
        LocalTools.FolderStatus,
        NoteTools.NotesList,
        NoteTools.NotesShow,
        NoteTools.KvList,
        NoteTools.KvGet,
        LocalTools.ListLocalFolder,
        LocalTools.ReadLocalText,
        LocalTools.SearchLocalText,
        JobTools.JobStatus,
        JobTools.ListJobs,
        TransferTools.ShareFolder,
        TransferTools.SyncFolder,
        TransferTools.CloneShare,
        TransferTools.Pull,
        TransferTools.Push,
        ChangeTools.NotesAdd,
        ChangeTools.NotesDelete,
        ChangeTools.KvSet,
        ChangeTools.KvDelete,
        ChangeTools.DeleteShare,
        JobTools.CancelJob,
    ];

    /// <summary>The tool <c>--no-delete</c> leaves out.</summary>
    public const string DeleteShareName = "delete_share";

    /// <summary>The tools this connector exposes: <c>--read-only</c> keeps the read-only ones, <c>--no-delete</c> drops <c>delete_share</c>.</summary>
    public static IReadOnlyList<ToolDefinition> Exposed(McpConnectorOptions options) =>
    [
        .. All.Where(tool => tool.Effect == ToolEffect.ReadOnly
            || !options.ReadOnly && !(options.NoDelete && tool.Name == DeleteShareName)),
    ];
}
