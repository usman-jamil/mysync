using System.Runtime.CompilerServices;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySync.Application.Abstractions.Storage;
using SharedKernel;

namespace MySync.Storage.Azure;

/// <summary>
/// Small JSON documents in the share container, one blob each, for <see cref="AzureNoteStore"/> and
/// <see cref="AzureKeyValueStore"/>: the same container, configuration, error mapping and redaction
/// as <see cref="AzureBlobShareStore"/>. Only blob names reach the log; a body never does.
/// </summary>
internal sealed class AzureDocuments
{
    private const string ContentType = "application/json";

    private readonly ILogger _logger;
    private readonly Lazy<Result<AzureShareContainer>> _container;

    public AzureDocuments(IOptions<AzureStorageOptions> options, AzureTransferSettings settings, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _logger = logger;
        AzureStorageOptions values = options.Value;
        _container = new Lazy<Result<AzureShareContainer>>(() => AzureShareContainer.Connect(values, settings));
    }

    /// <summary>Written as given, <c>application/json</c>, never compressed. <paramref name="ifAbsent"/>: <c>If-None-Match: *</c>, and <c>false</c> back when it exists.</summary>
    public Task<Result<bool>> PutAsync(string blobName, byte[] body, bool ifAbsent, CancellationToken cancellationToken) =>
        CallAsync(blobName, async container =>
        {
            try
            {
                await container.GetBlobClient(blobName).UploadAsync(
                    BinaryData.FromBytes(body),
                    new BlobUploadOptions
                    {
                        Conditions = ifAbsent ? new BlobRequestConditions { IfNoneMatch = ETag.All } : null,
                        HttpHeaders = new BlobHttpHeaders { ContentType = ContentType },
                    },
                    cancellationToken);
                return Result.Success(true);
            }
            catch (RequestFailedException exception) when (ifAbsent && exception.Status is 409 or 412)
            {
                return Result.Success(false);
            }
        }, cancellationToken);

    /// <summary>
    /// The body, or <c>null</c> when there's no such blob (or no container). <see cref="StoredDocument.TooLarge"/>
    /// when it is longer than <paramref name="maxBytes"/>: never more than that (plus one byte) is read.
    /// </summary>
    public Task<Result<StoredDocument?>> ReadAsync(string blobName, int maxBytes, CancellationToken cancellationToken) =>
        CallAsync<StoredDocument?>(blobName, async container =>
        {
            try
            {
                Response<BlobDownloadStreamingResult> download = await container.GetBlobClient(blobName).DownloadStreamingAsync(cancellationToken: cancellationToken);
                using BlobDownloadStreamingResult result = download.Value;
                return await StoredDocument.ReadAsync(result.Content, maxBytes, cancellationToken);
            }
            catch (RequestFailedException exception) when (exception.Status == 404)
            {
                return Result.Success<StoredDocument?>(null);
            }
            catch (IOException exception)
            {
                return Result.Failure<StoredDocument?>(Failed(exception, blobName)); // the connection dropped mid-read
            }
        }, cancellationToken);

    /// <summary>Whether it existed.</summary>
    public Task<Result<bool>> DeleteAsync(string blobName, CancellationToken cancellationToken) =>
        CallAsync(blobName, async container =>
        {
            try
            {
                Response<bool> deleted = await container.GetBlobClient(blobName).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
                return Result.Success(deleted.Value);
            }
            catch (RequestFailedException exception) when (exception.Status == 404)
            {
                return Result.Success(false); // no container
            }
        }, cancellationToken);

    /// <summary>Every blob under the prefix, in name order, page by page. No container: nothing. A failure is the last item.</summary>
    public async IAsyncEnumerable<Result<BlobItem>> ListAsync(string prefix, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_container.Value.IsFailure)
        {
            yield return Result.Failure<BlobItem>(_container.Value.Error);
            yield break;
        }

        await using IAsyncEnumerator<Page<BlobItem>> pages = _container.Value.Value.Container
            .GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, cancellationToken)
            .AsPages()
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            Result<bool> next;
            try
            {
                next = await pages.MoveNextAsync();
            }
            catch (Exception exception) when (AzureErrorMapper.IsStorageFailure(exception, cancellationToken))
            {
                next = Result.Failure<bool>(Failed(exception, prefix));
            }

            if (next.IsFailure)
            {
                if (next.Error.Type != ErrorType.NotFound)
                {
                    yield return Result.Failure<BlobItem>(next.Error);
                }

                yield break;
            }

            if (!next.Value)
            {
                yield break;
            }

            foreach (BlobItem item in pages.Current.Values)
            {
                yield return item;
            }
        }
    }

    private async Task<Result<T>> CallAsync<T>(string blobName, Func<BlobContainerClient, Task<Result<T>>> call, CancellationToken cancellationToken)
    {
        if (_container.Value.IsFailure)
        {
            return Result.Failure<T>(_container.Value.Error);
        }

        try
        {
            return await call(_container.Value.Value.Container);
        }
        catch (Exception exception) when (AzureErrorMapper.IsStorageFailure(exception, cancellationToken))
        {
            return Result.Failure<T>(Failed(exception, blobName));
        }
    }

    private Error Failed(Exception exception, string blobName)
    {
        AzureLog.RequestFailed(_logger, blobName, AzureErrorMapper.StatusOf(exception), ConnectionStringRedactor.Redact(exception.Message));
        return AzureErrorMapper.Map(exception, blobName);
    }
}
