using System.Security.Cryptography;
using MySync.Application.Abstractions.FileSystem;
using MySync.Domain.Content;
using MySync.Infrastructure.FileSystem;
using Shouldly;
using SharedKernel;
using Xunit;

namespace MySync.Infrastructure.UnitTests.FileSystem;

/// <summary>
/// <c>mysync push --stdin</c>'s spool (CLAUDE.md §10b): standard input copied to a private temp file,
/// hashed on the way and never held in memory, and gone again however the push ends.
/// </summary>
public sealed class TempFileInputSpoolTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("mysync-spool-tests-");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private TempFileInputSpool Spool() => new(() => _folder.FullName);

    private string[] SpoolFiles() => Directory.GetFiles(_folder.FullName, TempFileInputSpool.FilePrefix + "*" + TempFileInputSpool.FileSuffix);

    [Fact]
    public async Task Spool_Should_KeepTheBytesAndTheirHash_InAFileOnlyThisUserCanRead_UntilReleased()
    {
        byte[] input = [0xFF, 0x00, (byte)'\r', (byte)'\n', 0xC3, 0x28, (byte)'x'];

        ISpooledInput spooled = (await Spool().SpoolAsync(new MemoryStream(input), Ct)).Value;

        spooled.Size.ShouldBe(input.Length);
        spooled.Sha256.ShouldBe(ContentHash.FromBytes(SHA256.HashData(input)));
        string file = SpoolFiles().ShouldHaveSingleItem();
        if (!OperatingSystem.IsWindows())
        {
            File.GetUnixFileMode(file).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        for (int open = 0; open < 2; open++) // an upload may be retried
        {
            await using Stream again = (await spooled.OpenAsync(Ct)).Value;
            again.CanSeek.ShouldBeTrue();
            again.Length.ShouldBe(input.Length);
            using MemoryStream copy = new();
            await again.CopyToAsync(copy, Ct);
            copy.ToArray().ShouldBe(input);
        }

        await spooled.DisposeAsync();
        SpoolFiles().ShouldBeEmpty();
    }

    [Fact]
    public async Task EmptyInput_Should_GiveAnEmptyFile()
    {
        await using ISpooledInput spooled = (await Spool().SpoolAsync(Stream.Null, Ct)).Value;

        spooled.Size.ShouldBe(0);
        spooled.Sha256.ShouldBe(ContentHash.FromBytes(SHA256.HashData([])));
    }

    [Fact]
    public async Task ALargeStream_Should_BeReadInBoundedChunks_NeverWhole()
    {
        const long Size = 96L * 1024 * 1024;
        using GeneratedStream input = new(Size);

        await using ISpooledInput spooled = (await Spool().SpoolAsync(input, Ct)).Value;

        spooled.Size.ShouldBe(Size);
        spooled.Sha256.ShouldBe(input.Hash());
        input.LargestRead.ShouldBeLessThanOrEqualTo(128 * 1024);
        new FileInfo(SpoolFiles().ShouldHaveSingleItem()).Length.ShouldBe(Size);
    }

    [Fact]
    public async Task Cancellation_Should_LeaveNothingBehind()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using GeneratedStream input = new(64L * 1024 * 1024) { AfterBytes = (4L * 1024 * 1024, cancel.Cancel) };

        await Should.ThrowAsync<OperationCanceledException>(() => Spool().SpoolAsync(input, cancel.Token));

        SpoolFiles().ShouldBeEmpty();
    }

    [Fact]
    public async Task AnInputThatBreaks_Should_BeUnreadable_AndLeaveNothingBehind()
    {
        using BrokenStream broken = new();
        Result<ISpooledInput> spooled = await Spool().SpoolAsync(broken, Ct);

        spooled.IsFailure.ShouldBeTrue();
        spooled.Error.Code.ShouldBe("Local.Unreadable");
        spooled.Error.Description.ShouldContain("standard input");
        SpoolFiles().ShouldBeEmpty();
    }

    [Fact]
    public async Task ATempFolderThatIsMissing_Should_FailNamingIt()
    {
        string missing = Path.Combine(_folder.FullName, "gone");

        Result<ISpooledInput> spooled = await new TempFileInputSpool(() => missing).SpoolAsync(new MemoryStream([1, 2, 3]), Ct);

        spooled.Error.Code.ShouldBe("Push.SpoolFailed");
        spooled.Error.Description.ShouldContain(missing);
        spooled.Error.Description.ShouldContain("TMPDIR");
    }

    [Fact]
    public async Task ATempFolderThatCantBeWritten_Should_FailNamingIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "Unix permissions.");
        Assert.SkipWhen(Environment.UserName == "root", "root writes anywhere.");
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        File.SetUnixFileMode(_folder.FullName, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Result<ISpooledInput> spooled = await Spool().SpoolAsync(new MemoryStream([1, 2, 3]), Ct);

            spooled.Error.Code.ShouldBe("Push.SpoolFailed");
            spooled.Error.Description.ShouldContain(_folder.FullName);
        }
        finally
        {
            File.SetUnixFileMode(_folder.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task OldLeftovers_Should_BeRemoved_AndRecentOnesKept()
    {
        string old = Path.Combine(_folder.FullName, TempFileInputSpool.FilePrefix + "old" + TempFileInputSpool.FileSuffix);
        string recent = Path.Combine(_folder.FullName, TempFileInputSpool.FilePrefix + "recent" + TempFileInputSpool.FileSuffix);
        string other = Path.Combine(_folder.FullName, "someone-else.tmp");
        foreach (string path in new[] { old, recent, other })
        {
            await File.WriteAllTextAsync(path, "x", Ct);
        }

        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-8));
        File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddDays(-8));

        await using ISpooledInput spooled = (await Spool().SpoolAsync(new MemoryStream([1]), Ct)).Value;

        File.Exists(old).ShouldBeFalse();
        File.Exists(recent).ShouldBeTrue(); // maybe another push's, still running
        File.Exists(other).ShouldBeTrue(); // not ours
    }

    [Fact]
    public void TheProductionSpool_Should_UseTheSystemTempFolder()
    {
        DependencyInjection.AddInfrastructure(new Microsoft.Extensions.DependencyInjection.ServiceCollection())
            .ShouldContain(descriptor => descriptor.ServiceType == typeof(IInputSpool) && descriptor.ImplementationType == typeof(TempFileInputSpool));
    }

    public void Dispose() => _folder.Delete(recursive: true);

    /// <summary>Deterministic bytes made as they are read, hashed on the way, so nothing large is ever held to compare with.</summary>
    private sealed class GeneratedStream(long size) : Stream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _position;

        public int LargestRead { get; private set; }

        public (long Bytes, Action Then)? AfterBytes { get; init; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public ContentHash Hash() => ContentHash.FromBytes(_hash.GetHashAndReset());

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            LargestRead = Math.Max(LargestRead, buffer.Length);
            int n = (int)Math.Min(buffer.Length, size - _position);
            for (int i = 0; i < n; i++)
            {
                buffer[i] = (byte)((_position + i) * 31 % 251);
            }

            _hash.AppendData(buffer[..n]);
            _position += n;
            if (AfterBytes is { } after && _position >= after.Bytes)
            {
                after.Then();
            }

            return n;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _hash.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class BrokenStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => 0; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("Broken pipe");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException("Broken pipe");

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
