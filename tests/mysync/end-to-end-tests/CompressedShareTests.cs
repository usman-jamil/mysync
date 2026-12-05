using System.Security.Cryptography;
using System.Text;
using MySync.Application.Shares.Init;
using MySync.Application.Sync.Run;
using MySync.Domain.Content;
using MySync.Domain.Manifests;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using MySync.Domain.Sync;
using MySync.Testing;
using Shouldly;
using Xunit;
using static MySync.EndToEndTests.Machine;

namespace MySync.EndToEndTests;

public sealed class AzureCompressedShareTests(StorageFixture storage) : CompressedShareTests(storage.Azure);

public sealed class S3CompressedShareTests(StorageFixture storage) : CompressedShareTests(storage.S3);

/// <summary>
/// A compressed share (the default for a new one) on real storage with the full DI graph (CLAUDE.md §6, §9): text stored gzip
/// (Content-Encoding: gzip on the object, round-tripping), an already-compressed file raw, both
/// machines always byte-identical, through edits, a conflict and its resolution, and compression
/// turned off again.
/// </summary>
public abstract class CompressedShareTests : IDisposable
{
    private readonly Backend _backend;
    private readonly Machine _a;
    private readonly Machine _b;
    private readonly string _place;

    protected CompressedShareTests(Backend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _place = backend.NewPlace();
        _a = new Machine(backend, _place);
        _b = new Machine(backend, _place);
    }

    [Fact]
    public async Task ACompressedShare_Should_StayByteIdentical_OnBothMachines_ThroughEditsConflictsAndTurningItOff()
    {
        byte[] log = BigLog(40 * 1024 * 1024); // ~2x compressible: the gzip upload spans several 4 MiB Azure blocks, and S3 parts of 16 MiB
        byte[] zip = RandomBytes(300_000);
        _a.Folder.WriteFile("logs/app.log", log).WriteFile("dist/bundle.zip", zip).WriteFile("notes.md", "# notes\n" + new string('n', 2000));

        CreatedShare created = Ok(await _a.CreateNamedAsync("e2e-" + Guid.NewGuid().ToString("N")[..12])); // compressed: the default
        ShareId shareId = created.ShareId;
        created.Compression.ShouldBe(CompressionSetting.Gzip);
        created.Uploaded.StoredBytes.ShouldBeLessThan(created.Uploaded.Bytes);

        StoredProperties logBlob = await PropertiesAsync(shareId, log);
        logBlob.ContentEncoding.ShouldBe("gzip");
        logBlob.Length.ShouldBeGreaterThan(4L * 1024 * 1024);
        logBlob.Length.ShouldBeLessThan(log.LongLength);
        logBlob.Size.ShouldBe(log.LongLength.ToString(System.Globalization.CultureInfo.InvariantCulture));
        (await PropertiesAsync(shareId, zip)).ContentEncoding.ShouldBeNull();

        Ok(await _b.CloneAsync(shareId));
        ShouldBeIdentical();

        // Both directions.
        byte[] longer = [.. log, .. Encoding.UTF8.GetBytes("appended on b\n")];
        _b.Folder.WriteFile("logs/app.log", longer);
        Ok(await _b.SyncAsync()).Uploaded.Compressed.ShouldBeTrue();
        Ok(await _a.SyncAsync());
        ShouldBeIdentical();
        _a.Folder.WriteFile("notes.md", "# notes from a\n" + new string('a', 3000));
        Ok(await _a.SyncAsync());
        Ok(await _b.SyncAsync());
        ShouldBeIdentical();

        // A conflict, decided for the share's version.
        _a.Folder.WriteFile("notes.md", "# a's version\n" + new string('x', 3000));
        Ok(await _a.SyncAsync());
        _b.Folder.WriteFile("notes.md", "# b's version\n" + new string('y', 3000));
        Ok(await _b.SyncAsync()).Conflicts.Single().Kind.ShouldBe(ConflictKind.ModifyModify);
        Ok(await _b.ResolveAsync("remote", "notes.md")).Resolved.Length.ShouldBe(1);
        ShouldBeIdentical();

        // Off again: new uploads raw, what was stored compressed stays so and still reads.
        Ok(await _a.SetCompressionAsync(on: false)).FormatVersion.ShouldBe(Manifest.CompressionFormatVersion);
        byte[] later = BigLog(200_000);
        _a.Folder.WriteFile("logs/later.log", later);
        Ok(await _a.SyncAsync()).Uploaded.Compressed.ShouldBeFalse();
        Ok(await _b.SyncAsync());
        ShouldBeIdentical();
        (await PropertiesAsync(shareId, later)).ContentEncoding.ShouldBeNull();
        (await PropertiesAsync(shareId, longer)).ContentEncoding.ShouldBe("gzip");

        using Machine c = new(_backend, _place);
        Ok(await c.CloneAsync(shareId));
        c.Folder.Files().ShouldBe(_a.Folder.Files());
    }

