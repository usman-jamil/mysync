using System.Text;
using MySync.Cli.Commands;
using SharedKernel;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>The one reader of <c>notes add</c> and <c>kv set</c> input (CLAUDE.md §10e, §10f): sources, limits, encodings, trimming.</summary>
public sealed class TextInputTests
{
    private const int Limit = 16;
    private static readonly Error TooLong = Error.Validation("Test.TooLong", "too long");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<Result<string>> DecodeAsync(byte[] bytes, int limit = Limit) => TextInput.DecodeAsync(new MemoryStream(bytes), limit, TooLong, Ct);

    private static byte[] Bytes(params byte[] bytes) => bytes;

    [Fact]
    public async Task PlainUtf8_Should_BeReadAsItIs()
    {
        (await DecodeAsync(Encoding.UTF8.GetBytes("héllo\r\nwörld\n"), 64)).Value.ShouldBe("héllo\r\nwörld\n");
    }

    [Fact]
    public async Task AUtf8ByteOrderMark_Should_BeDropped()
    {
        (await DecodeAsync([0xEF, 0xBB, 0xBF, .. "abc"u8])).Value.ShouldBe("abc");
    }

    [Fact]
    public async Task Utf16_WithItsByteOrderMark_Should_BeDecoded_LittleAndBigEndian()
    {
        (await DecodeAsync([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("hé\r\n")])).Value.ShouldBe("hé\r\n");
        (await DecodeAsync([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("hé")])).Value.ShouldBe("hé");
    }

    [Fact]
    public async Task Utf16_Should_BeLimitedByItsUtf8Size()
    {
        (await DecodeAsync([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(new string('a', Limit))])).IsSuccess.ShouldBeTrue();
        (await DecodeAsync([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(new string('a', Limit + 1))])).Error.ShouldBe(TooLong);
    }

    [Fact]
    public async Task ExactlyTheLimit_Should_Pass_AndOneByteMore_Should_BeTooLong()
    {
        (await DecodeAsync(Encoding.UTF8.GetBytes(new string('x', Limit)))).Value.Length.ShouldBe(Limit);
        (await DecodeAsync(Encoding.UTF8.GetBytes(new string('x', Limit + 1)))).Error.ShouldBe(TooLong);
    }

    [Fact]
    public async Task InvalidUtf8_Should_Fail_WithThePowerShellHint()
    {
        Error error = (await DecodeAsync(Bytes(0x61, 0xC3, 0x28))).Error;
        error.ShouldBe(TextInput.NotUtf8);
        error.Description.ShouldContain("$OutputEncoding = [Text.UTF8Encoding]::new()");
        (await DecodeAsync(Bytes(0x61, 0xE9, 0x62))).Error.ShouldBe(TextInput.NotUtf8); // Latin-1 é: no code-page guessing
    }

    [Fact]
    public async Task AStreamThatNeverEnds_Should_StopAtTheLimit()
    {
        using EndlessStream endless = new();
        (await TextInput.DecodeAsync(endless, Limit, TooLong, Ct)).Error.ShouldBe(TooLong);
        endless.BytesRead.ShouldBeLessThanOrEqualTo(Limit + 4);
    }

    [Theory]
    [InlineData("secret\n", "secret")]
    [InlineData("secret\r\n", "secret")]
    [InlineData("secret \r\n", "secret")] // cmd's echo
    [InlineData("secret\n\n\r\n", "secret")]
    [InlineData("a\nb\r\nc\n", "a\nb\r\nc")]
    [InlineData("  lead", "  lead")]
    [InlineData("tail  ", "tail  ")] // no line ending: kept
    [InlineData("tab\t\n", "tab")]
    [InlineData("\n", "")]
    public void TrimValue_Should_DropOnlyTrailingLineEndings_AndTheBlanksBeforeThem(string input, string expected)
    {
        TextInput.TrimValue(input).ShouldBe(expected);
    }

    [Fact]
    public async Task AnArgument_Should_Win_AndStandardInput_Should_NotBeRead()
    {
        bool opened = false;
        Result<(string Text, bool FromArgument)> read = await TextInput.ReadAsync("typed \n", null, () => { opened = true; return new MemoryStream(); }, inputRedirected: true, Limit, TooLong, Ct);
        read.Value.ShouldBe(("typed \n", true));
        opened.ShouldBeFalse();
    }

    [Fact]
    public async Task ADash_OrNothing_WithRedirectedInput_Should_ReadStandardInput()
    {
        (await TextInput.ReadAsync("-", null, () => new MemoryStream("piped"u8.ToArray()), inputRedirected: true, Limit, TooLong, Ct)).Value.ShouldBe(("piped", false));
        (await TextInput.ReadAsync(null, null, () => new MemoryStream("piped"u8.ToArray()), inputRedirected: true, Limit, TooLong, Ct)).Value.ShouldBe(("piped", false));
    }

    [Fact]
    public async Task NoInput_OnATerminal_Should_FailAtOnce_WithoutReading()
    {
        Result<(string, bool)> read = await TextInput.ReadAsync(null, null, () => throw new InvalidOperationException("must not read"), inputRedirected: false, Limit, TooLong, Ct);
        read.Error.ShouldBe(TextInput.Required);
        (await TextInput.ReadAsync("-", null, () => throw new InvalidOperationException("must not read"), inputRedirected: false, Limit, TooLong, Ct)).Error.ShouldBe(TextInput.Required);
    }

    [Fact]
    public async Task AFile_Should_BeRead_AndAFileWithAnArgument_Should_BeAUsageError()
    {
        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "from file\n", Ct);
            (await TextInput.ReadAsync(null, path, () => new MemoryStream(), false, 64, TooLong, Ct)).Value.ShouldBe(("from file\n", false));
            (await TextInput.ReadAsync("x", path, () => new MemoryStream(), false, 64, TooLong, Ct)).Error.ShouldBe(TextInput.Twice);
            (await TextInput.ReadAsync(null, path + ".missing", () => new MemoryStream(), false, 64, TooLong, Ct)).Error.Code.ShouldBe("Cli.InputFileUnreadable");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Reading_Should_RespectCancellation()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => TextInput.DecodeAsync(new EndlessStream(), Limit, TooLong, cancelled.Token));
    }

    private sealed class EndlessStream : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            buffer.AsSpan(offset, count).Fill((byte)'a');
            BytesRead += count;
            return count;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            buffer.Span.Fill((byte)'a');
            BytesRead += buffer.Length;
            return ValueTask.FromResult(buffer.Length);
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
