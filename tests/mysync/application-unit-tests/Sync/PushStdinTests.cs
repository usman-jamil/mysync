using System.Security.Cryptography;
using System.Text;
using MySync.Application.Shares.Init;
using MySync.Application.Sync.Push;
using MySync.Application.Sync.Run;
using MySync.Application.UnitTests.TestSupport;
using MySync.Domain.Content;
using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using MySync.Domain.Sync;
using MySync.Domain.Sync.Push;
using Shouldly;
using SharedKernel;
using Xunit;

namespace MySync.Application.UnitTests.Sync;

/// <summary>
/// <c>mysync push --stdin &lt;name&gt;</c> (CLAUDE.md §10b): standard input, read to its end and spooled,
/// pushed as one file in this push's folder, byte for byte. With no paths nothing else is pushed.
/// </summary>
public class PushStdinTests
{
    private const string Target = "web01/20261116-090000Z";

    // Compressible and over the policy's 512-byte floor.
    private static readonly string Log = string.Concat(Enumerable.Repeat("Dec 08 08:47:00 web01 app[812]: request served\n", 40));

    private static ShareReference Logs => ShareReference.Parse("logs").Value;

    private static async Task<(SyncWorld World, Machine Server, ShareId ShareId)> Setup(CompressionSetting? compression = null)
    {
        SyncWorld world = new();
        Machine laptop = world.Machine("usman@DEV-LAPTOP");
        laptop.Folder.WriteFile("docs/readme.md", "hello");
        ShareId shareId = (await laptop.CreateAsync(new InitShareCommand(ShareName.Create("logs").Value, compression))).ShouldSucceed().ShareId;

        Machine server = world.Machine("svc@web01");
        server.Sources
            .WriteFile("/srv/app/a.log", "a1\n")
            .WriteFile("/srv/app/sub/b.log", "b1\n");
        return (world, server, shareId);
    }

    private static PushCommand Piped(byte[] input, string name = "run.log", params string[] paths) =>
        new(Logs, paths) { StdinName = name, StandardInput = new MemoryStream(input) };

    private static PushCommand Piped(string input, string name = "run.log", params string[] paths) =>
        Piped(Encoding.UTF8.GetBytes(input), name, paths);

    private static IEnumerable<string> Pushed(Manifest head, string folder = Target) =>
        head.Entries.Keys.Select(path => path.Value)
            .Where(path => path.StartsWith(folder + "/", StringComparison.Ordinal))
            .Select(path => path[(folder.Length + 1)..])
            .Where(path => path != PushRecord.FileName);

    // ReadObject decodes a gzip object.
    private static byte[] Bytes(SyncWorld world, ShareId shareId, Manifest head, string path) =>
        world.Store.ReadObject(shareId, ((FileEntry)head.Entries[SharePath.Create(path).Value]).Sha256);

    [Fact]
    public async Task OnlyStdin_Should_PushThatOneFile_AndNotTheCurrentFolder()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();

        PushReport report = (await server.PushAsync(Piped(Log))).ShouldSucceed();

