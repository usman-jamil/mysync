using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Domain.KeyValues;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.KeyValues.Get;

/// <summary><c>mysync kv get &lt;key&gt;</c>: one value, exactly as stored. A missing key is <c>Kv.NotFound</c>.</summary>
public sealed record GetKvQuery(ShareReference? Share, string Key) : IQuery<KvEntry>;

internal sealed class GetKvQueryHandler(ShareAccess access, IKeyValueStore store) : IQueryHandler<GetKvQuery, KvEntry>
{
    public async Task<Result<KvEntry>> Handle(GetKvQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Result<KvKey> key = KvKey.Create(query.Key);
        if (key.IsFailure)
        {
            return Result.Failure<KvEntry>(key.Error);
        }

        Result<AccessedShare> share = await access.OpenAsync(query.Share, withName: false, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<KvEntry>(share.Error);
        }

        Result<KvEntry?> entry = await store.GetAsync(share.Value.ShareId, key.Value, cancellationToken);
        if (entry.IsFailure)
        {
            return Result.Failure<KvEntry>(entry.Error);
        }

        return entry.Value is { } found ? found : Result.Failure<KvEntry>(KvErrors.NotFound(key.Value));
    }
}
