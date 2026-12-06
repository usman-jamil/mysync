using System.Diagnostics.CodeAnalysis;

namespace MySync.Domain.KeyValues;

/// <summary>
/// A key of a share's key/value pairs (CLAUDE.md §10f): <c>[A-Za-z_][A-Za-z0-9_.-]{0,127}</c>,
/// case-sensitive. Also what makes it a safe blob name segment.
/// </summary>
public sealed record KvKey
{
    public const int MaxLength = 128;

    private KvKey(string value) => Value = value;

    public string Value { get; }

    /// <summary>No <c>.</c> or <c>-</c>: usable as an environment variable name (dotenv, shell, PowerShell).</summary>
    public bool IsEnvironmentName => !Value.Contains('.', StringComparison.Ordinal) && !Value.Contains('-', StringComparison.Ordinal);

    public static bool TryCreate([NotNullWhen(true)] string? value, [NotNullWhen(true)] out KvKey? key)
    {
        key = null;
        if (string.IsNullOrEmpty(value) || value.Length > MaxLength || !(char.IsAsciiLetter(value[0]) || value[0] == '_'))
        {
            return false;
        }

        foreach (char c in value.AsSpan(1))
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-'))
            {
                return false;
            }
        }

        key = new KvKey(value);
        return true;
    }

    /// <summary><c>Kv.InvalidKey</c> for anything <see cref="TryCreate"/> refuses. The message doesn't repeat what was typed: it may be a value given in the wrong place.</summary>
    public static SharedKernel.Result<KvKey> Create(string? value) =>
        TryCreate(value, out KvKey? key) ? key : SharedKernel.Result.Failure<KvKey>(KvErrors.InvalidKey);

    public override string ToString() => Value;
}
