using System.Collections.Immutable;
using MySync.Application.Shares.Init;
using MySync.Application.Sync.Run;
using MySync.Domain.Manifests;
using MySync.Domain.Shares;
using MySync.Domain.Sync;
using SharedKernel;

namespace MySync.Testing;

/// <summary>
/// "A share made from this folder", the way people make one: <c>mysync init</c> (an empty
/// revision 1), then the first <c>mysync sync</c>, which uploads the folder (revision 2, unless the
/// folder is empty).
/// </summary>
/// <param name="Sync">The first sync's report.</param>
public sealed record CreatedShare(ShareId ShareId, ShareName Name, CompressionSetting Compression, SyncReport Sync)
{
    public TransferTotals Uploaded => Sync.Uploaded;

    public ImmutableArray<SkippedPath> Skipped => Sync.Skipped;

    public ImmutableArray<string> Warnings => Sync.Warnings;

    /// <summary>Init, then the first sync; a failure of either is the result.</summary>
    public static async Task<Result<CreatedShare>> InitAndSyncAsync(
        Func<InitShareCommand, Task<Result<InitShareResponse>>> init,
        Func<RunSyncCommand, Task<Result<SyncReport>>> sync,
        InitShareCommand command,
        RunSyncCommand? first = null)
    {
        ArgumentNullException.ThrowIfNull(init);
        ArgumentNullException.ThrowIfNull(sync);

        Result<InitShareResponse> created = await init(command);
        if (created.IsFailure)
        {
            return Result.Failure<CreatedShare>(created.Error);
        }

        Result<SyncReport> synced = await sync(first ?? new RunSyncCommand());
        return synced.IsFailure
            ? Result.Failure<CreatedShare>(synced.Error)
            : new CreatedShare(created.Value.ShareId, created.Value.Name, created.Value.Compression, synced.Value);
    }
}
