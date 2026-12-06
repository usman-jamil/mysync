using System.Text;
using MySync.Domain.Text;
using SharedKernel;

namespace MySync.Domain.KeyValues;

/// <summary>
/// One key/value pair of a share (CLAUDE.md §10f): one value per key, replaced on <c>set</c> (last
/// writer wins), with who set it and when. Values are usually secrets: <see cref="ToString"/> never
/// shows one, and no error or log message may.
/// </summary>
public sealed class KvEntry
{
    /// <summary>The most a value may be, in UTF-8 bytes.</summary>
    public const int MaxValueBytes = 64 * 1024;

    /// <summary>The most a stored pair document is read; anything larger is malformed, never buffered whole.</summary>
    public const int MaxDocumentBytes = 1024 * 1024;

    /// <summary>The stored document's format; a reader refuses a higher one.</summary>
    public const int FormatVersion = 1;

    private KvEntry(KvKey key, string value, DateTimeOffset updatedUtc, string updatedBy)
    {
        Key = key;
        Value = value;
        UpdatedUtc = updatedUtc;
        UpdatedBy = updatedBy;
    }

    public KvKey Key { get; }

    /// <summary>UTF-8 text, kept exactly (no trimming here; the CLI decides what input becomes the value).</summary>
    public string Value { get; }

    public DateTimeOffset UpdatedUtc { get; }

    /// <summary><c>user@MACHINE</c>.</summary>
    public string UpdatedBy { get; }

    /// <summary>
    /// The one place a value is checked: at most 64 KiB of UTF-8, no NUL, no unpaired surrogate (it
    /// couldn't be stored as UTF-8). Empty is allowed. Everything else is kept exactly.
    /// </summary>
    public static Result<KvEntry> Create(KvKey key, string value, DateTimeOffset updatedUtc, string updatedBy)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(updatedBy);

        Result check = CheckValue(value);
        return check.IsSuccess
            ? new KvEntry(key, value, updatedUtc, updatedBy)
            : Result.Failure<KvEntry>(check.Error);
    }

    public static Result CheckValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Contains('\0', StringComparison.Ordinal))
        {
            return Result.Failure(KvErrors.InvalidValue("it contains the NUL character"));
        }

        if (TextChecks.HasUnpairedSurrogate(value))
        {
            return Result.Failure(KvErrors.InvalidValue("it isn't valid text"));
        }

        return Encoding.UTF8.GetByteCount(value) > MaxValueBytes
            ? Result.Failure(KvErrors.ValueTooLong(MaxValueBytes))
            : Result.Success();
    }

    /// <summary>The key only, never the value.</summary>
    public override string ToString() => Key.Value;
}
