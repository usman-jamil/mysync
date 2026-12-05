using MySync.Application.Shares.Init;
using MySync.Application.Sync.Push;
using MySync.Application.UnitTests.TestSupport;
using MySync.Domain.Content;
using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using MySync.Domain.Shares;
using MySync.Domain.Sync.Push;
using Shouldly;
using Xunit;

namespace MySync.Application.UnitTests.Sync;

/// <summary>
/// Compression and <c>mysync push</c> (CLAUDE.md §6, §10b): a share <c>--create</c> makes starts with
/// compression on (the default for new shares) unless <c>--no-compress</c>; for a share that exists the
/// asked-for setting changes nothing, and asking for the other one than the share's says so.
/// </summary>
public class PushCompressTests
{
    private const string Target = "web01/20261116-090000Z";
    private const string TurnOn = "Compression is a setting of the share. Turn it on with: mysync compression on --share logs";
    private const string TurnOff = "Compression is a setting of the share. Turn it off with: mysync compression off --share logs";

    // Compressible and over the policy's 512-byte floor, so a compressed share stores it gzip.
    private static readonly string Log = string.Concat(Enumerable.Repeat("GET /index.html 200 0.003s\n", 100));

    private static ShareReference Logs => ShareReference.Parse("logs").Value;

    private static Machine Server(SyncWorld world, string name = "svc@web01")
    {
        Machine server = world.Machine(name);
        server.Sources.WriteFile("/srv/app/access.log", Log).WriteFile("/srv/app/small.txt", "tiny");
        server.PushRecords.PadTo = 2000;
        return server;
    }

    private static async Task<ShareId> CreateShareAsync(SyncWorld world, CompressionSetting compression)
    {
        Machine laptop = world.Machine("usman@DEV-LAPTOP");
        laptop.Folder.WriteFile("docs/readme.md", "hello");
        return (await laptop.CreateAsync(new InitShareCommand(ShareName.Create("logs").Value, compression))).ShouldSucceed().ShareId;
    }

    private static string? EncodingOf(SyncWorld world, ShareId shareId, Manifest head, string path) =>
        world.Store.ContentEncodingOf(shareId, ((FileEntry)head.Entries[SharePath.Create(path).Value]).Sha256);

    [Fact]
    public async Task Create_Should_StartTheShareCompressed_ByDefault_AndCompressThisPushsUploads_RecordIncluded()
    {
        SyncWorld world = new();
        Machine server = Server(world);

        PushReport report = (await server.PushAsync(new PushCommand(Logs, [], Create: true))).ShouldSucceed();

        report.Created.ShouldBeTrue();
        report.Compression.ShouldBe(CompressionSetting.Gzip);
        report.Warnings.ShouldBeEmpty();
        report.Uploaded.Compressed.ShouldBeTrue();

        Manifest head = await world.HeadAsync(report.ShareId!);
        head.Compression.ShouldBe(CompressionSetting.Gzip);
        head.FormatVersion.ShouldBe(Manifest.CompressionFormatVersion);
        world.Store.BlobNames.ShouldContain($"shares/{report.ShareId}/manifests/0000000001.json");
        Manifest first = (await world.Store.ListManifestHistoryAsync(report.ShareId!, SyncWorld.Ct).FirstAsync(SyncWorld.Ct)).Value;
        first.Revision.Value.ShouldBe(1);
        first.FormatVersion.ShouldBe(Manifest.CompressionFormatVersion); // compressed from the very first manifest
        first.Compression.ShouldBe(CompressionSetting.Gzip);

        EncodingOf(world, report.ShareId!, head, $"{Target}/access.log").ShouldBe("gzip");
        EncodingOf(world, report.ShareId!, head, $"{Target}/{PushRecord.FileName}").ShouldBe("gzip");
        EncodingOf(world, report.ShareId!, head, $"{Target}/small.txt").ShouldBeNull(); // the policy keeps tiny files raw
    }

