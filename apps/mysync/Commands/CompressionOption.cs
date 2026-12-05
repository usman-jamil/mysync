using MySync.Domain.Manifests;
using SharedKernel;

namespace MySync.Cli.Commands;

/// <summary>
/// <c>--no-compress</c> and the deprecated <c>--compress</c> of <c>init</c> and <c>push</c> (CLAUDE.md §6):
/// new shares are compressed by default (<see cref="CompressionSettings.DefaultForNewShares"/>). The CLI is
/// the only place that knows <c>--compress</c>: accepted, hidden from the help, and it only adds a warning.
/// </summary>
internal static class CompressionOption
{
    public const string NoLongerNeeded = "--compress is no longer needed: new shares are compressed by default.";

    public static readonly Error Conflict = Error.Validation(
        "Cli.CompressAndNoCompress",
        "--compress and --no-compress can't be used together. New shares are compressed by default; --no-compress turns that off.");

    public static bool BothGiven(bool compress, bool noCompress) => compress && noCompress;

    /// <summary>What the Application command is asked for: <c>null</c> (the default), or the setting named. Check <see cref="BothGiven(bool, bool)"/> first.</summary>
    public static CompressionSetting? Setting(bool compress, bool noCompress) => (compress, noCompress) switch
    {
        (_, true) => CompressionSetting.None,
        (true, _) => CompressionSetting.Gzip,
        _ => null,
    };
}
