using MySync.Application.Abstractions.Storage;
using MySync.Domain.Manifests;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.Shares;

/// <summary>A share opened for its notes or key/value pairs: its ID, a name to show, and HEAD.</summary>
/// <param name="Name">The name it was given by, else (when asked for) its first name; <c>null</c> for a share without one.</param>
internal sealed record AccessedShare(ShareId ShareId, ShareName? Name, Manifest Head);

/// <summary>
/// The share <c>mysync notes</c> and <c>mysync kv</c> act on (CLAUDE.md §10e, §10f): <c>--share
/// &lt;name|id&gt;</c>, or this folder's (outside a share: <c>Shares.NotAShare</c>, as for
/// <c>compression</c>). HEAD is read so a missing, unfinished or deleted share is refused; nothing
/// is written: no manifest, no <c>.mysynctool</c>, no lock, no log.
/// </summary>
internal sealed class ShareAccess(ShareFolder shareFolder, ShareResolver resolver, ShareNames names, IShareStore store)
{
    /// <param name="withName">Look the name up when the share wasn't given by one (one listing of the names): only for output that shows it.</param>
    public async Task<Result<AccessedShare>> OpenAsync(ShareReference? reference, bool withName, CancellationToken cancellationToken)
    {
        ShareId shareId;
        ShareName? name = null;
        if (reference is null)
        {
            Result<Domain.State.ShareState> here = await shareFolder.LoadAsync(cancellationToken);
            if (here.IsFailure)
            {
                return Result.Failure<AccessedShare>(here.Error);
            }

            shareId = here.Value.ShareId;
        }
        else
        {
            Result<Domain.State.StorageLocation> location = store.GetLocation();
            if (location.IsFailure)
            {
                return Result.Failure<AccessedShare>(location.Error);
            }

            Result<ResolvedShare> resolved = await resolver.ResolveAsync(reference, cancellationToken);
            if (resolved.IsFailure)
            {
                return Result.Failure<AccessedShare>(resolved.Error);
            }

            shareId = resolved.Value.ShareId;
            name = resolved.Value.Name;
        }

        Result<ManifestSnapshot?> head = await store.GetManifestAsync(shareId, cancellationToken);
        if (head.IsFailure)
        {
            return Result.Failure<AccessedShare>(head.Error);
        }

        if (head.Value is not { Manifest: { } manifest })
        {
            return Result.Failure<AccessedShare>(name is not null ? ShareErrors.Incomplete(name, shareId) : ShareErrors.NotFound(shareId));
        }

        if (manifest.Deletion is { } deletion)
        {
            return Result.Failure<AccessedShare>(ShareErrors.Deleted(shareId, deletion));
        }

        if (name is null && withName)
        {
            Result<IReadOnlyList<ShareName>> known = await names.OfAsync(shareId, cancellationToken);
            name = known is { IsSuccess: true, Value.Count: > 0 } ? known.Value[0] : null; // only for display
        }

        return new AccessedShare(shareId, name, manifest);
    }
}
