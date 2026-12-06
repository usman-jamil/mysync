using System.Text;
using System.Text.Json;
using MySync.Domain.State;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>The printed hand-off commands, run as printed, on real Azure storage.</summary>
public sealed class AzurePushHandOffCliTests(StorageFixture storage) : PushHandOffCliTests(storage, storage.Azure);

/// <summary>The same on a real S3 bucket (at the bucket's root, as the CLI has no test prefix; removed afterwards).</summary>
public sealed class S3PushHandOffCliTests(StorageFixture storage) : PushHandOffCliTests(storage, storage.S3);

/// <summary>
/// What <c>mysync push</c> tells the person at the laptop (CLAUDE.md §10b) works as printed: machine B,
/// in an empty folder that is no clone, pastes the pull command and gets exactly the pushed files;
/// after <c>--create</c> it pastes the delete command too, from that same ordinary folder. The commands
/// are taken from the plain output and from <c>--json</c>. Every step is the built <c>mysync</c> as a
/// process. Written once, run once per provider.
/// </summary>
public abstract class PushHandOffCliTests : IDisposable
{
    private readonly StorageFixture _storage;
    private readonly Backend _backend;
    private readonly string _place;
    private readonly TempShareFolder _a = new();
    private readonly TempShareFolder _b = new();
    private readonly TempShareFolder _server = new();
    private readonly string _name = "handoff-" + Guid.NewGuid().ToString("N")[..12];

    protected PushHandOffCliTests(StorageFixture storage, Backend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _storage = storage;
        _backend = backend;
        _place = backend.NewPlace();
    }

