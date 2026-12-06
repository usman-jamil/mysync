using MySync.Application.Abstractions.Storage;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.KeyValues;

/// <summary>One listing of a share's keys, ordinal; stray blobs as warnings, any other failure as the result.</summary>
internal sealed record KvListing(IReadOnlyList<KvKeyInfo> Keys, IReadOnlyList<Error> Warnings)
{
    public static async Task<Result<KvListing>> ReadAsync(IKeyValueStore store, ShareId shareId, CancellationToken cancellationToken)
    {
        List<KvKeyInfo> keys = [];
        List<Error> warnings = [];
        await foreach (Result<KvKeyInfo> item in store.ListAsync(shareId, cancellationToken))
        {
            if (item.IsSuccess)
            {
                keys.Add(item.Value);
            }
            else if (item.Error.Code == "Kv.Malformed")
            {
                warnings.Add(item.Error);
            }
            else
            {
                return Result.Failure<KvListing>(item.Error);
            }
        }

        keys.Sort((a, b) => string.CompareOrdinal(a.Key.Value, b.Key.Value));
        return new KvListing(keys, warnings);
    }
}
