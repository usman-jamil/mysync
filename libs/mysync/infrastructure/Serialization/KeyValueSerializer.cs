using System.Text.Json;
using System.Text.Json.Serialization;
using MySync.Application.Abstractions.Storage;
using MySync.Domain.KeyValues;
using SharedKernel;

namespace MySync.Infrastructure.Serialization;

/// <summary>
/// <c>shares/&lt;id&gt;/kv/&lt;key&gt;.json</c> (CLAUDE.md §10f): compact, source-generated, properties
/// in a fixed order, the value last. Read strictly like a note. Errors name the blob, never the
/// value: a JSON exception's text can quote the document, so it is never passed on.
/// </summary>
internal sealed class KeyValueSerializer : IKeyValueSerializer
{
    public byte[] Serialize(KvEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        KvEntryJson json = new(KvEntry.FormatVersion, entry.Key.Value, entry.UpdatedUtc, entry.UpdatedBy, entry.Value);
        return JsonSerializer.SerializeToUtf8Bytes(json, KeyValueJsonContext.Default.KvEntryJson);
    }

    public Result<KvEntry> Deserialize(ReadOnlySpan<byte> json, KvKey expected, string blobName)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(blobName);
        KvEntryJson? parsed;
        try
        {
            DocumentFormatJson? probe = JsonSerializer.Deserialize(json, KeyValueJsonContext.Default.DocumentFormatJson);
            if (probe?.Format > KvEntry.FormatVersion)
            {
                return Result.Failure<KvEntry>(KvErrors.UnsupportedFormat(blobName, probe.Format.Value));
            }

            parsed = JsonSerializer.Deserialize(json, KeyValueJsonContext.Default.KvEntryJson);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return Result.Failure<KvEntry>(KvErrors.Malformed(blobName));
        }

        if (parsed is not { Format: KvEntry.FormatVersion, Key: { } key, UpdatedUtc: { } updatedUtc, UpdatedBy: { } updatedBy, Value: { } value }
            || !string.Equals(key, expected.Value, StringComparison.Ordinal))
        {
            return Result.Failure<KvEntry>(KvErrors.Malformed(blobName));
        }

        Result<KvEntry> entry = KvEntry.Create(expected, value, updatedUtc, updatedBy);
        return entry.IsSuccess ? entry : Result.Failure<KvEntry>(KvErrors.Malformed(blobName));
    }
}

internal sealed record KvEntryJson(int? Format, string? Key, DateTimeOffset? UpdatedUtc, string? UpdatedBy, string? Value);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, Converters = [typeof(UtcTimestampConverter)])]
[JsonSerializable(typeof(KvEntryJson))]
[JsonSerializable(typeof(DocumentFormatJson))]
internal sealed partial class KeyValueJsonContext : JsonSerializerContext;
