using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.KeyValues.List;

/// <summary><c>mysync kv</c>: the share's keys from one listing. <b>No value is ever downloaded.</b></summary>
public sealed record ListKvQuery(ShareReference? Share = null) : IQuery<KvListResponse>;

/// <param name="Keys">Ordinal order.</param>
/// <param name="Warnings">Blobs under <c>kv/</c> that aren't a key's (<c>Kv.Malformed</c>).</param>
public sealed record KvListResponse(ShareId ShareId, ShareName? ShareName, IReadOnlyList<KvKeyInfo> Keys, IReadOnlyList<Error> Warnings);

internal sealed class ListKvQueryHandler(ShareAccess access, IKeyValueStore store) : IQueryHandler<ListKvQuery, KvListResponse>
{
    public async Task<Result<KvListResponse>> Handle(ListKvQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Result<AccessedShare> share = await access.OpenAsync(query.Share, withName: true, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<KvListResponse>(share.Error);
        }

        Result<KvListing> listing = await KvListing.ReadAsync(store, share.Value.ShareId, cancellationToken);
        return listing.IsSuccess
            ? new KvListResponse(share.Value.ShareId, share.Value.Name, listing.Value.Keys, listing.Value.Warnings)
            : Result.Failure<KvListResponse>(listing.Error);
    }
}
