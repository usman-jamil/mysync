using System.Security.Cryptography;
using System.Text;

namespace MySync.LocalSiteHost.Hosting;

/// <summary>
/// The secret in the link <c>mysync web</c> prints (CLAUDE.md §10g): 32 random bytes, new on every
/// start, base64url. Compared in constant time; never logged, never in an error or the lock file.
/// </summary>
internal sealed class SessionToken
{
    private readonly byte[] _bytes;

    private SessionToken(string value)
    {
        Value = value;
        _bytes = Encoding.ASCII.GetBytes(value);
    }

    public string Value { get; }

    public static SessionToken New() => new(Base64Url(RandomNumberGenerator.GetBytes(32)));

    /// <summary>For tests: a token of a known value.</summary>
    internal static SessionToken Of(string value) => new(value);

    public bool Matches(string? candidate)
    {
        if (candidate is null || candidate.Length != Value.Length)
        {
            return false;
        }

        byte[] given = Encoding.ASCII.GetBytes(candidate);
        return given.Length == _bytes.Length && CryptographicOperations.FixedTimeEquals(given, _bytes);
    }

    public override string ToString() => "***";

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
