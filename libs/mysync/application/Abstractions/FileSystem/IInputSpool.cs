using MySync.Domain.Content;
using SharedKernel;

namespace MySync.Application.Abstractions.FileSystem;

/// <summary>
/// Keeps a stream that can be read only once (<c>mysync push --stdin</c>'s standard input) until it
/// can be uploaded (CLAUDE.md §10b). An object's key is the hash of its content, known only when the
/// stream has ended, so it can't be uploaded while it is read: it is copied to a private temporary
/// file, hashed on the way, never held in memory.
/// </summary>
public interface IInputSpool
{
    /// <summary>
    /// Reads <paramref name="input"/> to its end into a new temporary file (readable by this user only).
    /// A full disk or a temp folder that can't be written is <c>Push.SpoolFailed</c>, naming the folder;
    /// nothing is left behind, also when <paramref name="cancellationToken"/> stops it.
    /// </summary>
    Task<Result<ISpooledInput>> SpoolAsync(Stream input, CancellationToken cancellationToken);
}

/// <summary>A spooled stream. Disposing it deletes the temporary file.</summary>
public interface ISpooledInput : IAsyncDisposable
{
    /// <summary>The bytes that arrived.</summary>
    long Size { get; }

    /// <summary>SHA-256 of exactly those bytes, worked out while they were written.</summary>
    ContentHash Sha256 { get; }

    /// <summary>Opens the bytes again, as often as needed (an upload may be retried). Seekable, with <see cref="Stream.Length"/>.</summary>
    Task<Result<Stream>> OpenAsync(CancellationToken cancellationToken);
}
