using System.Runtime.CompilerServices;
using System.Text;
using MySync.Application.Abstractions.Storage;
using MySync.Domain.KeyValues;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using SharedKernel;

namespace MySync.Testing;

/// <summary>
/// An <see cref="IKeyValueStore"/> in memory, with the same blob names (<see cref="ShareLayout.Kv"/>)
/// as the real stores. Pinned by <see cref="Contracts.KeyValueStoreContractTests"/>, which also runs
/// against real Azure and S3 storage. Thread-safe. A listed size is the value's UTF-8 length plus
/// <see cref="DocumentOverhead"/>, standing in for the stored document's size.
/// </summary>
public sealed class InMemoryKeyValueStore : IKeyValueStore
{
    public const int DocumentOverhead = 100;

    private readonly Lock _gate = new();
    private readonly SortedDictionary<string, (KvEntry? Entry, DateTimeOffset Modified)> _blobs = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;

    public InMemoryKeyValueStore(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

    /// <summary>Every call: <c>put:&lt;key&gt;</c>, <c>list</c>, <c>get:&lt;key&gt;</c>, <c>delete:&lt;key&gt;</c>. A test that a listing reads no value asserts there's no <c>get:</c>.</summary>
    public List<string> Operations { get; } = [];

    /// <summary>How many values were read.</summary>
    public int Gets
    {
        get
        {
            lock (_gate)
            {
                return Operations.Count(operation => operation.StartsWith("get:", StringComparison.Ordinal));
            }
        }
    }

    public IReadOnlyList<string> BlobNames
    {
        get
        {
            lock (_gate)
            {
                return [.. _blobs.Keys];
            }
        }
    }

    /// <summary>A blob that isn't a readable pair: what a test plants "in the container".</summary>
    public void Plant(string blobName)
    {
        lock (_gate)
        {
            _blobs[blobName] = (null, _clock.GetUtcNow());
        }
    }

    public Task<Result> PutAsync(ShareId shareId, KvEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            Operations.Add($"put:{entry.Key}");
            _blobs[ShareLayout.For(shareId).Kv(entry.Key)] = (entry, _clock.GetUtcNow());
        }

        return Task.FromResult(Result.Success());
    }

    public async IAsyncEnumerable<Result<KvKeyInfo>> ListAsync(ShareId shareId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var layout = ShareLayout.For(shareId);
        List<(string Name, KvEntry? Entry, DateTimeOffset Modified)> listed;
        lock (_gate)
        {
            Operations.Add("list");
            listed = [.. _blobs.Where(blob => blob.Key.StartsWith(layout.KvPrefix, StringComparison.Ordinal)).Select(blob => (blob.Key, blob.Value.Entry, blob.Value.Modified))];
        }

        await Task.Yield();
        foreach ((string name, KvEntry? entry, DateTimeOffset modified) in listed)
        {
            long size = DocumentOverhead + (entry is null ? 0 : Encoding.UTF8.GetByteCount(entry.Value));
            yield return layout.TryParseKv(name, out KvKey? key)
                ? new KvKeyInfo(key, size, modified)
                : Result.Failure<KvKeyInfo>(KvErrors.Malformed(name));
        }
    }

    public Task<Result<KvEntry?>> GetAsync(ShareId shareId, KvKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        cancellationToken.ThrowIfCancellationRequested();
        string name = ShareLayout.For(shareId).Kv(key);
        lock (_gate)
        {
            Operations.Add($"get:{key}");
            if (!_blobs.TryGetValue(name, out (KvEntry? Entry, DateTimeOffset Modified) blob))
            {
                return Task.FromResult(Result.Success<KvEntry?>(null));
            }

            return Task.FromResult(blob.Entry is null ? Result.Failure<KvEntry?>(KvErrors.Malformed(name)) : Result.Success<KvEntry?>(blob.Entry));
        }
    }

    public Task<Result<bool>> DeleteAsync(ShareId shareId, KvKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            Operations.Add($"delete:{key}");
            return Task.FromResult(Result.Success(_blobs.Remove(ShareLayout.For(shareId).Kv(key))));
        }
    }
}
