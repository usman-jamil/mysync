using System.Text;
using MySync.Application.Abstractions.Environment;
using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Domain.KeyValues;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.KeyValues.Set;

/// <summary>
/// <c>mysync kv set</c> (CLAUDE.md §10f): creates the key or replaces its value (last writer wins).
/// A new key that differs from an existing one only by case is refused (<c>Kv.CaseCollision</c>).
/// </summary>
/// <param name="Key">As typed; checked by <see cref="KvKey.Create"/>, whose error never repeats it.</param>
/// <param name="Value">Exactly what is stored. Never shown: <see cref="ToString"/> leaves it out.</param>
public sealed record SetKvCommand(ShareReference? Share, string Key, string Value) : ICommand<SetKvResponse>
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Share = ").Append(Share).Append(", Key = ").Append(Key).Append(", Value = ***");
        return true;
    }
}

/// <param name="Replaced">The key existed (in this spelling) before.</param>
public sealed record SetKvResponse(ShareId ShareId, ShareName? ShareName, KvKey Key, bool Replaced, DateTimeOffset UpdatedUtc, string UpdatedBy);

internal sealed class SetKvCommandHandler(ShareAccess access, IKeyValueStore store, IMachineIdentity machine, IDateTimeProvider clock)
    : ICommandHandler<SetKvCommand, SetKvResponse>
{
    public async Task<Result<SetKvResponse>> Handle(SetKvCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        Result<KvKey> key = KvKey.Create(command.Key);
        if (key.IsFailure)
        {
            return Result.Failure<SetKvResponse>(key.Error);
        }

        Result<KvEntry> entry = KvEntry.Create(key.Value, command.Value, new DateTimeOffset(clock.UtcNow, TimeSpan.Zero), machine.Name);
        if (entry.IsFailure)
        {
            return Result.Failure<SetKvResponse>(entry.Error);
        }

        Result<AccessedShare> share = await access.OpenAsync(command.Share, withName: true, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<SetKvResponse>(share.Error);
        }

        bool replaced = false;
        await foreach (Result<KvKeyInfo> item in store.ListAsync(share.Value.ShareId, cancellationToken))
        {
            if (item.IsFailure)
            {
                if (item.Error.Code == "Kv.Malformed")
                {
                    continue;
                }

                return Result.Failure<SetKvResponse>(item.Error);
            }

            string existing = item.Value.Key.Value;
            if (string.Equals(existing, key.Value.Value, StringComparison.Ordinal))
            {
                replaced = true;
            }
            else if (string.Equals(existing, key.Value.Value, StringComparison.OrdinalIgnoreCase))
            {
                return Result.Failure<SetKvResponse>(KvErrors.CaseCollision(key.Value, item.Value.Key));
            }
        }

        Result put = await store.PutAsync(share.Value.ShareId, entry.Value, cancellationToken);
        return put.IsSuccess
            ? new SetKvResponse(share.Value.ShareId, share.Value.Name, key.Value, replaced, entry.Value.UpdatedUtc, entry.Value.UpdatedBy)
            : Result.Failure<SetKvResponse>(put.Error);
    }
}
