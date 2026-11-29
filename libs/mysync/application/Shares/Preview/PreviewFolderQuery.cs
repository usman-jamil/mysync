using MySync.Application.Abstractions.FileSystem;
using MySync.Application.Abstractions.Ignore;
using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.State;
using MySync.Domain.Shares;
using MySync.Domain.State;
using SharedKernel;

namespace MySync.Application.Shares.Preview;

/// <summary>
/// What this folder is before a command acts on it (CLAUDE.md §9): a share or not, and, when the
/// next sync would be its <b>first upload</b> (not a share yet, or a share with an empty base,
/// as <c>mysync init</c> leaves it), how many files and bytes are here (counts only, no hashing).
/// <c>init</c> reports them; <c>sync</c> asks for confirmation above the large-folder thresholds.
/// </summary>
/// <param name="CountFiles">False to only answer "is this a share?" (no walk of the folder).</param>
public sealed record PreviewFolderQuery(bool CountFiles = true) : IQuery<FolderPreview>;

/// <param name="ShareId">Set if the folder has a <c>.mysynctool</c>.</param>
/// <param name="FirstUpload">Nothing here has been synced yet: no share, or a share with an empty base. Only then are files counted.</param>
/// <param name="IsUnsafeRoot">Home directory or a drive root: <c>init</c> needs <c>--force</c>.</param>
public sealed record FolderPreview(ShareId? ShareId, bool FirstUpload, string RootPath, bool IsUnsafeRoot, int FileCount, long TotalBytes);

internal sealed class PreviewFolderQueryHandler(
    IShareStateStore stateStore,
    ILocalFolder folder,
    IFileScanner scanner,
    IIgnoreRulesLoader ignoreRules)
    : IQueryHandler<PreviewFolderQuery, FolderPreview>
{
    public async Task<Result<FolderPreview>> Handle(PreviewFolderQuery query, CancellationToken cancellationToken)
    {
        // A damaged .mysynctool is an error here too: it must never look like "not a share yet".
        Result<ShareState?> state = await stateStore.LoadAsync(cancellationToken);
        if (state.IsFailure)
        {
            return Result.Failure<FolderPreview>(state.Error);
        }

        ShareId? shareId = state.Value?.ShareId;
        bool firstUpload = state.Value is null || state.Value.Base.IsEmpty;
        if (!query.CountFiles || !firstUpload)
        {
            return new FolderPreview(shareId, firstUpload, folder.RootPath, folder.IsUnsafeRoot, 0, 0);
        }

        Result<IIgnoreMatcher> ignore = await ignoreRules.LoadAsync(cancellationToken);
        if (ignore.IsFailure)
        {
            return Result.Failure<FolderPreview>(ignore.Error);
        }

        Result<FolderSummary> summary = await scanner.SummarizeAsync(ignore.Value, cancellationToken);
        if (summary.IsFailure)
        {
            return Result.Failure<FolderPreview>(summary.Error);
        }

        return new FolderPreview(shareId, firstUpload, folder.RootPath, folder.IsUnsafeRoot, summary.Value.FileCount, summary.Value.TotalBytes);
    }
}
