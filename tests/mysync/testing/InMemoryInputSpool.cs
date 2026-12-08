using System.Security.Cryptography;
using MySync.Application.Abstractions.FileSystem;
using MySync.Domain.Content;
using SharedKernel;

namespace MySync.Testing;

/// <summary>
/// <see cref="IInputSpool"/> in memory, for <c>mysync push --stdin</c>: counts what is spooled, what is
/// still held (the real one's temp files) and the largest single read, and can be made to fail.
/// </summary>
public sealed class InMemoryInputSpool : IInputSpool
{
    private const int ChunkSize = 81920;

    private int _held;

    /// <summary>How many inputs were spooled.</summary>
    public int Spooled { get; private set; }

    /// <summary>Spooled inputs not yet released: what would still be on disk.</summary>
    public int Held => Volatile.Read(ref _held);

    /// <summary>The largest buffer one read asked the input for: the input is read in chunks, never whole.</summary>
    public int LargestRead { get; private set; }

    /// <summary>What the last input held.</summary>
    public byte[]? LastBytes { get; private set; }

    /// <summary>Returned instead of spooling (a full disk), after the input was read.</summary>
    public Error? Failure { get; set; }

    /// <summary>How many times a spooled input was opened again (for an upload).</summary>
    public int Opens { get; private set; }

    public async Task<Result<ISpooledInput>> SpoolAsync(Stream input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        using MemoryStream copy = new();
        byte[] buffer = new byte[ChunkSize];
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            LargestRead = Math.Max(LargestRead, buffer.Length);
            await copy.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        if (Failure is { } failure)
        {
            return Result.Failure<ISpooledInput>(failure);
        }

        byte[] bytes = copy.ToArray();
        LastBytes = bytes;
        Spooled++;
        Interlocked.Increment(ref _held);
        return new Item(this, bytes, ContentHash.FromBytes(SHA256.HashData(bytes)));
    }

    private sealed class Item(InMemoryInputSpool owner, byte[] bytes, ContentHash hash) : ISpooledInput
    {
        private int _released;

        public long Size => bytes.LongLength;

        public ContentHash Sha256 => hash;

        public Task<Result<Stream>> OpenAsync(CancellationToken cancellationToken)
        {
            owner.Opens++;
            return Task.FromResult(Result.Success<Stream>(new MemoryStream(bytes, writable: false)));
        }

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                Interlocked.Decrement(ref owner._held);
            }

            return ValueTask.CompletedTask;
        }
    }
}
