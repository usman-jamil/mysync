using System.Runtime.CompilerServices;
using System.Text;

namespace MySync.Infrastructure.FileSystem;

/// <summary>One line of a text file, without its line break.</summary>
/// <param name="Number">From 1.</param>
/// <param name="Cut">Longer than the line cap; <see cref="Text"/> holds its start.</param>
/// <param name="Ending"><c>"\n"</c>, <c>"\r\n"</c>, or <c>""</c> for a last line without one.</param>
internal sealed record TextLine(long Number, string Text, bool Cut, string Ending);

/// <summary>
/// A text file opened for reading line by line, in bounded memory: decoded as it is read, every line
/// cut at a cap, so a file of any size (or one endless line) never holds more than a buffer and a line.
/// Text means a UTF-16 byte-order mark, or no NUL and valid UTF-8 in the first 8 KiB (as <c>diff</c>
/// decides, CLAUDE.md §10). Bytes invalid later are shown as U+FFFD and flagged.
/// </summary>
internal sealed class TextLines : IAsyncDisposable
{
    public const int SampleBytes = 8 * 1024;

    private const int BufferBytes = 64 * 1024;

    private readonly Stream _stream;
    private readonly Decoder _decoder;
    private readonly ReplacementFlag _flag;

    private TextLines(Stream stream, Decoder decoder, ReplacementFlag flag, string encoding)
    {
        _stream = stream;
        _decoder = decoder;
        _flag = flag;
        Encoding = encoding;
    }

    /// <summary><c>utf-8</c>, <c>utf-8-bom</c>, <c>utf-16le</c> or <c>utf-16be</c>.</summary>
    public string Encoding { get; }

    /// <summary>A byte that wasn't valid in the encoding was replaced by U+FFFD.</summary>
    public bool InvalidBytesReplaced => _flag.Replaced;

    /// <summary>The file opened as text, or <c>null</c> when it isn't text (the stream is then closed).</summary>
    public static async Task<TextLines?> OpenAsync(string path, CancellationToken cancellationToken)
    {
        FileStream stream = new(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.ReadWrite | FileShare.Delete,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
            BufferSize = 0,
        });
        try
        {
            byte[] sample = new byte[SampleBytes];
            int length = await ReadFullyAsync(stream, sample, cancellationToken);
            (string? encoding, int preamble) = Detect(sample.AsSpan(0, length), sampleIsWholeFile: length < SampleBytes);
            if (encoding is null)
            {
                await stream.DisposeAsync();
                return null;
            }

            stream.Position = preamble;
            ReplacementFlag flag = new();
            Encoding decoding = encoding switch
            {
                "utf-16le" => new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: false),
                "utf-16be" => new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: false),
                _ => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false),
            };
            Decoder decoder = decoding.GetDecoder();
            decoder.Fallback = flag;
            return new TextLines(stream, decoder, flag, encoding);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    /// <summary>Every line in order. A line longer than <paramref name="maxLineChars"/> is cut there (the rest is read and dropped).</summary>
    public async IAsyncEnumerable<TextLine> ReadAsync(int maxLineChars, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        byte[] bytes = new byte[BufferBytes];
        char[] chars = new char[BufferBytes + 2];
        StringBuilder line = new();
        bool cut = false;
        long number = 0;
        bool pendingCr = false;
        while (true)
        {
            int read = await _stream.ReadAsync(bytes, cancellationToken);
            int count = _decoder.GetChars(bytes, 0, read, chars, 0, flush: read == 0);
            for (int index = 0; index < count; index++)
            {
                char c = chars[index];
                if (c == '\n')
                {
                    number++;
                    yield return new TextLine(number, line.ToString(), cut, pendingCr ? "\r\n" : "\n");
                    line.Clear();
                    cut = false;
                    pendingCr = false;
                    continue;
                }

                if (pendingCr)
                {
                    Append(line, '\r', maxLineChars, ref cut); // a lone "\r" stays part of its line
                    pendingCr = false;
                }

                if (c == '\r')
                {
                    pendingCr = true;
                }
                else
                {
                    Append(line, c, maxLineChars, ref cut);
                }
            }

            if (read == 0)
            {
                break;
            }
        }

        if (pendingCr)
        {
            Append(line, '\r', maxLineChars, ref cut);
        }

        if (line.Length > 0 || cut)
        {
            yield return new TextLine(number + 1, line.ToString(), cut, "");
        }
    }

    public ValueTask DisposeAsync() => _stream.DisposeAsync();

    /// <summary>The encoding and the length of its byte-order mark, or <c>null</c> for content that isn't text.</summary>
    internal static (string? Encoding, int Preamble) Detect(ReadOnlySpan<byte> sample, bool sampleIsWholeFile)
    {
        if (sample.Length >= 2 && sample[0] == 0xFF && sample[1] == 0xFE)
        {
            return ("utf-16le", 2);
        }

        if (sample.Length >= 2 && sample[0] == 0xFE && sample[1] == 0xFF)
        {
            return ("utf-16be", 2);
        }

        int preamble = sample.Length >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF ? 3 : 0;
        ReadOnlySpan<byte> body = sample[preamble..];
        if (body.Contains((byte)0))
        {
            return (null, 0);
        }

        // The sample may end inside a character: only a whole file must end on a whole one.
        Decoder strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetDecoder();
        try
        {
            strict.GetCharCount(body, flush: sampleIsWholeFile);
        }
        catch (DecoderFallbackException)
        {
            return (null, 0);
        }

        return (preamble == 3 ? "utf-8-bom" : "utf-8", preamble);
    }

    private static void Append(StringBuilder line, char c, int maxLineChars, ref bool cut)
    {
        if (line.Length < maxLineChars)
        {
            line.Append(c);
        }
        else
        {
            cut = true;
        }
    }

    private static async Task<int> ReadFullyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    /// <summary>U+FFFD for invalid bytes, remembering that it happened.</summary>
    private sealed class ReplacementFlag : DecoderFallback
    {
        public bool Replaced { get; private set; }

        public override int MaxCharCount => 1;

        public override DecoderFallbackBuffer CreateFallbackBuffer() => new Buffer(this);

        private sealed class Buffer(ReplacementFlag owner) : DecoderFallbackBuffer
        {
            private bool _pending;

            public override int Remaining => _pending ? 1 : 0;

            public override bool Fallback(byte[] bytesUnknown, int index)
            {
                owner.Replaced = true;
                _pending = true;
                return true;
            }

            public override char GetNextChar()
            {
                if (!_pending)
                {
                    return '\0';
                }

                _pending = false;
                return '�';
            }

            public override bool MovePrevious() => false;
        }
    }
}
