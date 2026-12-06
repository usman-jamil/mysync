using MySync.Domain.KeyValues;
using SharedKernel;

namespace MySync.Application.Abstractions.Storage;

/// <summary>A key/value pair's stored document as bytes (Infrastructure, source-generated JSON), shared by every provider.</summary>
public interface IKeyValueSerializer
{
    byte[] Serialize(KvEntry entry);

    /// <summary>
    /// <c>Kv.UnsupportedFormat</c> for a newer format; <c>Kv.Malformed</c> (naming <paramref name="blobName"/>,
    /// never the content) for anything unreadable, failing the Domain's rules, or whose key isn't <paramref name="expected"/>.
    /// </summary>
    Result<KvEntry> Deserialize(ReadOnlySpan<byte> json, KvKey expected, string blobName);
}
