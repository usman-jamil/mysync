using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MySync.Testing;

/// <summary>
/// The real storage the integration and end-to-end suites run against (CLAUDE.md §14): a
/// test-only Azure storage account and a test-only S3 bucket, named by <c>MYSYNC_TEST_*</c>
/// variables. There is no emulator. Without the variables a suite <b>skips</b> (a developer's
/// machine); with <see cref="RequireVariable"/> set it <b>fails</b> instead (CI), so missing
/// secrets can't pass as green.
/// </summary>
/// <remarks>
/// The developer's own <c>AZURE_STORAGE_CONNECTION_STRING</c>, <c>MYSYNC_S3_BUCKET</c> and the like
/// are never read: tests touch only storage named for tests.
/// </remarks>
public static partial class TestStorage
{
    private static readonly ConcurrentDictionary<string, bool> Publications = new(StringComparer.Ordinal);

    public const string RequireVariable = "MYSYNC_TEST_REQUIRE_STORAGE";

    /// <summary>Whether missing test storage fails the run (CI) rather than skipping (a developer's machine).</summary>
    public static bool Required =>
        Environment.GetEnvironmentVariable(RequireVariable) is { } value
        && (value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Records a publication this run wrote, so the fixtures delete its <c>p/&lt;id&gt;/</c> at the end.
    /// The publishing buckets and accounts are shared by every test project, and those run at the
    /// same time: a clean-up may delete only publications it knows are its own, never "everything
    /// written since the run started" (that removed another project's publication mid-test).
    /// </summary>
    /// <returns><paramref name="publishId"/>, for use inline.</returns>
    public static string TrackPublication(string publishId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publishId);
        Publications.TryAdd(publishId, true);
        return publishId;
    }

    /// <summary>Records every publication a share's <c>publications.json</c> names (the end-to-end tests publish through mysync itself).</summary>
    internal static void TrackRegistry(string registryJson)
    {
        foreach (Match match in RegistryId().Matches(registryJson))
        {
            Publications.TryAdd(match.Groups[1].Value, true);
        }
    }

    /// <summary>Every publication this run recorded, as <c>p/&lt;id&gt;/</c> prefixes.</summary>
    internal static IReadOnlyList<string> TrackedPublicationPrefixes => [.. Publications.Keys.Order(StringComparer.Ordinal).Select(id => $"p/{id}/")];

    [GeneratedRegex("\"id\"\\s*:\\s*\"([0-9A-Za-z]{22})\"")]
    private static partial Regex RegistryId();

    /// <summary>
    /// <c>t-&lt;8 hex&gt;-</c>: starts every container (Azure) and key prefix (S3) this run creates, so the
    /// fixtures can delete exactly what this run wrote.
    /// </summary>
    public static string RunPrefix { get; } = "t-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8] + "-";

    /// <summary>
    /// Skips the test (or fails it, with <see cref="RequireVariable"/>): the storage it needs isn't
    /// configured. Never returns; typed so a property can end in it.
    /// </summary>
    public static T Unavailable<T>(string what, params string[] variables)
    {
        string message = $"{what} isn't configured: set {string.Join(", ", variables)} (see .github/workflows/ci.yml for what CI uses).";
        if (Required)
        {
            throw new InvalidOperationException(message + $" {RequireVariable} is set, so this fails instead of skipping.");
        }

        throw Xunit.Sdk.SkipException.ForSkip(message);
    }

    internal static string? Variable(string name) =>
        Environment.GetEnvironmentVariable(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
}
