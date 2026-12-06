using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MySync.Application.Abstractions.Storage;
using MySync.Domain.KeyValues;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using SharedKernel;

namespace MySync.Storage.S3;

/// <summary>
/// A share's key/value pairs in the share bucket: <c>shares/&lt;id&gt;/kv/&lt;key&gt;.json</c>
/// (<see cref="ShareLayout.Kv"/>), the same keys as on Azure, written unconditionally (last writer
/// wins). Listing is ListObjectsV2 alone (key, size, last modified): a value is read only by <see cref="GetAsync"/>.
/// </summary>
internal sealed class S3KeyValueStore : IKeyValueStore
{
    private readonly S3Documents _documents;
    private readonly IKeyValueSerializer _serializer;

    public S3KeyValueStore(S3ShareBucket bucket, IKeyValueSerializer serializer, TimeProvider timeProvider, ILogger<S3KeyValueStore>? logger = null)
        : this(bucket?.Connection!, serializer, timeProvider, (ILogger?)logger)
    {
    }

    internal S3KeyValueStore(S3Connection connection, IKeyValueSerializer serializer, TimeProvider timeProvider, ILogger? logger)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _documents = new S3Documents(connection, timeProvider, logger ?? NullLogger.Instance);
    }

    public async Task<Result> PutAsync(ShareId shareId, KvEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Result<bool> written = await _documents.PutAsync(ShareLayout.For(shareId).Kv(entry.Key), _serializer.Serialize(entry), ifAbsent: false, cancellationToken);
        return written.IsSuccess ? Result.Success() : Result.Failure(written.Error);
    }

    public async IAsyncEnumerable<Result<KvKeyInfo>> ListAsync(ShareId shareId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var layout = ShareLayout.For(shareId);
        await foreach (Result<(string Name, long Size, DateTimeOffset LastModifiedUtc)> item in _documents.ListAsync(layout.KvPrefix, cancellationToken))
        {
            if (item.IsFailure)
            {
                yield return Result.Failure<KvKeyInfo>(item.Error);
                yield break;
            }

            yield return layout.TryParseKv(item.Value.Name, out KvKey? key)
                ? new KvKeyInfo(key, item.Value.Size, item.Value.LastModifiedUtc)
                : Result.Failure<KvKeyInfo>(KvErrors.Malformed(item.Value.Name));
        }
    }

    public async Task<Result<KvEntry?>> GetAsync(ShareId shareId, KvKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        string name = ShareLayout.For(shareId).Kv(key);
        Result<StoredDocument?> read = await _documents.ReadAsync(name, KvEntry.MaxDocumentBytes, cancellationToken);
        if (read.IsFailure)
        {
            return Result.Failure<KvEntry?>(read.Error);
        }

        if (read.Value is not { } document)
        {
            return Result.Success<KvEntry?>(null);
        }

        Result<KvEntry> entry = document.TooLarge
            ? Result.Failure<KvEntry>(KvErrors.Malformed(name))
            : _serializer.Deserialize(document.Bytes, key, name);
        return entry.IsSuccess ? entry.Value : Result.Failure<KvEntry?>(entry.Error);
    }

    public Task<Result<bool>> DeleteAsync(ShareId shareId, KvKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _documents.DeleteAsync(ShareLayout.For(shareId).Kv(key), cancellationToken);
    }
}
