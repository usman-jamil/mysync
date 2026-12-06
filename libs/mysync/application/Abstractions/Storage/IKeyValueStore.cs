using MySync.Domain.KeyValues;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.Abstractions.Storage;

/// <summary>
/// A share's key/value pairs (CLAUDE.md §10f): one blob per key, <c>shares/&lt;id&gt;/kv/&lt;key&gt;.json</c>
/// (<c>ShareLayout.Kv</c>), next to the share's files but in no manifest. Pinned by
/// <c>KeyValueStoreContractTests</c> against the fake and each real provider.
/// </summary>
/// <remarks>
/// Values are usually secrets: no implementation may write a stored document's body to a log or
/// into an error. Only <see cref="GetAsync"/> reads a value.
/// </remarks>
public interface IKeyValueStore
{
    /// <summary>An unconditional write: creates the key or replaces its value (last writer wins).</summary>
    Task<Result> PutAsync(ShareId shareId, KvEntry entry, CancellationToken cancellationToken);

    /// <summary>
    /// Every key with its stored size and the store's last-modified time, in ordinal order, <b>from the
    /// listing alone</b>: no value is ever read. A blob under <c>kv/</c> that isn't a key's name is a
    /// failed item (<c>Kv.Malformed</c>) and the listing goes on; any other failure ends it.
    /// </summary>
    IAsyncEnumerable<Result<KvKeyInfo>> ListAsync(ShareId shareId, CancellationToken cancellationToken);

    /// <summary>The pair, a <c>null</c> value when there's no such key; <c>Kv.Malformed</c> or <c>Kv.UnsupportedFormat</c> for a document that can't be read.</summary>
    Task<Result<KvEntry?>> GetAsync(ShareId shareId, KvKey key, CancellationToken cancellationToken);

    /// <summary>Unconditional; whether the key existed.</summary>
    Task<Result<bool>> DeleteAsync(ShareId shareId, KvKey key, CancellationToken cancellationToken);
}

/// <summary>A key as listed: the stored document's size (the value plus its JSON) and when the store last wrote it.</summary>
public sealed record KvKeyInfo(KvKey Key, long Size, DateTimeOffset LastModifiedUtc);