    [Theory]
    [InlineData(false, "web01")]
    [InlineData(true, "web01")]
    [InlineData(false, "build server")]
    public async Task ThePrintedPullCommand_Should_FetchExactlyThatPush_IntoAnOrdinaryFolder(bool fromJson, string host)
    {
        // A synced share with a file of its own, and an earlier push from the same host: neither is fetched.
        _a.WriteFile("notes.md", "# not pushed\n");
        await OkAsync(_a.Path, "init", "--name", _name);
        await OkAsync(_a.Path, "sync");
        try
        {
            _server.WriteFile("old.log", "earlier push\n");
            await OkAsync(_server.Path, "push", _name, "--host", host);
            File.Delete(Path.Combine(_server.Path, "old.log"));
            _server.WriteFile("app/error.log", "e1\ne2\n").WriteFile("app/sub/b.bin", "\0\u0001binary\r\n").WriteFile("config.yml", "c: 1\n");

            string[] pull = await PushAsync(fromJson, created: false, "push", _name, "--host", host);
            pull.Length.ShouldBe(4); // mysync pull <share> <folder>: the folder one argument, quotes or not

            await OkAsync(_b.Path, pull[1..]);

            string landed = Path.GetFileName(pull[3]); // a folder lands under its own name: <timestamp>
            Files(_b.Path).ShouldBe(
                [$"{landed}/_mysync-push.json", $"{landed}/app/error.log", $"{landed}/app/sub/b.bin", $"{landed}/config.yml"],
                ignoreOrder: true);
            foreach (string file in new[] { "app/error.log", "app/sub/b.bin", "config.yml" })
            {
                (await File.ReadAllBytesAsync(Path.Combine(_b.Path, landed, file), Ct)).ShouldBe(await File.ReadAllBytesAsync(Path.Combine(_server.Path, file), Ct));
            }

            File.Exists(Path.Combine(_b.Path, StateFileNames.State)).ShouldBeFalse();
        }
        finally
        {
            await RemoveFromS3Async();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePrintedCommandsOfACreatedShare_Should_FetchIt_ThenRemoveIt_FromTheSameOrdinaryFolder(bool fromJson)
    {
        _server.WriteFile("app/error.log", "e1\n").WriteFile("dump.bin", "\0ÿ");
        try
        {
            (string[] pull, string[] delete) = await PushCreatingAsync(fromJson);
            string shareId = (await JsonAsync(_server.Path, "info", _name, "--json")).GetProperty("shareId").GetString()!;
            (await ListStoredAsync($"shares/{shareId}/objects/")).ShouldNotBeEmpty();

            await OkAsync(_b.Path, pull[1..]);

            string[] pulled = Files(_b.Path);
            pulled.Length.ShouldBe(3); // <host>/<timestamp>/ with the two files and the push record
            string folder = pulled.Single(path => path.EndsWith("/dump.bin", StringComparison.Ordinal))[..^"/dump.bin".Length];
            pulled.ShouldBe([$"{folder}/_mysync-push.json", $"{folder}/app/error.log", $"{folder}/dump.bin"], ignoreOrder: true);
            (await File.ReadAllBytesAsync(Path.Combine(_b.Path, folder, "dump.bin"), Ct)).ShouldBe(await File.ReadAllBytesAsync(Path.Combine(_server.Path, "dump.bin"), Ct));

            await OkAsync(_b.Path, delete[1..]);

            (await ListStoredAsync($"shares/{shareId}/objects/")).ShouldBeEmpty();
            (await ListStoredAsync($"shares/{shareId}/manifests/")).ShouldBeEmpty();
            (await ListStoredAsync($"aliases/{_name}")).ShouldBeEmpty();
            Files(_b.Path).ShouldBe(pulled, ignoreOrder: true); // the pulled files stay
            File.Exists(Path.Combine(_b.Path, StateFileNames.State)).ShouldBeFalse();

            CliResult again = await RunAsync(_b.Path, pull[1..]);
            again.ExitCode.ShouldBe(8, again.ToString());
            again.StdErr.ShouldContain(_name);
        }
        finally
        {
            await RemoveFromS3Async();
        }
    }

    private async Task<(string[] Pull, string[] Delete)> PushCreatingAsync(bool fromJson)
    {
        if (fromJson)
        {
            JsonElement json = await JsonAsync(_server.Path, "push", _name, "--create", "--json");
            json.GetProperty("created").GetBoolean().ShouldBeTrue();
            return (Words(json.GetProperty("pullCommand").GetString()!), Words(json.GetProperty("deleteCommand").GetString()!));
        }

        CliResult pushed = await RunAsync(_server.Path, "push", _name, "--create");
        pushed.ExitCode.ShouldBe(0, pushed.ToString());
        return (Words(Line(pushed.StdOut, "Get them with:")), Words(Line(pushed.StdOut, "Then remove it:")));
    }

    /// <summary>Runs a push and returns its pull command as a shell would split it; checks there is no delete command.</summary>
    private async Task<string[]> PushAsync(bool fromJson, bool created, params string[] arguments)
    {
        if (fromJson)
        {
            JsonElement json = await JsonAsync(_server.Path, [.. arguments, "--json"]);
            json.GetProperty("created").GetBoolean().ShouldBe(created);
            json.GetProperty("deleteCommand").ValueKind.ShouldBe(JsonValueKind.Null);
            return Words(json.GetProperty("pullCommand").GetString()!);
        }

        CliResult pushed = await RunAsync(_server.Path, arguments);
        pushed.ExitCode.ShouldBe(0, pushed.ToString());
        pushed.StdOut.ShouldNotContain("Then remove it");
        pushed.StdOut.ShouldNotContain("mysync clone");
        return Words(Line(pushed.StdOut, "Get them with:"));
    }

    /// <summary>What follows a label in the plain output.</summary>
    private static string Line(string output, string label) =>
        output.Split(Environment.NewLine).Single(line => line.StartsWith(label, StringComparison.Ordinal))[label.Length..].Trim();

    /// <summary>
    /// A printed command split the way bash, PowerShell and cmd all split it: on spaces, a double-quoted
    /// part kept whole without its quotes. Anything else in it (another quote, <c>$</c>, …) fails the test.
    /// </summary>
    private static string[] Words(string command)
    {
        command.IndexOfAny(['\'', '$', '`', '%', '!', '\\']).ShouldBe(-1, command);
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

        quoted.ShouldBeFalse(command);
        words.Add(word.ToString());
        words[0].ShouldBe("mysync");
        return [.. words];
    }

    private static string[] Files(string root) =>
        [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))];

    private async Task<List<string>> ListStoredAsync(string prefix) =>
        _backend is S3Backend ? [.. (await _storage.S3Storage.ListAsync(prefix)).Select(item => item.Key)] : await _backend.ListAsync(_place, prefix);

    // The CLI writes at the bucket's root on S3: remove this test's share and name (a container per test on Azure goes with the run).
    private async Task RemoveFromS3Async()
    {
        if (_backend is not S3Backend)
        {
            return;
        }

        List<Amazon.S3.Model.S3Object> names = await _storage.S3Storage.ListAsync($"aliases/{_name}");
        CliResult info = await RunAsync(_server.Path, "info", _name, "--json");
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

    private async Task OkAsync(string folder, params string[] arguments)
    {
        CliResult result = await RunAsync(folder, arguments);
        result.ExitCode.ShouldBe(0, result.ToString());
    }

    private async Task<JsonElement> JsonAsync(string folder, params string[] arguments)
    {
        CliResult result = await RunAsync(folder, arguments);
        result.ExitCode.ShouldBe(0, result.ToString());
        using var json = JsonDocument.Parse(result.StdOut);
        return json.RootElement.Clone();
    }

    private Task<CliResult> RunAsync(string folder, params string[] arguments) => CliProcess.RunAsync(folder, _backend.Settings(_place), arguments);

    public void Dispose()
    {
        _a.Dispose();
        _b.Dispose();
        _server.Dispose();
        GC.SuppressFinalize(this);
    }
}
