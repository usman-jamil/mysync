using System.Runtime.CompilerServices;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using MySync.Application.Abstractions.Storage;
using SharedKernel;

namespace MySync.Storage.S3;

/// <summary>
/// Small JSON documents in the share bucket, one object each, for <see cref="S3NoteStore"/> and
/// <see cref="S3KeyValueStore"/>: the same connection, retries (a 409 on PutObject is retried by
/// <see cref="S3Uploader"/>), error mapping and redaction as <see cref="S3ShareStore"/>. A 403 is
/// never read as "missing". Only key names reach the log; a body never does.
/// </summary>
internal sealed class S3Documents
{
    private const string ContentType = "application/json";

    private readonly S3Connection _connection;
    private readonly S3Uploader _uploader;
    private readonly ILogger _logger;

    public S3Documents(S3Connection connection, TimeProvider timeProvider, ILogger logger)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _logger = logger;
        _uploader = new S3Uploader(connection.Settings, timeProvider ?? TimeProvider.System, logger);
    }

    /// <summary>A PutObject, <c>application/json</c>, never compressed. <paramref name="ifAbsent"/>: <c>If-None-Match: *</c>, and <c>false</c> back when it exists.</summary>
    public Task<Result<bool>> PutAsync(string name, byte[] body, bool ifAbsent, CancellationToken cancellationToken) =>
        CallAsync(name, S3Operation.Write, async (client, bucket) =>
        {
            Result<S3Written> written = await _uploader.PutAsync(
                client, bucket, bucket.Key(name), body, new S3Headers(ContentType), ifAbsent ? S3Condition.IfAbsent : S3Condition.None, cancellationToken);
            return written.IsFailure
                ? Result.Failure<bool>(written.Error)
                : Result.Success(written.Value.Outcome == S3WriteOutcome.Stored);
        }, cancellationToken);

    /// <summary>The body (at most <paramref name="maxBytes"/> + 1 bytes read), or <c>null</c> when there's no such key.</summary>
    public Task<Result<StoredDocument?>> ReadAsync(string name, int maxBytes, CancellationToken cancellationToken) =>
        CallAsync<StoredDocument?>(name, S3Operation.Read, async (client, bucket) =>
        {
            try
            {
                using GetObjectResponse response = await client.Api.GetObjectAsync(new GetObjectRequest { BucketName = bucket.Name, Key = bucket.Key(name) }, cancellationToken);
                return await StoredDocument.ReadAsync(response.ResponseStream, maxBytes, cancellationToken);
            }
            catch (AmazonS3Exception exception) when (S3ErrorMapper.IsMissingKey(exception))
            {
                return Result.Success<StoredDocument?>(null);
            }
        }, cancellationToken);

    /// <summary>A HEAD (to say whether it existed), then an unconditional DeleteObject.</summary>
    public Task<Result<bool>> DeleteAsync(string name, CancellationToken cancellationToken) =>
        CallAsync(name, S3Operation.Delete, async (client, bucket) =>
        {
            bool existed = await S3ShareStore.HeadAsync(client, bucket.Name, bucket.Key(name), cancellationToken) is not null;
            await client.Api.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket.Name, Key = bucket.Key(name) }, cancellationToken);
            return Result.Success(existed);
        }, cancellationToken);

    /// <summary>Every key under the prefix as its layout name, with size and last-modified, in key order. A failure is the last item.</summary>
    public async IAsyncEnumerable<Result<(string Name, long Size, DateTimeOffset LastModifiedUtc)>> ListAsync(string prefix, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (Result<S3Object> item in S3Listing.ListAsync(_connection, prefix, pageSize: null, _logger, cancellationToken))
        {
            if (item.IsFailure)
            {
                yield return Result.Failure<(string, long, DateTimeOffset)>(item.Error);
                yield break;
            }

            string name = _connection.Bucket.Value.LayoutName(item.Value.Key) ?? item.Value.Key;
            DateTimeOffset modified = item.Value.LastModified is { } time ? new DateTimeOffset(DateTime.SpecifyKind(time.ToUniversalTime(), DateTimeKind.Utc)) : DateTimeOffset.MinValue;
            yield return (name, item.Value.Size ?? 0, modified);
        }
    }

    private async Task<Result<T>> CallAsync<T>(string name, S3Operation operation, Func<S3Client, S3Bucket, Task<Result<T>>> call, CancellationToken cancellationToken)
    {
        Result<S3Client> client = await _connection.ClientAsync(cancellationToken);
        if (client.IsFailure)
        {
            return Result.Failure<T>(client.Error);
        }

        S3Bucket bucket = _connection.Bucket.Value;
        try
        {
            return await call(client.Value, bucket);
        }
        catch (Exception exception) when (exception is IOException || S3ErrorMapper.IsStorageFailure(exception, cancellationToken))
        {
            return Result.Failure<T>(S3Calls.Failed(_logger, exception, name, operation, bucket.Target));
        }
    }
}
