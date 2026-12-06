namespace MySync.Application.Abstractions.Storage;

/// <summary>A small stored document (a note, a key/value pair) as read by a store: its bytes, or that it was too large to read.</summary>
public sealed record StoredDocument(byte[] Bytes, bool TooLarge)
{
    /// <summary>
    /// Reads at most <paramref name="maxBytes"/> + 1 bytes: a document longer than the limit is
    /// <see cref="TooLarge"/> (malformed to the caller), never buffered whole. For the stores.
    /// </summary>
    public static async Task<StoredDocument> ReadAsync(Stream content, int maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        byte[] buffer = new byte[maxBytes + 1];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await content.ReadAsync(buffer.AsMemory(total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total > maxBytes ? new StoredDocument([], TooLarge: true) : new StoredDocument(buffer[..total], TooLarge: false);
    }
}
