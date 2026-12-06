using System.Text;
using SharedKernel;

namespace MySync.Cli.Commands;

/// <summary>
/// Where the text of <c>mysync notes add</c> and <c>mysync kv set</c> comes from (CLAUDE.md §10e,
/// §10f), and how it is read: exactly one source (the argument, <c>--file</c>, or redirected standard
/// input), bytes up to a limit, strict UTF-8 (or UTF-16 with its byte-order mark). Never waits for
/// typing. BCL and <see cref="Error"/> only, so the end-to-end tests compile it in and unit-test it.
/// </summary>
internal static class TextInput
{
    public static readonly Error Required = Error.Validation(
        "Cli.InputRequired", "Give the text, pipe it in, or use --file.");

    public static readonly Error ValueRequired = Error.Validation(
        "Cli.ValueRequired",
        "Give the value: as an argument, piped in, or with --file. To set an empty value: mysync kv set <key> \"\"");

    public static readonly Error Twice = Error.Validation(
        "Cli.InputTwice", "Give the text as an argument or with --file, not both.");

    public static readonly Error NotUtf8 = Error.Validation(
        "Cli.InputNotUtf8",
        "The input isn't UTF-8. In Windows PowerShell 5.1 run: $OutputEncoding = [Text.UTF8Encoding]::new()   — or use --file.");

    public static Error FileUnreadable(string path, string reason) => Error.Validation(
        "Cli.InputFileUnreadable", $"Can't read {path}: {reason}");

    /// <summary>The text, from the one source given; <paramref name="fromArgument"/> says it was typed (never trimmed).</summary>
    /// <param name="argument">The positional text; <c>-</c> means standard input.</param>
    /// <param name="file">The <c>--file</c> path.</param>
    /// <param name="openStandardInput">Opens standard input; called only when it is the source.</param>
    /// <param name="inputRedirected">Standard input isn't a terminal (a pipe, a file, <c>/dev/null</c>).</param>
    /// <param name="tooLong">The error once more than <paramref name="maxBytes"/> UTF-8 bytes are read.</param>
    public static async Task<Result<(string Text, bool FromArgument)>> ReadAsync(
        string? argument,
        string? file,
        Func<Stream> openStandardInput,
        bool inputRedirected,
        int maxBytes,
        Error tooLong,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(openStandardInput);
        if (argument is not null && file is not null)
        {
            return Result.Failure<(string, bool)>(Twice);
        }

        if (argument is not null && argument != "-")
        {
            return (argument, true);
        }

        if (file is not null)
        {
            Result<string> read = await ReadFileAsync(file, maxBytes, tooLong, cancellationToken);
            return read.IsSuccess ? (read.Value, false) : Result.Failure<(string, bool)>(read.Error);
        }

        if (!inputRedirected)
        {
            return Result.Failure<(string, bool)>(Required); // never wait for typing
        }

        await using Stream input = openStandardInput();
        Result<string> piped = await DecodeAsync(input, maxBytes, tooLong, cancellationToken);
        return piped.IsSuccess ? (piped.Value, false) : Result.Failure<(string, bool)>(piped.Error);
    }

    /// <summary>
    /// Reads at most what the limit allows plus one byte, then decodes: a UTF-8 byte-order mark is
    /// dropped, a UTF-16 one (LE or BE) means UTF-16, anything else must be valid UTF-8. More than
    /// <paramref name="maxBytes"/> of UTF-8 is <paramref name="tooLong"/>, as soon as it is read.
    /// </summary>
    public static async Task<Result<string>> DecodeAsync(Stream stream, int maxBytes, Error tooLong, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(tooLong);

        byte[] head = new byte[3];
        int headLength = await ReadUpToAsync(stream, head, cancellationToken);
        Encoding encoding = Strict.Utf8;
        int skip = 0;
        int cap = maxBytes;
        if (headLength >= 2 && head[0] == 0xFF && head[1] == 0xFE)
        {
            (encoding, skip, cap) = (Strict.Utf16Le, 2, maxBytes * 2 + 1); // UTF-16 takes up to two bytes for each UTF-8 one here
        }
        else if (headLength >= 2 && head[0] == 0xFE && head[1] == 0xFF)
        {
            (encoding, skip, cap) = (Strict.Utf16Be, 2, maxBytes * 2 + 1);
        }
        else if (headLength == 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF)
        {
            skip = 3;
        }

        // Everything after the byte-order mark, at most cap + 1 bytes: one more than allowed is enough to know.
        byte[] buffer = new byte[cap + 1];
        int length = headLength - skip;
        head.AsSpan(skip, length).CopyTo(buffer);
        while (length < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        if (length > cap)
        {
            return Result.Failure<string>(tooLong);
        }

        string text;
        try
        {
            text = encoding.GetString(buffer, 0, length);
        }
        catch (DecoderFallbackException)
        {
            return Result.Failure<string>(NotUtf8);
        }

        return Encoding.UTF8.GetByteCount(text) > maxBytes ? Result.Failure<string>(tooLong) : text;
    }

    /// <summary>
    /// A value read from a pipe or a file loses its trailing line endings and the spaces and tabs just
    /// before them (<c>echo secret |</c> in bash, PowerShell and cmd, whose <c>echo</c> adds a space).
    /// Text that doesn't end in a line ending is kept exactly; so is everything inside.
    /// </summary>
    public static string TrimValue(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int end = text.Length;
        while (end > 0 && text[end - 1] is '\n' or '\r')
        {
            while (end > 0 && text[end - 1] is '\n' or '\r')
            {
                end--;
            }

            while (end > 0 && text[end - 1] is ' ' or '\t')
            {
                end--;
            }
        }

        return text[..end];
    }

    private static async Task<Result<string>> ReadFileAsync(string file, int maxBytes, Error tooLong, CancellationToken cancellationToken)
    {
        try
        {
            await using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await DecodeAsync(stream, maxBytes, tooLong, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Result.Failure<string>(FileUnreadable(file, exception.Message));
        }
    }

    private static async Task<int> ReadUpToAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        return length;
    }

    private static class Strict
    {
        public static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        public static readonly Encoding Utf16Le = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
        public static readonly Encoding Utf16Be = new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);
    }
}
