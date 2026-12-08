using MySync.Application.Abstractions.Messaging;
using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using MySync.Domain.Shares;
using MySync.Domain.Shares.Browse;
using SharedKernel;

namespace MySync.Application.Shares.Browse;

/// <summary>
/// The entries directly under one folder of a share at HEAD (<c>mysync mcp</c>'s <c>list_share_files</c>,
/// CLAUDE.md §10h): files, and folders with what is under them rolled up. Reads HEAD only.
/// </summary>
/// <param name="Path">A folder of the share, typed with <c>/</c> (<c>\</c> and a leading <c>./</c> accepted); <c>null</c> or empty for the root.</param>
public sealed record ListShareFilesQuery(ShareReference Share, string? Path = null) : IQuery<ShareFilesResponse>;

/// <param name="Folder">The folder listed; <c>null</c> for the root.</param>
/// <param name="Items">Ordinal order of their names.</param>
public sealed record ShareFilesResponse(ShareId ShareId, ShareName? ShareName, Revision Revision, SharePath? Folder, IReadOnlyList<ShareFolderItem> Items);

internal sealed class ListShareFilesQueryHandler(ShareAccess access) : IQueryHandler<ListShareFilesQuery, ShareFilesResponse>
{
    public async Task<Result<ShareFilesResponse>> Handle(ListShareFilesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        SharePath? folder = null;
        string typed = Typed(query.Path);
        if (typed.Length > 0)
        {
            Result<SharePath> parsed = SharePath.Create(typed);
            if (parsed.IsFailure)
            {
                return Result.Failure<ShareFilesResponse>(parsed.Error);
            }

            folder = parsed.Value;
        }

        Result<AccessedShare> share = await access.OpenAsync(query.Share, withName: true, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<ShareFilesResponse>(share.Error);
        }

        Manifest head = share.Value.Head;
        Result<IReadOnlyList<ShareFolderItem>> items = ShareFolderListing.List(head.Entries, folder);
        return items.IsSuccess
            ? new ShareFilesResponse(share.Value.ShareId, share.Value.Name, head.Revision, folder, items.Value)
            : Result.Failure<ShareFilesResponse>(items.Error);
    }

    // As pull's share paths (CLAUDE.md §10c): "\" becomes "/", a leading "./" and a trailing "/" go.
    private static string Typed(string? path)
    {
        string typed = (path ?? "").Replace('\\', '/').Trim();
        while (typed.StartsWith("./", StringComparison.Ordinal))
        {
            typed = typed[2..];
        }

        return typed is "." or "/" ? "" : typed.TrimEnd('/');
    }
}
