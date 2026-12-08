using System.Buffers;
using System.Security.Cryptography;
using MySync.Application.Abstractions.FileSystem;
using MySync.Domain.Content;
using MySync.Domain.Paths;
using MySync.Domain.Sync.Push;
using SharedKernel;

namespace MySync.Infrastructure.FileSystem;

/// <summary>
/// <see cref="IInputSpool"/> in the system's temp folder (<see cref="Path.GetTempPath"/>: <c>TMPDIR</c>,
/// <c>TEMP</c>): one file per push, <c>mysync-stdin-&lt;random&gt;.tmp</c>, created for this user
/// alone (mode 0600 on Unix; Windows' temp folder is per user). Deleted when the push is done, when it
/// fails and when it is cancelled. Not a folder of the share: the share root may be read-only on a server.
/// </summary>
internal sealed class TempFileInputSpool : IInputSpool
{
    internal const string FilePrefix = "mysync-stdin-";

    internal const string FileSuffix = ".tmp";

    // CLAUDE.md §12: at least 81920 bytes.
    private const int BufferSize = 128 * 1024;

    /// <summary>Files a push killed outright (power loss, kill -9) couldn't delete: removed by a later push after this long.</summary>
    private static readonly TimeSpan LeftoverAge = TimeSpan.FromDays(7);

    private readonly Func<string> _folder;

    public TempFileInputSpool()
        : this(Path.GetTempPath)
    {
    }

    /// <param name="folder">Where the files go; tests pass their own.</param>
    internal TempFileInputSpool(Func<string> folder) => _folder = folder;

    public async Task<Result<ISpooledInput>> SpoolAsync(Stream input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        string folder = _folder();
        RemoveLeftovers(folder);
        string path = Path.Combine(folder, FilePrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12)) + FileSuffix);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        long size = 0;
        bool kept = false;
        try
        {
            await using (FileStream file = new(path, CreateOptions()))
            {
                while (true)
                {
                    int read;
                    try
                    {
                        read = await input.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken);
                    }
                    catch (IOException exception)
                    {
                        // The input broke (not the temp folder's fault).
                        return Result.Failure<ISpooledInput>(LocalFileErrors.Unreadable(PushStdin.SourceLabel, exception.Message));
                    }

                    if (read == 0)
                    {
                        break;
                    }

                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    size += read;
                }

                await file.FlushAsync(cancellationToken);
            }

            kept = true;
            return new Spooled(path, size, ContentHash.FromBytes(hash.GetHashAndReset()));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result.Failure<ISpooledInput>(PushErrors.SpoolFailed(folder, exception.Message));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            if (!kept)
            {
                Delete(path);
            }
        }
    }

    // CreateNew: a name nobody else has. 0600 where the OS has modes.
    private static FileStreamOptions CreateOptions()
    {
        FileStreamOptions options = new()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
            BufferSize = 0,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }

    private static void RemoveLeftovers(string folder)
    {
        try
        {
            DateTime before = DateTime.UtcNow - LeftoverAge;
            foreach (string leftover in Directory.EnumerateFiles(folder, FilePrefix + "*" + FileSuffix))
            {
                if (File.GetLastWriteTimeUtc(leftover) < before)
                {
                    Delete(leftover);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort: the temp folder may not even exist yet; creating the file says so properly.
        }
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort, as for every clean-up.
        }
    }

    private sealed class Spooled(string path, long size, ContentHash sha256) : ISpooledInput
    {
        public long Size => size;

        public ContentHash Sha256 => sha256;

        public Task<Result<Stream>> OpenAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
#pragma warning disable CA2000 // The caller owns and disposes the stream.
                Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
#pragma warning restore CA2000
                return Task.FromResult(Result.Success(stream));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Task.FromResult(Result.Failure<Stream>(PushErrors.SpoolFailed(System.IO.Path.GetDirectoryName(path) ?? path, exception.Message)));
            }
        }

        public ValueTask DisposeAsync()
        {
            Delete(path);
            return ValueTask.CompletedTask;
        }
    }
}