    [Fact]
    public async Task TheQuickStart_WithNoCompressionOption_Should_StoreCompressibleFilesGzip_AndTheRestRaw()
    {
        byte[] text = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 400).Select(i => $"line {i} of the readme\n")));
        byte[] png = [0x89, .. "PNG\r\n"u8, .. Encoding.UTF8.GetBytes(new string('p', 4000))]; // compressible bytes, but a .png: stored as is
        byte[] small = Encoding.UTF8.GetBytes(new string('s', 400)); // under the policy's 512-byte floor
        _a.Folder.WriteFile("docs/readme.md", text).WriteFile("img/logo.png", png).WriteFile("small.txt", small);

        ShareId shareId = await _a.CreateAsync(); // init with no compression option, then sync

        (await HeadAsync(shareId)).ShouldSatisfyAllConditions(
            head => head.Compression.ShouldBe(CompressionSetting.Gzip),
            head => head.FormatVersion.ShouldBe(Manifest.CompressionFormatVersion));
        (await PropertiesAsync(shareId, text)).ContentEncoding.ShouldBe("gzip");
        (await PropertiesAsync(shareId, png)).ContentEncoding.ShouldBeNull();
        (await PropertiesAsync(shareId, small)).ContentEncoding.ShouldBeNull();

        Ok(await _b.CloneAsync(shareId));
        ShouldBeIdentical();
    }

    [Fact]
    public async Task AShareMadeWithNoCompress_Should_SyncBetweenTwoMachines_AndStayFormatOne()
    {
        byte[] log = BigLog(200_000);
        _a.Folder.WriteFile("logs/app.log", log);

        ShareId shareId = Ok(await _a.CreateUncompressedAsync()).ShareId;
        Ok(await _b.CloneAsync(shareId));
        byte[] longer = [.. log, .. Encoding.UTF8.GetBytes("appended on b\n")];
        _b.Folder.WriteFile("logs/app.log", longer);
        Ok(await _b.SyncAsync()).Uploaded.Compressed.ShouldBeFalse();
        Ok(await _a.SyncAsync());
        ShouldBeIdentical();

        (await HeadAsync(shareId)).ShouldSatisfyAllConditions(
            head => head.Compression.ShouldBe(CompressionSetting.None),
            head => head.FormatVersion.ShouldBe(Manifest.CurrentFormatVersion));
        (await PropertiesAsync(shareId, log)).ContentEncoding.ShouldBeNull();
        (await PropertiesAsync(shareId, longer)).ContentEncoding.ShouldBeNull();
    }

    private Task<Manifest> HeadAsync(ShareId shareId) =>
        _a.WithStoreAsync(async store => (await store.GetManifestAsync(shareId, TestContext.Current.CancellationToken)).Value!.Manifest);

    private void ShouldBeIdentical()
    {
        IReadOnlyDictionary<string, string> a = _a.Folder.Files();
        a.ShouldBe(_b.Folder.Files());
        foreach (string path in a.Keys)
        {
            SHA256.HashData(File.ReadAllBytes(_b.Folder.Combine(path))).ShouldBe(SHA256.HashData(File.ReadAllBytes(_a.Folder.Combine(path))), path);
        }
    }

    private Task<StoredProperties> PropertiesAsync(ShareId shareId, byte[] content) =>
        _backend.PropertiesAsync(_place, ShareLayout.For(shareId).ObjectBlob(ManifestBuilder.HashOf(content)));

    /// <summary>Log lines with a random hex id each: compresses to about half, not to nothing.</summary>
    private static byte[] BigLog(int length)
    {
        StringBuilder text = new(length + 128);
        byte[] id = new byte[16];
        int line = 0;
        while (text.Length < length)
        {
            RandomNumberGenerator.Fill(id);
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"2026-11-22T10:{line % 60:D2}:00Z INFO request {Convert.ToHexString(id)} served\n");
            line++;
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static byte[] RandomBytes(int length)
    {
        byte[] bytes = new byte[length];
        RandomNumberGenerator.Fill(bytes);
        return bytes;
    }

    public void Dispose()
    {
        _a.Dispose();
        _b.Dispose();
        GC.SuppressFinalize(this);
    }
}
