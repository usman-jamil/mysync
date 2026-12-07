using MySync.Application.Abstractions.Hashing;
using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Application.Sync.Pipeline;
using MySync.Domain.Content;
using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using MySync.Domain.Session;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using SharedKernel;

namespace MySync.Application.Session.ShareFiles;

/// <summary>
/// The share's version of one file of this folder's share, as HEAD has it now (CLAUDE.md §10d,
/// "get the share's version of a file"): decoded and hash-verified while it is read. Read-only:
/// nothing in the folder, in <c>.mysynctool</c> or in storage changes.
/// </summary>
/// <param name="Path">The file's path in the share (<c>/</c>-separated).</param>
public sealed record OpenShareFileQuery(string Path) : IQuery<ShareFileContent>;

/// <summary>
/// One file of the share, open for reading. <see cref="Content"/> gives exactly <see cref="Size"/>
/// decoded bytes; at its end it checks their SHA-256 and throws an <see cref="IOException"/>
/// (<c>Storage.CorruptObject</c>) instead of ending normally when they don't match, so a reader
/// that streams it on (a download) can abort rather than finish with wrong content.
/// </summary>
/// <param name="Name">The file's own name (the last segment of its path).</param>
/// <param name="Revision">The HEAD revision it was looked up in.</param>
public sealed record ShareFileContent(string Path, string Name, long Size, ContentHash Sha256, Revision Revision, Stream Content) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

/// <summary>A path looked up in this folder's share's HEAD: a file, or why not.</summary>
internal sealed class ShareFileLookup(ShareFolder folder, IShareStore store)
{
    public async Task<Result<FoundShareFile>> FindAsync(string path, CancellationToken cancellationToken)
    {
        Result<SharePath> sharePath = SharePath.Create(path?.Trim().TrimEnd('/'));
        if (sharePath.IsFailure)
        {
            return Result.Failure<FoundShareFile>(sharePath.Error);
        }

        Result<Domain.State.ShareState> state = await folder.LoadAsync(cancellationToken);
        if (state.IsFailure)
        {
            return Result.Failure<FoundShareFile>(state.Error);
        }

        ShareId shareId = state.Value.ShareId;
        Result<ManifestSnapshot?> head = await store.GetManifestAsync(shareId, cancellationToken);
        if (head.IsFailure)
        {
            return Result.Failure<FoundShareFile>(head.Error);
        }

        if (head.Value is not { } snapshot)
        {
            return Result.Failure<FoundShareFile>(ShareErrors.NotFound(shareId));
        }

        Manifest manifest = snapshot.Manifest;
        if (manifest.Deletion is { } deletion)
        {
            return Result.Failure<FoundShareFile>(ShareErrors.Deleted(shareId, deletion));
        }

        SharePath target = sharePath.Value;
        if (manifest.Entries.TryGetValue(target, out ManifestEntry? entry) && entry is FileEntry file)
        {
            return new FoundShareFile(shareId, manifest.Revision, target, file);
        }

        string prefix = target.Value + SharePath.Separator;
        bool isFolder = entry is DirectoryEntry || manifest.Entries.Keys.Any(key => key.Value.StartsWith(prefix, StringComparison.Ordinal));
        return Result.Failure<FoundShareFile>(isFolder ? SessionErrors.FolderInShare(target.Value) : SessionErrors.NotInShare(target.Value));
    }
}

internal sealed record FoundShareFile(ShareId ShareId, Revision Revision, SharePath Path, FileEntry Entry);

internal sealed class OpenShareFileQueryHandler(ShareFileLookup lookup, ObjectCodec codec, IContentHasher hasher)
    : IQueryHandler<OpenShareFileQuery, ShareFileContent>
{
    public async Task<Result<ShareFileContent>> Handle(OpenShareFileQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Result<FoundShareFile> found = await lookup.FindAsync(query.Path, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<ShareFileContent>(found.Error);
        }

        (ShareId shareId, Revision revision, SharePath path, FileEntry entry) = found.Value;
        Result<Stream> opened = await codec.OpenDecodedAsync(shareId, entry, cancellationToken);
        if (opened.IsFailure)
        {
            return Result.Failure<ShareFileContent>(opened.Error);
        }

        string blobName = ShareLayout.For(shareId).ObjectBlob(entry.Sha256);
#pragma warning disable CA2000 // Ownership passes to the caller, which disposes the content.
        return new ShareFileContent(path.Value, path.Name, entry.Size, entry.Sha256, revision, new VerifyingStream(opened.Value, hasher, entry, blobName));
#pragma warning restore CA2000
    }
}

/// <summary>
/// Reads a decoded object, hashing every byte; at the end, a length or SHA-256 that isn't the
/// manifest's is a <see cref="CorruptObjectException"/> instead of the end of the stream.
/// </summary>
internal sealed class VerifyingStream(Stream inner, IContentHasher hasher, FileEntry entry, string blobName) : Stream
{
    private readonly IIncrementalContentHash _hash = hasher.CreateIncremental();
    private long _read;
    private bool _verified;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => entry.Size;

    public override long Position { get => _read; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int read = inner.Read(buffer);
        return Account(buffer[..read]);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read = await inner.ReadAsync(buffer, cancellationToken);
        return Account(buffer.Span[..read]);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hash.Dispose();
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        _hash.Dispose();
        await inner.DisposeAsync();
        await base.DisposeAsync();
    }

    private int Account(ReadOnlySpan<byte> read)
    {
        if (read.Length > 0)
        {
            _read += read.Length;
            _hash.Append(read);
            return read.Length;
        }

        if (!_verified)
        {
            _verified = true;
            if (_read != entry.Size || _hash.Finish() != entry.Sha256)
            {
                throw new CorruptObjectException(StorageErrors.CorruptObject(blobName, "it doesn't match its hash"));
            }
        }

        return 0;
    }
}