    [Fact]
    public async Task CreateWithNoCompress_Should_StayUncompressed_InFormatOne()
    {
        SyncWorld world = new();
        Machine server = Server(world);

        PushReport report = (await server.PushAsync(new PushCommand(Logs, [], Create: true, Compression: CompressionSetting.None))).ShouldSucceed();

        report.Compression.ShouldBe(CompressionSetting.None);
        report.Warnings.ShouldBeEmpty();
        Manifest head = await world.HeadAsync(report.ShareId!);
        head.FormatVersion.ShouldBe(Manifest.CurrentFormatVersion);
        head.Compression.ShouldBe(CompressionSetting.None);
        EncodingOf(world, report.ShareId!, head, $"{Target}/access.log").ShouldBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompressForAnExistingShareWithCompressionOff_Should_WarnToTurnItOn_AndStoreRaw(bool create)
    {
        SyncWorld world = new();
        ShareId shareId = await CreateShareAsync(world, CompressionSetting.None);
        Machine server = Server(world);

        PushReport report = (await server.PushAsync(new PushCommand(Logs, [], Create: create, Compression: CompressionSetting.Gzip))).ShouldSucceed();

        report.Created.ShouldBeFalse();
        report.Compression.ShouldBe(CompressionSetting.None);
        report.Warnings.ShouldBe([TurnOn]);
        Manifest head = await world.HeadAsync(shareId);
        head.Compression.ShouldBe(CompressionSetting.None);
        head.FormatVersion.ShouldBe(Manifest.CurrentFormatVersion);
        EncodingOf(world, shareId, head, $"{Target}/access.log").ShouldBeNull();
        EncodingOf(world, shareId, head, $"{Target}/{PushRecord.FileName}").ShouldBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NoCompressForAnExistingShareWithCompressionOn_Should_WarnToTurnItOff_AndStoreGzip(bool create)
    {
        SyncWorld world = new();
        ShareId shareId = await CreateShareAsync(world, CompressionSetting.Gzip);
        Machine server = Server(world);

        PushReport report = (await server.PushAsync(new PushCommand(Logs, [], Create: create, Compression: CompressionSetting.None))).ShouldSucceed();

        report.Created.ShouldBeFalse();
        report.Compression.ShouldBe(CompressionSetting.Gzip);
        report.Warnings.ShouldBe([TurnOff]);
        Manifest head = await world.HeadAsync(shareId);
        head.Compression.ShouldBe(CompressionSetting.Gzip);
        EncodingOf(world, shareId, head, $"{Target}/access.log").ShouldBe("gzip");
    }

    [Theory]
    [InlineData(CompressionSetting.Gzip, CompressionSetting.Gzip, "gzip")]
    [InlineData(CompressionSetting.Gzip, null, "gzip")]
    [InlineData(CompressionSetting.None, CompressionSetting.None, null)]
    [InlineData(CompressionSetting.None, null, null)] // no option: an existing share's setting, silently
    public async Task APushIntoAnExistingShare_Should_FollowItsSetting_WithNoWarning_WhenNothingElseWasAskedFor(
        CompressionSetting share, CompressionSetting? asked, string? encoding)
    {
        SyncWorld world = new();
        ShareId shareId = await CreateShareAsync(world, share);
        Machine server = Server(world);

        PushReport report = (await server.PushAsync(new PushCommand(Logs, [], Create: true, Compression: asked))).ShouldSucceed();

        report.Created.ShouldBeFalse();
        report.Compression.ShouldBe(share);
        report.Warnings.ShouldBeEmpty();
        Manifest head = await world.HeadAsync(shareId);
        EncodingOf(world, shareId, head, $"{Target}/access.log").ShouldBe(encoding);
    }

    [Theory]
    [InlineData(CompressionSetting.None, null, null)] // the winner opted out: the loser follows it, no warning
    [InlineData(CompressionSetting.None, CompressionSetting.Gzip, TurnOn)]
    [InlineData(null, CompressionSetting.None, TurnOff)] // the winner took the default
    [InlineData(null, null, null)]
    public async Task LosingTheCreateRace_Should_PushWithTheWinnersSetting(CompressionSetting? winner, CompressionSetting? loser, string? warning)
    {
        SyncWorld world = new();
        Machine server = Server(world);
        Machine other = Server(world, "svc@web02");
        world.Aliases.BeforeCreate = async _ =>
        {
            world.Aliases.BeforeCreate = null;
            (await other.PushAsync(new PushCommand(Logs, [], Create: true, Compression: winner))).ShouldSucceed();
        };

        PushReport report = (await server.PushAsync(new PushCommand(Logs, [], Create: true, Compression: loser))).ShouldSucceed();

        CompressionSetting winners = winner ?? CompressionSetting.Gzip;
        report.Created.ShouldBeFalse();
        report.Compression.ShouldBe(winners);
        report.Warnings.ShouldBe(warning is null ? [] : [warning]);
        Manifest head = await world.HeadAsync(report.ShareId!);
        head.Revision.Value.ShouldBe(3);
        head.Compression.ShouldBe(winners);
        EncodingOf(world, report.ShareId!, head, $"{Target}/access.log").ShouldBe(winners == CompressionSetting.Gzip ? "gzip" : null);
    }

    [Theory]
    [InlineData(null, CompressionSetting.Gzip)]
    [InlineData(CompressionSetting.None, CompressionSetting.None)]
    public async Task DryRunOfCreate_Should_ReportTheNewSharesSetting_AndCreateNothing(CompressionSetting? asked, CompressionSetting reported)
    {
        SyncWorld world = new();
        Machine server = Server(world);

        PushReport report = (await server.PushAsync(new PushCommand(Logs, [], Create: true, DryRun: true, Compression: asked))).ShouldSucceed();

        report.DryRun.ShouldBeTrue();
        report.Created.ShouldBeTrue();
        report.Compression.ShouldBe(reported);
        report.Warnings.ShouldBeEmpty();
        (await world.Aliases.GetAsync(ShareName.Create("logs").Value, SyncWorld.Ct)).Value.ShouldBeNull();
        world.Store.ObjectUploads.ShouldBe(0);
    }

    [Fact]
    public async Task DryRunIntoAnExistingUncompressedShare_Should_Warn()
    {
        SyncWorld world = new();
        await CreateShareAsync(world, CompressionSetting.None);
        Machine server = Server(world);
        int uploads = world.Store.ObjectUploads;

        PushReport report = (await server.PushAsync(new PushCommand(Logs, [], Create: true, DryRun: true, Compression: CompressionSetting.Gzip))).ShouldSucceed();

        report.Created.ShouldBeFalse();
        report.Compression.ShouldBe(CompressionSetting.None);
        report.Warnings.ShouldBe([TurnOn]);
        world.Store.ObjectUploads.ShouldBe(uploads);
    }
}
