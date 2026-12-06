using System.Text;
using MySync.Application.Abstractions.Storage;
using MySync.Domain.KeyValues;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using SharedKernel;
using Shouldly;
using Xunit;

namespace MySync.Testing.Contracts;

/// <summary>
/// The behaviour every <see cref="IKeyValueStore"/> must have. Derive once per implementation:
/// <see cref="InMemoryKeyValueStore"/> in the application unit tests, Azure and S3 against real test
/// storage in their integration tests. If the fake and a real provider disagree, the fake is wrong.
/// </summary>
public abstract class KeyValueStoreContractTests
{
    private static readonly DateTimeOffset Set = new(2026, 12, 6, 5, 31, 44, 902, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A fresh, isolated, empty store whose container exists.</summary>
    protected abstract Task<IKeyValueStore> CreateStoreAsync();

    /// <summary>Writes these bytes at this blob name (a layout name) next to the store's pairs, as another tool could.</summary>
    protected abstract Task PlantAsync(IKeyValueStore store, string blobName, byte[] bytes);

    protected static KvKey Key(string value) => KvKey.Create(value).Value;

    protected static KvEntry Entry(string key, string value, string by = "usman@LAPTOP7", DateTimeOffset? at = null) =>
        KvEntry.Create(Key(key), value, at ?? Set, by).Value;

    [Fact]
    public async Task Put_Should_StoreThePair_AndGetShouldReadItBack()
    {
        IKeyValueStore store = await CreateStoreAsync();
        var shareId = ShareId.New();

        Unwrap(await store.PutAsync(shareId, Entry("DB_PASSWORD", "s3cr3t"), Ct));

        ShouldMatch(Unwrap(await store.GetAsync(shareId, Key("DB_PASSWORD"), Ct)), Entry("DB_PASSWORD", "s3cr3t"));
    }

    [Fact]
    public async Task PutAgain_Should_ReplaceTheValue()
    {
        IKeyValueStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        Unwrap(await store.PutAsync(shareId, Entry("API_URL", "https://old.example.com"), Ct));

        Unwrap(await store.PutAsync(shareId, Entry("API_URL", "https://new.example.com", "ali@SERVER01", Set.AddHours(1)), Ct));

        ShouldMatch(Unwrap(await store.GetAsync(shareId, Key("API_URL"), Ct)), Entry("API_URL", "https://new.example.com", "ali@SERVER01", Set.AddHours(1)));
        (await ListAsync(store, shareId)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task List_Should_ShowKeysSizesAndTimes_InOrdinalOrder()
    {
        IKeyValueStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        DateTimeOffset before = DateTimeOffset.UtcNow.AddMinutes(-10);
        Unwrap(await store.PutAsync(shareId, Entry("b.key", "short"), Ct));
        Unwrap(await store.PutAsync(shareId, Entry("A_KEY", new string('x', 5000)), Ct));
        Unwrap(await store.PutAsync(shareId, Entry("_under", string.Empty), Ct));

        List<Result<KvKeyInfo>> listed = await ListAsync(store, shareId);

        listed.ShouldAllBe(item => item.IsSuccess);
        listed.Select(item => item.Value.Key.Value).ShouldBe(["A_KEY", "_under", "b.key"]);
        KvKeyInfo big = listed[0].Value;
        KvKeyInfo small = listed[2].Value;
        big.Size.ShouldBeGreaterThanOrEqualTo(5000);
        small.Size.ShouldBeGreaterThanOrEqualTo(5);
        big.Size.ShouldBeGreaterThan(small.Size);
        listed.ShouldAllBe(item => item.Value.LastModifiedUtc > before && item.Value.LastModifiedUtc < DateTimeOffset.UtcNow.AddMinutes(10));
    }

    [Fact]
    public async Task Delete_Should_SayWhetherTheKeyExisted()
    {
        IKeyValueStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        Unwrap(await store.PutAsync(shareId, Entry("GONE", "x"), Ct));

        Unwrap(await store.DeleteAsync(shareId, Key("GONE"), Ct)).ShouldBeTrue();
        Unwrap(await store.DeleteAsync(shareId, Key("GONE"), Ct)).ShouldBeFalse();
        Unwrap(await store.DeleteAsync(shareId, Key("NEVER"), Ct)).ShouldBeFalse();

        Unwrap(await store.GetAsync(shareId, Key("GONE"), Ct)).ShouldBeNull();
        (await ListAsync(store, shareId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task KeysDifferingOnlyByCase_Should_BeSeparateBlobs()
    {
        IKeyValueStore store = await CreateStoreAsync();
        var shareId = ShareId.New();

        Unwrap(await store.PutAsync(shareId, Entry("Api_Key", "lower"), Ct));
        Unwrap(await store.PutAsync(shareId, Entry("API_KEY", "upper"), Ct));

        Unwrap(await store.GetAsync(shareId, Key("Api_Key"), Ct))!.Value.ShouldBe("lower");
        Unwrap(await store.GetAsync(shareId, Key("API_KEY"), Ct))!.Value.ShouldBe("upper");
        (await ListAsync(store, shareId)).Select(item => item.Value.Key.Value).ShouldBe(["API_KEY", "Api_Key"]);
    }

    [Fact]
    public async Task ValuesAtTheLimit_Empty_AndMultiLine_Should_RoundTripExactly()
    {
        IKeyValueStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        string atLimit = string.Concat(Enumerable.Repeat("é€<'\"\\$", KvEntry.MaxValueBytes / 16)) is { } fill
            ? fill + new string('z', KvEntry.MaxValueBytes - Encoding.UTF8.GetByteCount(fill))
            : string.Empty;
        Encoding.UTF8.GetByteCount(atLimit).ShouldBe(KvEntry.MaxValueBytes);
        const string Pem = "-----BEGIN CERTIFICATE-----\r\nMIIBÿline\n\n  indented\t \n-----END CERTIFICATE-----\n\n";
        string[] values = [atLimit, string.Empty, Pem, " leading and trailing spaces ", "emoji 🔑 and \u001b[31m escapes"];

        for (int i = 0; i < values.Length; i++)
        {
            Unwrap(await store.PutAsync(shareId, Entry($"K{i}", values[i]), Ct));
        }

        for (int i = 0; i < values.Length; i++)
        {
            Unwrap(await store.GetAsync(shareId, Key($"K{i}"), Ct))!.Value.ShouldBe(values[i]);
        }
    }

    [Fact]
    public async Task AMalformedOrStrayBlob_Should_BeReported_WithoutStoppingTheListing()
    {
        IKeyValueStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        var layout = ShareLayout.For(shareId);
        Unwrap(await store.PutAsync(shareId, Entry("GOOD", "fine"), Ct));
        await PlantAsync(store, layout.Kv(Key("BROKEN")), Encoding.UTF8.GetBytes("{ \"value\": \"s3cr3t-in-a-broken-doc"));
        await PlantAsync(store, layout.Kv(Key("OTHER")), Encoding.UTF8.GetBytes(
            """{"format":1,"key":"GOOD","updatedUtc":"2026-12-06T05:31:44.902Z","updatedBy":"x","value":"s3cr3t-under-the-wrong-name"}"""));
        await PlantAsync(store, layout.KvPrefix + "not a key.json", Encoding.UTF8.GetBytes("stray"));

        List<Result<KvKeyInfo>> listed = await ListAsync(store, shareId);

        listed.Where(item => item.IsSuccess).Select(item => item.Value.Key.Value).ShouldBe(["BROKEN", "GOOD", "OTHER"]);
        Error stray = listed.Single(item => item.IsFailure).Error;
        stray.Code.ShouldBe("Kv.Malformed");
        stray.Description.ShouldContain("not a key.json");
        foreach (string key in new[] { "BROKEN", "OTHER" })
        {
            Error error = (await store.GetAsync(shareId, Key(key), Ct)).Error;
            error.Code.ShouldBe("Kv.Malformed");
            error.Description.ShouldNotContain("s3cr3t");
        }
    }

    [Fact]
    public async Task TheKvPrefix_Should_SeeNeither_OtherPrefixes_NorOtherShares()
    {
        IKeyValueStore store = await CreateStoreAsync();
        var shareId = ShareId.New();
        var other = ShareId.New();
        Unwrap(await store.PutAsync(shareId, Entry("MINE", "1"), Ct));
        Unwrap(await store.PutAsync(other, Entry("THEIRS", "2"), Ct));
        var layout = ShareLayout.For(shareId);
        await PlantAsync(store, layout.NotesPrefix + "20261206-052901123Z-a1b2c3d4.json", Encoding.UTF8.GetBytes("{}"));
        await PlantAsync(store, layout.ObjectsPrefix + "ab/" + new string('a', 64), Encoding.UTF8.GetBytes("object"));
        await PlantAsync(store, layout.Publications, Encoding.UTF8.GetBytes("{}"));

        (await ListAsync(store, shareId)).Select(item => item.Value.Key.Value).ShouldBe(["MINE"]);
        (await ListAsync(store, other)).Select(item => item.Value.Key.Value).ShouldBe(["THEIRS"]);
        Unwrap(await store.GetAsync(shareId, Key("THEIRS"), Ct)).ShouldBeNull();
    }

    protected static void ShouldMatch(KvEntry? actual, KvEntry expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        actual.ShouldNotBeNull();
        actual.Key.ShouldBe(expected.Key);
        actual.Value.ShouldBe(expected.Value);
        actual.UpdatedUtc.ShouldBe(expected.UpdatedUtc);
        actual.UpdatedBy.ShouldBe(expected.UpdatedBy);
    }

    protected static async Task<List<Result<KvKeyInfo>>> ListAsync(IKeyValueStore store, ShareId shareId)
    {
        ArgumentNullException.ThrowIfNull(store);
        List<Result<KvKeyInfo>> listed = [];
        await foreach (Result<KvKeyInfo> item in store.ListAsync(shareId, Ct))
        {
            listed.Add(item);
        }

        return listed;
    }

    protected static T Unwrap<T>(Result<T> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? $"{result.Error.Code}: {result.Error.Description}" : null);
        return result.Value;
    }

    protected static void Unwrap(Result result)
    {
        ArgumentNullException.ThrowIfNull(result);
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? $"{result.Error.Code}: {result.Error.Description}" : null);
    }
}