        Manifest head = await world.HeadAsync(shareId);
        Pushed(head).ShouldBe(["run.log"]);
        Bytes(world, shareId, head, $"{Target}/run.log").ShouldBe(Encoding.UTF8.GetBytes(Log));
        report.Files.ShouldBe(1);
        report.Stdin.ShouldBe(new PushStdinReport("run.log", Encoding.UTF8.GetByteCount(Log)));
        report.Skipped.ShouldBeEmpty();
        report.Warnings.ShouldBeEmpty();
        server.Sources.TotalOpens.ShouldBe(0); // the current folder (/srv/app) was never read
        report.HandOff!.PullCommand.ShouldBe($"mysync pull logs {Target}");
    }

    [Fact]
    public async Task StdinWithPaths_Should_GoIntoOneFolder_InOneRevision()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();
        long before = (await world.HeadAsync(shareId)).Revision.Value;

        PushReport report = (await server.PushAsync(Piped(Log, "run.log", "/srv/app/a.log", "/srv/app/sub"))).ShouldSucceed();

        Manifest head = await world.HeadAsync(shareId);
        Pushed(head).ShouldBe(["a.log", "run.log", "sub/b.log"]);
        head.Revision.Value.ShouldBe(before + 1);
        report.Files.ShouldBe(3);
    }

    [Fact]
    public async Task ANameWithASubFolder_Should_LandInThatFolder()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();

        (await server.PushAsync(Piped(Log, "out/run.log"))).ShouldSucceed();

        Pushed(await world.HeadAsync(shareId)).ShouldBe(["out/run.log"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("../run.log")]
    [InlineData("out/../run.log")]
    [InlineData("/var/log/run.log")]
    [InlineData("C:/run.log")]
    [InlineData("_mysync-push.json")]
    [InlineData(".mysynctool")]
    [InlineData("out/.mysynctool.lock")]
    [InlineData("out/.DS_Store")]
    public async Task AnInvalidName_Should_BeRefused_BeforeStandardInputIsRead(string name)
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();
        long before = (await world.HeadAsync(shareId)).Revision.Value;

        Error error = (await server.PushAsync(Piped(Log, name))).ShouldFail();

        error.ShouldBeOfType<ValidationError>().Errors.ShouldHaveSingleItem().Code.ShouldBe("Push.InvalidStdinName");
        server.InputSpool.Spooled.ShouldBe(0);
        (await world.HeadAsync(shareId)).Revision.Value.ShouldBe(before);
    }

    [Theory]
    [InlineData("a.log", "/srv/app/a.log")] // the same name
    [InlineData("a.log/run.log", "/srv/app/a.log")] // inside a pushed file
    [InlineData("sub", "/srv/app/sub")] // a pushed folder where the file would go
    [InlineData("sub/b.log", "/srv/app/sub")] // a file the folder brings
    public async Task ACollisionWithAPushedPath_Should_StopBeforeAnythingIsUploaded(string name, string path)
    {
        (SyncWorld world, Machine server, _) = await Setup();
        int uploads = world.Store.ObjectUploads;

        Error error = (await server.PushAsync(Piped(Log, name, path))).ShouldFail();

        error.Code.ShouldBe("Push.StdinCollision");
        error.Description.ShouldContain($"--stdin {name}");
        server.InputSpool.Spooled.ShouldBe(0);
        world.Store.ObjectUploads.ShouldBe(uploads);
    }

    [Fact]
    public async Task TheBytes_Should_BeStoredExactlyAsTheyArrive()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();
        byte[] input = [0xFF, 0xFE, 0x00, (byte)'a', (byte)'\r', (byte)'\n', 0xC3, 0x28, (byte)' ', (byte)'\t', (byte)'z']; // not UTF-8, CRLF, NUL, no final newline

        (await server.PushAsync(Piped(input, "raw.bin"))).ShouldSucceed();

        Bytes(world, shareId, await world.HeadAsync(shareId), $"{Target}/raw.bin").ShouldBe(input);
    }

    [Fact]
    public async Task ALargeStream_Should_RoundTripByteForByte_ReadInChunks()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();
        byte[] input = RandomNumberGenerator.GetBytes(8 * 1024 * 1024);

        PushReport report = (await server.PushAsync(Piped(input, "big.bin"))).ShouldSucceed();

        report.Bytes.ShouldBe(input.LongLength);
        Bytes(world, shareId, await world.HeadAsync(shareId), $"{Target}/big.bin").ShouldBe(input);
        server.InputSpool.LargestRead.ShouldBeLessThanOrEqualTo(128 * 1024);
    }

    [Fact]
    public async Task EmptyInput_Should_PushAnEmptyFile_WithAWarning()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();

        PushReport report = (await server.PushAsync(Piped([], "out.txt"))).ShouldSucceed();

        var file = (FileEntry)(await world.HeadAsync(shareId)).Entries[SharePath.Create($"{Target}/out.txt").Value];
        file.Size.ShouldBe(0);
        report.Warnings.ShouldBe(["Standard input was empty: pushed an empty out.txt."]);
        report.Stdin!.Bytes.ShouldBe(0);
        PushCommands_ExitCode(report).ShouldBe(0); // a warning, not a skip
    }

    [Fact]
    public async Task ContentTheShareAlreadyHolds_Should_NotBeUploadedAgain()
    {
        (SyncWorld world, Machine server, _) = await Setup();
        (await server.PushAsync(Piped(Log))).ShouldSucceed();
        world.Clock.Advance(TimeSpan.FromMinutes(5));

        PushReport again = (await server.PushAsync(Piped(Log))).ShouldSucceed();

        again.Uploaded.Files.ShouldBe(0);
        again.AlreadyStored.Files.ShouldBe(1);
    }

    [Fact]
    public async Task InACompressedShare_Should_StoreACompressibleStreamGzip_AndRandomBytesRaw()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup(CompressionSetting.Gzip);
        (await server.PushAsync(Piped(Log, "text.log"))).ShouldSucceed();
        world.Clock.Advance(TimeSpan.FromMinutes(5));
        (await server.PushAsync(Piped(RandomNumberGenerator.GetBytes(4096), "noise.bin"))).ShouldSucceed();

        Manifest head = await world.HeadAsync(shareId);
        string Encoding(string path) => world.Store.ContentEncodingOf(shareId, ((FileEntry)head.Entries[SharePath.Create(path).Value]).Sha256) ?? "identity";
        Encoding($"{Target}/text.log").ShouldBe("gzip");
        Encoding("web01/20261116-090500Z/noise.bin").ShouldBe("identity");
    }

    [Fact]
    public async Task Filters_Should_NotApplyToStandardInput()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();

        PushReport report = (await server.PushAsync(Piped(Log, "run.log", "/srv/app") with { Include = ["*.nothing"], MaxSize = "1B" })).ShouldSucceed();

        Pushed(await world.HeadAsync(shareId)).ShouldBe(["run.log"]);
        report.NothingToPush.ShouldBeFalse();
        report.FilteredOut.Total.ShouldBe(2);
    }

    [Fact]
    public async Task Create_Should_MakeTheShare_AndHandOffPullAndDelete()
    {
        SyncWorld world = new();
        Machine server = world.Machine("svc@web01");

        PushReport report = (await server.PushAsync(Piped(Log) with { Create = true })).ShouldSucceed();

        report.Created.ShouldBeTrue();
        Pushed(await world.HeadAsync(report.ShareId!)).ShouldBe(["run.log"]);
        report.HandOff!.PullCommand.ShouldBe("mysync pull logs");
        report.HandOff.DeleteCommand.ShouldBe("mysync delete logs --yes");
    }

    [Fact]
    public async Task HostAndNoInfo_Should_ApplyAsToAnyPush()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();

        PushReport report = (await server.PushAsync(Piped(Log) with { Host = "db01", WriteInfo = false })).ShouldSucceed();

        report.Target.ShouldBe("db01/20261116-090000Z");
        (await world.HeadAsync(shareId)).Entries.Keys.Select(path => path.Value).Where(path => path.StartsWith("db01/", StringComparison.Ordinal))
            .ShouldBe(["db01/20261116-090000Z/run.log"]);
        server.PushRecords.Records.ShouldBeEmpty();
    }

    [Fact]
    public async Task ACommitRetry_Should_KeepTheSpooledInput_AndReadStandardInputOnce()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();
        bool fired = false;
        world.Store.BeforeReplaceManifest = async id =>
        {
            if (!fired)
            {
                fired = true;
                await world.CommitElsewhereAsync(id);
            }
        };

        PushReport report = (await server.PushAsync(Piped(Log))).ShouldSucceed();

        report.CommitAttempts.ShouldBe(2);
        server.InputSpool.Spooled.ShouldBe(1);
        Bytes(world, shareId, await world.HeadAsync(shareId), $"{report.Target}/run.log").ShouldBe(Encoding.UTF8.GetBytes(Log));
    }

    [Fact]
    public async Task ADryRun_Should_ReadStandardInputToItsEnd_AndStoreNothing()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();
        long before = (await world.HeadAsync(shareId)).Revision.Value;
        int uploads = world.Store.ObjectUploads;
        MemoryStream input = new(Encoding.UTF8.GetBytes(Log));

        PushReport report = (await server.PushAsync(new PushCommand(Logs, [], DryRun: true) { StdinName = "run.log", StandardInput = input })).ShouldSucceed();

        input.Position.ShouldBe(input.Length);
        report.DryRun.ShouldBeTrue();
        report.Stdin.ShouldBe(new PushStdinReport("run.log", input.Length));
        report.Planned.ShouldBe(["run.log"]);
        world.Store.ObjectUploads.ShouldBe(uploads);
        (await world.HeadAsync(shareId)).Revision.Value.ShouldBe(before);
        server.InputSpool.Held.ShouldBe(0);
    }

    [Fact]
    public async Task ThePushRecord_Should_ListStandardInputAmongTheSources()
    {
        (_, Machine server, _) = await Setup();

        (await server.PushAsync(Piped(Log, "run.log", "/srv/app/a.log"))).ShouldSucceed();

        PushRecord record = server.PushRecords.Records[^1];
        record.Sources.ShouldBe(["/srv/app/a.log", PushStdin.SourceLabel]);
        record.Stdin.ShouldBe(new PushRecordStdin("run.log", Encoding.UTF8.GetByteCount(Log)));
        record.Files.ShouldBe(2);
    }

    [Fact]
    public async Task TheSpooledInput_Should_BeReleased_AfterASuccess()
    {
        (_, Machine server, _) = await Setup();

        (await server.PushAsync(Piped(Log))).ShouldSucceed();

        server.InputSpool.Spooled.ShouldBe(1);
        server.InputSpool.Held.ShouldBe(0);
    }

    [Fact]
    public async Task TheSpooledInput_Should_BeReleased_AfterAFailedUpload_WhichIsASkip()
    {
        (SyncWorld world, Machine server, _) = await Setup();
        world.Store.BeforeUploadObject = _ => StorageErrors.Unreachable;

        PushReport report = (await server.PushAsync(Piped(Log))).ShouldSucceed();

        report.Skipped.ShouldHaveSingleItem().Path.ShouldBe("run.log");
        report.NothingToPush.ShouldBeTrue();
        server.InputSpool.Held.ShouldBe(0);
    }

    [Fact]
    public async Task TheSpooledInput_Should_BeReleased_WhenTheCommitFails()
    {
        (SyncWorld world, Machine server, _) = await Setup();
        world.Store.BeforeReplaceManifest = world.CommitElsewhereAsync;

        (await server.PushAsync(Piped(Log))).ShouldFail().Code.ShouldBe("Sync.CommitRetriesExhausted");

        server.InputSpool.Held.ShouldBe(0);
    }

    [Fact]
    public async Task TheSpooledInput_Should_BeReleased_WhenCancelled()
    {
        (SyncWorld world, Machine server, _) = await Setup();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(SyncWorld.Ct);
        world.Store.BeforeReplaceManifest = async _ =>
        {
            await cancel.CancelAsync();
            cancel.Token.ThrowIfCancellationRequested();
        };

        await Should.ThrowAsync<OperationCanceledException>(() => server.PushAsync(Piped(Log), cancel.Token));

        server.InputSpool.Spooled.ShouldBe(1);
        server.InputSpool.Held.ShouldBe(0);
    }

    [Fact]
    public async Task AFullDisk_Should_FailCleanly_WithNothingCommitted()
    {
        (SyncWorld world, Machine server, ShareId shareId) = await Setup();
        long before = (await world.HeadAsync(shareId)).Revision.Value;
        server.InputSpool.Failure = PushErrors.SpoolFailed("/tmp", "No space left on device");

        Error error = (await server.PushAsync(Piped(Log, "run.log", "/srv/app/a.log"))).ShouldFail();

        error.Code.ShouldBe("Push.SpoolFailed");
        error.Description.ShouldContain("/tmp");
        (await world.HeadAsync(shareId)).Revision.Value.ShouldBe(before);
        server.InputSpool.Held.ShouldBe(0);
    }

    [Fact]
    public async Task StdinWithoutAStream_Should_BeAValidationError()
    {
        (_, Machine server, _) = await Setup();

        Error error = (await server.PushAsync(new PushCommand(Logs, []) { StdinName = "run.log" })).ShouldFail();

        error.Type.ShouldBe(ErrorType.Validation);
    }

    private static int PushCommands_ExitCode(PushReport report) => report.Skipped.IsEmpty ? 0 : 9;
}
