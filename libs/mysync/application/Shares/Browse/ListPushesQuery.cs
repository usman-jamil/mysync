using MySync.Application.Abstractions.Messaging;
using MySync.Domain.Manifests;
using MySync.Domain.Shares;
using MySync.Domain.Sync.Push;
using SharedKernel;

namespace MySync.Application.Shares.Browse;

/// <summary>
/// The push folders a share holds at HEAD, newest first (<c>mysync mcp</c>'s <c>list_pushes</c>,
/// CLAUDE.md §10h): what <c>pull --latest</c> chooses from. Reads HEAD only.
/// </summary>
public sealed record ListPushesQuery(ShareReference Share) : IQuery<PushListResponse>;

public sealed record PushListResponse(ShareId ShareId, ShareName? ShareName, Revision Revision, IReadOnlyList<PushFolder> Pushes);

internal sealed class ListPushesQueryHandler(ShareAccess access) : IQueryHandler<ListPushesQuery, PushListResponse>
{
    public async Task<Result<PushListResponse>> Handle(ListPushesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        Result<AccessedShare> share = await access.OpenAsync(query.Share, withName: true, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<PushListResponse>(share.Error);
        }

        Manifest head = share.Value.Head;
        return new PushListResponse(share.Value.ShareId, share.Value.Name, head.Revision, PushFolders.Find(head.Entries));
    }
}
