using System.Globalization;
using SharedKernel;

namespace MySync.Domain.KeyValues;

/// <summary>Why a key/value pair couldn't be set, found or read (CLAUDE.md §10f). No message ever contains a value.</summary>
public static class KvErrors
{
    /// <summary>Doesn't repeat what was typed: a value typed where the key goes must not be echoed.</summary>
    public static readonly Error InvalidKey = Error.Validation(
        "Kv.InvalidKey",
        "That isn't a key: a key starts with a letter or '_', then up to 127 letters, digits, '_', '.' or '-'.");

    public static Error ValueTooLong(int limitBytes) => Error.Validation(
        "Kv.ValueTooLong",
        string.Create(CultureInfo.InvariantCulture, $"The value is too long: at most {limitBytes / 1024} KiB of text."));

    public static Error InvalidValue(string detail) => Error.Validation(
        "Kv.InvalidValue", $"That can't be a value: {detail}.");

    public static Error NotFound(KvKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Error.NotFound("Kv.NotFound", $"No key {key.Value} in this share. List them with: mysync kv");
    }

    /// <summary>A new key that differs from an existing one only by case: Windows environment variables can't hold both.</summary>
    public static Error CaseCollision(KvKey key, KvKey existing)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(existing);
        return Error.Conflict(
            "Kv.CaseCollision",
            $"The share already has {existing.Value}, which differs from {key.Value} only by case. Use {existing.Value}, or delete it first.");
    }

    /// <summary>For export: a key with <c>.</c> or <c>-</c> can't be an environment variable. A warning, not a failure.</summary>
    public static Error NotAnEnvironmentName(KvKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Error.Validation(
            "Kv.NotAnEnvironmentName",
            $"{key.Value} was left out: it isn't a valid environment variable name ('.' and '-' aren't allowed). --format json includes it.");
    }

    /// <summary>A stored pair that can't be read, or whose key isn't its blob's name. Reported (naming the blob, never its content), not fatal.</summary>
    public static Error Malformed(string blobName) => Error.Problem(
        "Kv.Malformed", $"'{blobName}' isn't a key/value pair this mysync can read; it was skipped.");

    public static Error UnsupportedFormat(string blobName, int format) => Error.Problem(
        "Kv.UnsupportedFormat",
        string.Create(CultureInfo.InvariantCulture, $"'{blobName}' uses key/value format {format}, which is newer than this mysync supports. Upgrade mysync."));
}
