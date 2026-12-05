using System.Collections.Immutable;
using MySync.Application.Abstractions.Environment;
using MySync.Application.Abstractions.FileSystem;
using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.State;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Sync.Pipeline;
using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using MySync.Domain.Shares;
using MySync.Domain.State;
using SharedKernel;

namespace MySync.Application.Shares.Init;

/// <summary>
/// <c>mysync init [--name &lt;name&gt;] [--no-compress] [--force]</c> (CLAUDE.md §9): make this folder a
/// new, <b>empty</b> share, like <c>git init</c>. The name is claimed first, revision 1 is committed
/// with no entries, and <c>.mysynctool</c> gets an empty base. Nothing is scanned or uploaded: the
/// folder's files then show as new here, and the first <c>mysync sync</c> uploads them.
/// </summary>
/// <param name="Name">The share's name; <c>null</c> for one made from this folder's name (<see cref="ShareName.SuggestFrom"/>).</param>
/// <param name="Compression">
/// The setting the share starts with; <c>null</c> for <see cref="CompressionSettings.DefaultForNewShares"/>
/// (on: revision 1 in the compressed format). <see cref="CompressionSetting.None"/> is <c>--no-compress</c>.
/// </param>
/// <param name="Force">Allow the home directory or a drive root.</param>
public sealed record InitShareCommand(ShareName? Name = null, CompressionSetting? Compression = null, bool Force = false) : ICommand<InitShareResponse>;

/// <param name="Revision">Always 1: the empty first revision.</param>
public sealed record InitShareResponse(ShareId ShareId, ShareName Name, CompressionSetting Compression, long Revision);

internal sealed class InitShareCommandHandler(
    IFolderLock folderLock,
    IShareStateStore stateStore,
    IShareStore store,
    ILocalFolder folder,
    IAliasStore aliases,
    IMachineIdentity machine,
    IDateTimeProvider clock,
    RemoteCommitter committer)
    : ICommandHandler<InitShareCommand, InitShareResponse>
{
    public async Task<Result<InitShareResponse>> Handle(InitShareCommand command, CancellationToken cancellationToken)
    {
        Result<IAsyncDisposable> locked = await folderLock.AcquireAsync(cancellationToken);
        if (locked.IsFailure)
        {
            return Result.Failure<InitShareResponse>(locked.Error);
        }

        await using IAsyncDisposable held = locked.Value;

        Result<ShareState?> existing = await stateStore.LoadAsync(cancellationToken);
        if (existing.IsFailure)
        {
            return Result.Failure<InitShareResponse>(existing.Error);
        }

        if (existing.Value is { } state)
        {
            return Result.Failure<InitShareResponse>(ShareErrors.AlreadyAShare(state.ShareId));
        }

        if (folder.IsUnsafeRoot && !command.Force)
        {
            return Result.Failure<InitShareResponse>(ShareErrors.UnsafeRoot(folder.RootPath));
        }

        // A share is never created with a name nobody chose: --name, or this folder's own name.
        if ((command.Name ?? ShareName.SuggestFrom(FolderName(folder.RootPath))) is not { } name)
        {
            return Result.Failure<InitShareResponse>(ShareErrors.NameRequired());
        }

        Result<StorageLocation> location = store.GetLocation();
        if (location.IsFailure)
        {
            return Result.Failure<InitShareResponse>(location.Error);
        }

        Result ready = await store.EnsureReadyForNewShareAsync(cancellationToken);
        if (ready.IsFailure)
        {
            return Result.Failure<InitShareResponse>(ready.Error);
        }

        // The name first: claiming it is the uniqueness check (If-None-Match: *). If the commit below
        // fails, the name stays and the share shows up as incomplete (delete frees it).
        var shareId = ShareId.New();
        DateTimeOffset now = new(clock.UtcNow, TimeSpan.Zero);
        Result claimed = await ShareNameClaim.ClaimAsync(aliases, name, shareId, now, machine.Name, cancellationToken);
        if (claimed.IsFailure)
        {
            return Result.Failure<InitShareResponse>(claimed.Error);
        }

        CompressionSetting compression = command.Compression ?? CompressionSettings.DefaultForNewShares;
        Result<Manifest> manifest = Manifest.CreateNew(shareId, [], now, machine.Name, compression);
        if (manifest.IsFailure)
        {
            return Result.Failure<InitShareResponse>(manifest.Error);
        }

        Result<string> created = await store.CreateManifestAsync(shareId, manifest.Value, cancellationToken);
        if (created.IsFailure)
        {
            return Result.Failure<InitShareResponse>(created.Error);
        }

        await committer.WriteHistoryAsync(shareId, manifest.Value, cancellationToken);

        Result saved = await stateStore.SaveAsync(
            ShareState.Create(
                location.Value,
                shareId,
                manifest.Value.Revision,
                ImmutableSortedDictionary.Create<SharePath, ManifestEntry>(SharePath.OrdinalComparer),
                ImmutableSortedDictionary.Create<SharePath, HashCacheEntry>(SharePath.OrdinalComparer),
                []),
            cancellationToken);
        return saved.IsFailure
            ? Result.Failure<InitShareResponse>(saved.Error)
            : new InitShareResponse(shareId, name, compression, manifest.Value.Revision.Value);
    }

    private static string FolderName(string root) => Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
}
