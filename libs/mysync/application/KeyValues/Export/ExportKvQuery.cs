using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Application.Sync;
using MySync.Domain.KeyValues;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Application.KeyValues.Export;

/// <summary>
/// <c>mysync kv export</c> (CLAUDE.md §10f): every pair, formatted by <see cref="KvExport"/>. Keys that
/// can't be environment variables (every format but json) and pairs that can't be read are warnings.
/// </summary>
public sealed record ExportKvQuery(ShareReference? Share, KvExportFormat Format) : IQuery<KvExportResponse>;

/// <param name="Text">The output, with every value in it. Never logged.</param>
/// <param name="Values">The pairs exported, ordinal (for <c>--json</c>).</param>
public sealed record KvExportResponse(ShareId ShareId, string Text, IReadOnlyList<KvEntry> Values, IReadOnlyList<Error> Warnings)
{
    /// <summary>No values: the record's default would print <see cref="Text"/>.</summary>
    public override string ToString() => $"KvExportResponse {{ ShareId = {ShareId}, Values = {Values.Count} }}";
}

internal sealed class ExportKvQueryHandler(ShareAccess access, IKeyValueStore store, SyncOptions options) : IQueryHandler<ExportKvQuery, KvExportResponse>
{
    public async Task<Result<KvExportResponse>> Handle(ExportKvQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Result<AccessedShare> share = await access.OpenAsync(query.Share, withName: false, cancellationToken);
        if (share.IsFailure)
        {
            return Result.Failure<KvExportResponse>(share.Error);
        }

        ShareId shareId = share.Value.ShareId;
        Result<KvListing> listing = await KvListing.ReadAsync(store, shareId, cancellationToken);
        if (listing.IsFailure)
        {
            return Result.Failure<KvExportResponse>(listing.Error);
        }

        IReadOnlyList<KvKeyInfo> keys = listing.Value.Keys;
        var read = new Result<KvEntry?>[keys.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, keys.Count),
            new ParallelOptions { MaxDegreeOfParallelism = options.MaxParallelism, CancellationToken = cancellationToken },
            async (index, token) => read[index] = await store.GetAsync(shareId, keys[index].Key, token));

        List<Error> warnings = [.. listing.Value.Warnings];
        List<KvEntry> values = [];
        foreach (Result<KvEntry?> entry in read)
        {
            if (entry.IsFailure)
            {
                if (entry.Error.Code is not ("Kv.Malformed" or "Kv.UnsupportedFormat"))
                {
                    return Result.Failure<KvExportResponse>(entry.Error);
                }

                warnings.Add(entry.Error);
            }
            else if (entry.Value is { } found)
            {
                values.Add(found); // a key deleted while it was listed is left out
            }
        }

        KvExportOutput output = KvExport.Write(values.Select(v => new KeyValuePair<KvKey, string>(v.Key, v.Value)), query.Format);
        warnings.AddRange(output.LeftOut.Select(KvErrors.NotAnEnvironmentName));
        return new KvExportResponse(shareId, output.Text, values, warnings);
    }
}
