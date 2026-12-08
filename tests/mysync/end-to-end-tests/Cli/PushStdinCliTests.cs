using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MySync.Domain.State;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>
/// <c>mysync push --stdin</c>'s usage errors (CLAUDE.md §10b), reported before any storage call: a
/// terminal on stdin fails at once (never waits for typing), the option given twice, a name that
/// can't be a file of the push folder; and <c>--help</c> shows the option with an example.
/// </summary>
public sealed class PushStdinUsageCliTests : IDisposable
{
    private readonly TempShareFolder _folder = new();

    [Fact]
    public async Task AStdinThatIsATerminal_Should_FailAtOnce_WithExitTwo()
    {
        var clock = Stopwatch.StartNew();
        CliResult? result = await CliProcess.RunInTerminalAsync(_folder.Path, new Dictionary<string, string?>
        {
            ["AZURE_STORAGE_CONNECTION_STRING"] = "DefaultEndpointsProtocol=http;AccountName=nostorage;AccountKey=c2VjcmV0LWtleS1mb3ItdGVzdHM=;BlobEndpoint=http://127.0.0.1:9/nostorage",
        }, 100, 30, "push", "logs", "--stdin", "run.log");
        if (result is null)
        {
            Assert.Skip("No pseudo-terminal here (script is missing, or this is Windows).");
        }

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdOut.ShouldContain("never waits for typing");
        result.StdOut.ShouldContain("| mysync push");
        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60)); // the run's own timeout would be 2 minutes
    }

    [Fact]
    public async Task StdinGivenTwice_Should_BeAUsageError()
    {
        (CliResult result, _) = await RunWithoutStorageAsync("x"u8.ToArray(), "push", "logs", "--stdin", "a.log", "--stdin", "b.log");

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain("--stdin can be given once");
    }

    [Theory]
    [InlineData("../run.log")]
    [InlineData("/var/log/run.log")]
    [InlineData("_mysync-push.json")]
    [InlineData("out/.mysynctool")]
    public async Task ANameThatCantBeAFileOfThePushFolder_Should_BeAUsageError(string name)
    {
        (CliResult result, _) = await RunWithoutStorageAsync("x"u8.ToArray(), "push", "logs", "--stdin", name, "--json");

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdOut.ShouldContain("Push.InvalidStdinName");
    }

    [Fact]
    public async Task Help_Should_ShowTheOption_WithAnExample()
    {
        CliResult result = await CliProcess.RunWithoutStorageAsync(_folder.Path, "push", "--help");

        result.ExitCode.ShouldBe(0, result.ToString());
        result.StdOut.ShouldContain("--stdin");
        result.StdOut.ShouldContain("journalctl -u app | mysync push logs --stdin journal.txt");
    }

    private Task<(CliResult Result, byte[] StdOut)> RunWithoutStorageAsync(byte[] input, params string[] arguments) =>
        CliProcess.RunWithInputAsync(_folder.Path, new Dictionary<string, string?>
        {
            ["AZURE_STORAGE_CONNECTION_STRING"] = "DefaultEndpointsProtocol=http;AccountName=nostorage;AccountKey=c2VjcmV0LWtleS1mb3ItdGVzdHM=;BlobEndpoint=http://127.0.0.1:9/nostorage",
            ["MYSYNC_CONTAINER"] = "mysync",
        }, input, arguments);

    public void Dispose()
    {
        _folder.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary><c>push --stdin</c> on real Azure storage, the built binary as a process.</summary>
public sealed class AzurePushStdinCliTests(StorageFixture storage) : PushStdinCliTests(storage, storage.Azure);

/// <summary>The same on a real S3 bucket (at the bucket's root; this test's share and name removed afterwards).</summary>
public sealed class S3PushStdinCliTests(StorageFixture storage) : PushStdinCliTests(storage, storage.S3);

/// <summary>
/// <c>mysync push &lt;share&gt; --stdin &lt;name&gt;</c> (CLAUDE.md §10b): a piped stream of several MB is
/// pushed byte for byte as one file of the push folder, the summary and <c>--json</c> say so, and the
/// printed pull command, run on a second machine in an ordinary folder, gets exactly those bytes; the
/// same next to a pushed folder, one push folder and one commit. Written once, run once per provider.
/// </summary>
public abstract class PushStdinCliTests : IDisposable
{
    private readonly StorageFixture _storage;
    private readonly Backend _backend;
    private readonly string _place;
    private readonly TempShareFolder _server = new();
    private readonly TempShareFolder _laptop = new();
    private readonly string _name = "stdin-" + Guid.NewGuid().ToString("N")[..12];

    protected PushStdinCliTests(StorageFixture storage, Backend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _storage = storage;
        _backend = backend;
        _place = backend.NewPlace();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APipedStream_Should_BePushedExactly_AndFetchedByThePrintedPull(bool fromJson)
    {
        byte[] stream = Stream(6 * 1024 * 1024 + 123);
        _server.WriteFile("app/ignored-without-paths.log", "the current folder is not pushed\n");
        try
        {
            string[] pull;
            if (fromJson)
            {
                (CliResult result, _) = await RunAsync(stream, "push", _name, "--create", "--stdin", "dump/run.bin", "--json");
                result.ExitCode.ShouldBe(0, result.ToString());
                using var json = JsonDocument.Parse(result.StdOut);
                JsonElement stdin = json.RootElement.GetProperty("stdin");
                stdin.GetProperty("name").GetString().ShouldBe("dump/run.bin");
                stdin.GetProperty("bytes").GetInt64().ShouldBe(stream.Length);
                json.RootElement.GetProperty("files").GetInt32().ShouldBe(1);
                pull = Words(json.RootElement.GetProperty("pullCommand").GetString()!);
            }
            else
            {
                (CliResult result, _) = await RunAsync(stream, "push", _name, "--create", "--stdin", "dump/run.bin");
                result.ExitCode.ShouldBe(0, result.ToString());
                string[] lines = result.StdOut.Split('\n');
                int folder = Array.FindIndex(lines, line => line.TrimStart().StartsWith("folder:", StringComparison.Ordinal));
                folder.ShouldBeGreaterThanOrEqualTo(0, result.StdOut);
                lines[folder + 1].ShouldStartWith("  from standard input: dump/run.bin (", customMessage: result.StdOut);
                pull = Words(Line(result.StdOut, "Get them with:"));
            }

            (await CliProcess.RunAsync(_laptop.Path, Settings, pull[1..])).ExitCode.ShouldBe(0);

            string[] files = Files(_laptop.Path);
            files.Length.ShouldBe(2, string.Join(", ", files)); // the stream and the push record, not the server's folder
            string pushed = files.Single(file => file.EndsWith("/dump/run.bin", StringComparison.Ordinal));
            (await File.ReadAllBytesAsync(Path.Combine(_laptop.Path, pushed), Ct)).ShouldBe(stream);
            string record = await File.ReadAllTextAsync(Path.Combine(_laptop.Path, pushed[..^"dump/run.bin".Length], "_mysync-push.json"), Ct);
            record.ShouldContain("\"standard input\"");
            record.ShouldContain($"\"bytes\": {stream.Length}");
            File.Exists(Path.Combine(_laptop.Path, StateFileNames.State)).ShouldBeFalse();
        }
        finally
        {
            await RemoveFromS3Async();
        }
    }

    [Fact]
    public async Task AStreamAndAFolder_Should_LandInOnePushFolder()
    {
        byte[] stream = Stream(3 * 1024 * 1024);
        _server.WriteFile("logs/app.log", "e1\r\ne2\n").WriteFile("logs/sub/b.bin", "\0\u0001binary");
        try
        {
            (CliResult created, _) = await RunAsync(null, "push", _name, "--create", "--no-info", "--stdin", "empty.txt");
            created.ExitCode.ShouldBe(0, created.ToString());

            (CliResult result, _) = await RunAsync(stream, "push", _name, "--stdin", "run.log", "logs");
            result.ExitCode.ShouldBe(0, result.ToString());
            string[] pull = Words(Line(result.StdOut, "Get them with:"));
            pull.Length.ShouldBe(4); // mysync pull <share> <host>/<timestamp>: this push's folder only

            (await CliProcess.RunAsync(_laptop.Path, Settings, pull[1..])).ExitCode.ShouldBe(0);

            string landed = Path.GetFileName(pull[3]);
            Files(_laptop.Path).ShouldBe(
                [$"{landed}/_mysync-push.json", $"{landed}/run.log", $"{landed}/logs/app.log", $"{landed}/logs/sub/b.bin"], ignoreOrder: true);
            (await File.ReadAllBytesAsync(Path.Combine(_laptop.Path, landed, "run.log"), Ct)).ShouldBe(stream);
            (await File.ReadAllBytesAsync(Path.Combine(_laptop.Path, landed, "logs", "sub", "b.bin"), Ct)).ShouldBe(await File.ReadAllBytesAsync(_server.Combine("logs/sub/b.bin"), Ct));

            JsonElement info = await JsonAsync("info", _name, "--json");
            info.GetProperty("remoteRevision").GetInt64().ShouldBe(3); // created (1), the empty input (2), this push: one commit
        }
        finally
        {
            await RemoveFromS3Async();
        }
    }

    [Fact]
    public async Task EmptyInput_Should_PushAnEmptyFile_WithAWarning()
    {
        try
        {
            (CliResult result, _) = await RunAsync([], "push", _name, "--create", "--stdin", "run.log");

            result.ExitCode.ShouldBe(0, result.ToString());
            result.StdErr.ShouldContain("Standard input was empty: pushed an empty run.log.");
            result.StdOut.ShouldContain("from standard input: run.log (0 B)");
        }
        finally
        {
            await RemoveFromS3Async();
        }
    }

    [Fact]
    public async Task ANameThatCollidesWithAPushedPath_Should_StopThePush_BeforeAnything()
    {
        _server.WriteFile("logs/app.log", "e1\n");
        try
        {
            (CliResult created, _) = await RunAsync(null, "push", _name, "--create", "--no-info", "--stdin", "first.txt");
            created.ExitCode.ShouldBe(0, created.ToString());

            (CliResult result, _) = await RunAsync("x"u8.ToArray(), "push", _name, "--stdin", "logs/app.log", "logs");

            result.ExitCode.ShouldBe(2, result.ToString());
            result.StdErr.ShouldContain("logs/app.log");
            (await JsonAsync("info", _name, "--json")).GetProperty("remoteRevision").GetInt64().ShouldBe(2);
        }
        finally
        {
            await RemoveFromS3Async();
        }
    }

    [Fact]
    public async Task ADryRun_Should_ReadTheStream_AndUploadNothing()
    {
        try
        {
            (CliResult created, _) = await RunAsync(null, "push", _name, "--create", "--no-info", "--stdin", "first.txt");
            created.ExitCode.ShouldBe(0, created.ToString());

            (CliResult result, _) = await RunAsync(Stream(200_000), "push", _name, "--stdin", "run.log", "--dry-run", "--json");

            result.ExitCode.ShouldBe(0, result.ToString());
            using var json = JsonDocument.Parse(result.StdOut);
            json.RootElement.GetProperty("dryRun").GetBoolean().ShouldBeTrue();
            json.RootElement.GetProperty("stdin").GetProperty("bytes").GetInt64().ShouldBe(200_000);
            (await JsonAsync("info", _name, "--json")).GetProperty("remoteRevision").GetInt64().ShouldBe(2);
        }
        finally
        {
            await RemoveFromS3Async();
        }
    }

    /// <summary>Text lines and binary bytes, deterministic: line endings of both kinds, NULs, every byte value.</summary>
    private static byte[] Stream(int length)
    {
        byte[] bytes = new byte[length];
        for (int i = 0; i < length; i++)
        {
            bytes[i] = (byte)((i * 2654435761L) >> 13);
        }

        byte[] text = "log line with CRLF\r\nand LF\ncafé ✓\n"u8.ToArray();
        for (int at = 0; at + text.Length < length; at += 4096)
        {
            text.CopyTo(bytes, at);
        }

        return bytes;
    }

    private Dictionary<string, string?> Settings => _backend.Settings(_place);

    private Task<(CliResult Result, byte[] StdOut)> RunAsync(byte[]? input, params string[] arguments) =>
        CliProcess.RunWithInputAsync(_server.Path, Settings, input ?? [], arguments);

    private async Task<JsonElement> JsonAsync(params string[] arguments)
    {
        CliResult result = await CliProcess.RunAsync(_server.Path, Settings, arguments);
        result.ExitCode.ShouldBe(0, result.ToString());
        using var json = JsonDocument.Parse(result.StdOut);
        return json.RootElement.Clone();
    }

    private static string Line(string output, string label) =>
        output.Split('\n').Single(line => line.StartsWith(label, StringComparison.Ordinal))[label.Length..].Trim();

    /// <summary>A printed command split on spaces, a double-quoted part kept whole (as in <see cref="PushHandOffCliTests"/>).</summary>
    private static string[] Words(string command)
    {
        List<string> words = [];
        StringBuilder word = new();
        bool quoted = false;
        foreach (char c in command)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (c == ' ' && !quoted)
            {
                if (word.Length > 0)
                {
                    words.Add(word.ToString());
                    word.Clear();
                }
            }
            else
            {
                word.Append(c);
            }
        }

        words.Add(word.ToString());
        words[0].ShouldBe("mysync");
        return [.. words];
    }

    private static string[] Files(string root) =>
        [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))];

    private async Task RemoveFromS3Async()
    {
        if (_backend is not S3Backend)
        {
            return;
        }

        List<Amazon.S3.Model.S3Object> names = await _storage.S3Storage.ListAsync($"aliases/{_name}");
        CliResult info = await CliProcess.RunAsync(_server.Path, Settings, "info", _name, "--json");
        if (info.ExitCode == 0)
        {
            using var json = JsonDocument.Parse(info.StdOut);
            names.AddRange(await _storage.S3Storage.ListAsync($"shares/{json.RootElement.GetProperty("shareId").GetString()}/"));
        }

        if (names.Count > 0)
        {
            await _storage.S3Storage.DeleteAsync(_storage.S3Storage.Bucket, names);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _server.Dispose();
        _laptop.Dispose();
        GC.SuppressFinalize(this);
    }
}
