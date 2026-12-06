using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Domain.KeyValues;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.KeyValues.Delete;

/// <summary><c>mysync kv delete &lt;key&gt;</c>: removes the pair at once. A missing key is <c>Kv.NotFound</c>.</summary>
public sealed record DeleteKvCommand(ShareReference? Share, string Key) : ICommand<DeleteKvResponse>;

public sealed record DeleteKvResponse(ShareId ShareId, KvKey Key);

internal sealed class DeleteKvCommandHandler(ShareAccess access, IKeyValueStore store) : ICommandHandler<DeleteKvCommand, DeleteKvResponse>
{
    public async Task<Result<DeleteKvResponse>> Handle(DeleteKvCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        Result<KvKey> key = KvKey.Create(command.Key);
        if (key.IsFailure)
        {
            return Result.Failure<DeleteKvResponse>(key.Error);
        }

        Result<AccessedShare> share = await access.OpenAsync(command.Share, withName: false, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<DeleteKvResponse>(share.Error);
        }

        Result<bool> deleted = await store.DeleteAsync(share.Value.ShareId, key.Value, cancellationToken);
        if (deleted.IsFailure)
        {
            return Result.Failure<DeleteKvResponse>(deleted.Error);
        }

        return deleted.Value ? new DeleteKvResponse(share.Value.ShareId, key.Value) : Result.Failure<DeleteKvResponse>(KvErrors.NotFound(key.Value));
    }
}
