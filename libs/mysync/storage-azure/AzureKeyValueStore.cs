using System.Runtime.CompilerServices;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MySync.Application.Abstractions.Storage;
using MySync.Domain.KeyValues;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using SharedKernel;

namespace MySync.Storage.Azure;

/// <summary>
/// A share's key/value pairs in the share container: <c>shares/&lt;id&gt;/kv/&lt;key&gt;.json</c>
/// (<see cref="ShareLayout.Kv"/>), one block blob each, written unconditionally (last writer wins).
/// Listing is the blob listing alone (name, length, last modified): a value is read only by <see cref="GetAsync"/>.
/// </summary>
internal sealed class AzureKeyValueStore : IKeyValueStore
{
    private readonly AzureDocuments _documents;
    private readonly IKeyValueSerializer _serializer;

    public AzureKeyValueStore(IOptions<AzureStorageOptions> options, IKeyValueSerializer serializer, ILogger<AzureKeyValueStore>? logger = null)
        : this(options, serializer, AzureTransferSettings.Default, logger)
    {
    }

    internal AzureKeyValueStore(IOptions<AzureStorageOptions> options, IKeyValueSerializer serializer, AzureTransferSettings settings, ILogger? logger)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _documents = new AzureDocuments(options, settings, logger ?? NullLogger.Instance);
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
        await foreach (Result<BlobItem> item in _documents.ListAsync(layout.KvPrefix, cancellationToken))
        {
            if (item.IsFailure)
            {
                yield return Result.Failure<KvKeyInfo>(item.Error);
                yield break;
            }

            BlobItem blob = item.Value;
            yield return layout.TryParseKv(blob.Name, out KvKey? key)
                ? new KvKeyInfo(key, blob.Properties.ContentLength ?? 0, blob.Properties.LastModified ?? DateTimeOffset.MinValue)
                : Result.Failure<KvKeyInfo>(KvErrors.Malformed(blob.Name));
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
