using System.Text;
using System.Text.Json;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>
/// <c>mysync notes</c> and <c>mysync kv</c> as a process (CLAUDE.md §10e, §10f): where the text comes
/// from (argument, pipe, <c>-</c>, <c>--file</c>), exact bytes out of <c>notes show</c> and <c>kv get</c>,
/// <c>--json</c>, exit codes, and that a value never appears where it shouldn't. The usage errors need
/// no storage; the rest run against the real Azure test account. Also run against the trimmed binary.
/// </summary>
public sealed class NotesKvCliTests : IDisposable
{
    private const string Secret = "Zq9-vErY-r3c0gn1zable-s3cr3t";

    private static readonly Dictionary<string, string?> NoStorage = new()
    {
        ["AZURE_STORAGE_CONNECTION_STRING"] = "DefaultEndpointsProtocol=http;AccountName=nostorage;AccountKey=c2VjcmV0LWtleS1mb3ItdGVzdHM=;BlobEndpoint=http://127.0.0.1:9/nostorage",
        ["MYSYNC_CONTAINER"] = "mysync",
    };

    private readonly StorageFixture _storage;
    private readonly TempShareFolder _folder = new();
    private readonly string _container = AzureTestStorage.NewContainerName();
    private readonly string _name = "notes-" + Guid.NewGuid().ToString("N")[..12];

    public NotesKvCliTests(StorageFixture storage) => _storage = storage;

    public void Dispose() => _folder.Dispose();

    // ---------- no storage needed ----------

    [Theory]
    [InlineData("notes", "add")]
    [InlineData("kv", "set", "KEY")]
    public async Task NoTextAndNoPipe_Should_BeAUsageError_AtOnce(params string[] arguments)
    {
        // stdin closed at once, as from a terminal that isn't a pipe? A closed pipe is still a pipe:
        // the "never wait" case is a terminal, covered by TextInputTests. Here: an empty pipe.
        CliResult result = (await CliProcess.RunWithInputAsync(_folder.Path, NoStorage, [], arguments)).Result;
        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdOut.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("notes", "add", "text", "--file", "x.txt")]
    [InlineData("kv", "set", "KEY", "value", "--file", "x.txt")]
    public async Task AnArgumentAndAFile_Should_BeAUsageError(params string[] arguments)
    {
        _folder.WriteFile("x.txt", "file");
        CliResult result = (await CliProcess.RunWithInputAsync(_folder.Path, NoStorage, null, arguments)).Result;
        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain("not both");
    }

    [Fact]
    public async Task InvalidUtf8_Should_BeAUsageError_WithThePowerShellHint()
    {
        CliResult result = (await CliProcess.RunWithInputAsync(_folder.Path, NoStorage, [0x61, 0xE9, 0x0A], "notes", "add")).Result;
        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain("isn't UTF-8");
    }

    [Fact]
    public async Task ABadKey_Should_BeAUsageError_ThatDoesntRepeatIt()
    {
        CliResult result = (await CliProcess.RunWithInputAsync(_folder.Path, NoStorage, null, "kv", "set", Secret + " x", "v", "--verbose")).Result;
        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldNotContain(Secret);
        result.StdOut.ShouldNotContain(Secret);
    }

    [Theory]
    [InlineData("notes")]
    [InlineData("notes", "add")]
    [InlineData("notes", "show")]
    [InlineData("notes", "delete")]
    [InlineData("kv")]
    [InlineData("kv", "set")]
    [InlineData("kv", "get")]
    [InlineData("kv", "delete")]
    [InlineData("kv", "export")]
    public async Task Help_Should_WorkForEveryForm(params string[] command)
    {
        CliResult result = (await CliProcess.RunWithInputAsync(_folder.Path, NoStorage, null, [.. command, "--help"])).Result;
        result.ExitCode.ShouldBe(0, result.ToString());
        result.StdOut.ShouldContain($"Usage: {string.Join(' ', command)}");
    }

    // ---------- real storage ----------

    [Fact]
    public async Task Notes_Should_ComeFromAnArgumentAPipeADashOrAFile_AndShowExactly()
    {
        await InitAsync();

        JsonElement byArgument = await JsonAsync(Encoding.UTF8.GetBytes("piped, but not read\n"), "notes", "add", "from the argument", "--json");
        byArgument.GetProperty("shareName").GetString().ShouldBe(_name);
        string argumentId = byArgument.GetProperty("shortId").GetString()!;
        (await ShowAsync(argumentId)).ShouldBe("from the argument\n");

        JsonElement piped = await JsonAsync(Encoding.UTF8.GetBytes("\r\nline one\r\nline two  \r\n"), "notes", "add", "--json");
        (await ShowAsync(piped.GetProperty("id").GetString()!)).ShouldBe("line one\nline two\n");

        JsonElement dash = await JsonAsync("dash"u8.ToArray(), "notes", "add", "-", "--json");
        (await ShowAsync(dash.GetProperty("shortId").GetString()!)).ShouldBe("dash\n");

        _folder.WriteFile("note.txt", "from a file\n");
        JsonElement file = await JsonAsync(null, "notes", "add", "--file", "note.txt", "--json");
        (await ShowAsync(file.GetProperty("shortId").GetString()!)).ShouldBe("from a file\n");

        JsonElement listed = await JsonAsync(null, "notes", "--limit", "2", "--json");
        listed.GetProperty("total").GetInt32().ShouldBe(4);
        listed.GetProperty("notes").GetArrayLength().ShouldBe(2);
        listed.GetProperty("exitCode").GetInt32().ShouldBe(0);

        CliResult plain = await RunAsync(null, "notes");
        plain.ExitCode.ShouldBe(0, plain.ToString());
        plain.StdOut.ShouldContain("from a file");

        CliResult emptyPipe = await RunAsync([], "notes", "add");
        emptyPipe.ExitCode.ShouldBe(2, emptyPipe.ToString());

        JsonElement deleted = await JsonAsync(null, "notes", "delete", argumentId, "--json");
        deleted.GetProperty("shortId").GetString().ShouldBe(argumentId);
        (await RunAsync(null, "notes", "show", argumentId)).ExitCode.ShouldBe(8);
    }

    [Fact]
    public async Task Kv_Should_StoreWhatWasPiped_AndGet_Should_PrintExactlyTheValue()
    {
        await InitAsync();

        (await RunAsync(Encoding.UTF8.GetBytes(Secret + " \r\n"), "kv", "set", "DB_PASSWORD")).ExitCode.ShouldBe(0);
        (await GetBytesAsync("DB_PASSWORD")).ShouldBe(Encoding.UTF8.GetBytes(Secret));

        (await RunAsync("line1\nline2\n"u8.ToArray(), "kv", "set", "CERT", "--exact")).ExitCode.ShouldBe(0);
        (await GetBytesAsync("CERT")).ShouldBe("line1\nline2\n"u8.ToArray());

        (await RunAsync("ignored"u8.ToArray(), "kv", "set", "ARG", "  spaced \n")).ExitCode.ShouldBe(0);
        (await GetBytesAsync("ARG")).ShouldBe("  spaced \n"u8.ToArray());

        (await RunAsync(null, "kv", "set", "EMPTY", "")).ExitCode.ShouldBe(0);
        (await GetBytesAsync("EMPTY")).ShouldBeEmpty();

        CliResult emptyPipe = await RunAsync([], "kv", "set", "NOTHING");
        emptyPipe.ExitCode.ShouldBe(2, emptyPipe.ToString());

        CliResult missing = await RunAsync(null, "kv", "get", "MISSING");
        missing.ExitCode.ShouldBe(8, missing.ToString());
        missing.StdOut.ShouldBeEmpty();

        (await RunAsync(null, "kv", "set", "db_password", "x")).ExitCode.ShouldBe(4); // differs only by case

        JsonElement got = await JsonAsync(null, "kv", "get", "DB_PASSWORD", "--json");
        got.GetProperty("value").GetString().ShouldBe(Secret);

        JsonElement exported = await JsonAsync(null, "kv", "export", "--json");
        exported.GetProperty("values").GetProperty("CERT").GetString().ShouldBe("line1\nline2\n");

        CliResult shell = await RunAsync(null, "kv", "export", "--format", "shell");
        shell.ExitCode.ShouldBe(0, shell.ToString());
        shell.StdOut.ShouldContain($"export DB_PASSWORD='{Secret}'");
    }

    [Fact]
    public async Task AValue_Should_NeverAppear_OutsideGetAndExport()
    {
        await InitAsync();
        (await RunAsync(Encoding.UTF8.GetBytes(Secret), "kv", "set", "API_KEY")).ExitCode.ShouldBe(0);

        List<CliResult> runs = [];
        foreach (string mode in new[] { "--verbose", "--json" })
        {
            runs.Add(await RunAsync(null, "kv", mode));
            runs.Add(await RunAsync(Encoding.UTF8.GetBytes(Secret), "kv", "set", "API_KEY", mode));
            runs.Add(await RunAsync(Encoding.UTF8.GetBytes(Secret), "kv", "set", "not a key", mode));
            runs.Add(await RunAsync(null, "kv", "set", "api_key", Secret, mode)); // a case collision
            runs.Add(await RunAsync(null, "info", mode));
        }

        runs.Add(await RunAsync(null, "kv", "delete", "API_KEY", "--verbose"));
        runs.Add(await RunAsync(Encoding.UTF8.GetBytes(Secret), "kv", "set", "API_KEY")); // again, for delete
        runs.Add(await RunAsync(null, "delete", "--yes", "--verbose", "--json"));

        foreach (CliResult run in runs)
        {
            run.StdOut.ShouldNotContain(Secret, customMessage: run.ToString());
            run.StdErr.ShouldNotContain(Secret, customMessage: run.ToString());
        }
    }

    private async Task InitAsync()
    {
        CliResult created = await RunAsync(null, "init", "--name", _name);
        created.ExitCode.ShouldBe(0, created.ToString());
    }

    private async Task<string> ShowAsync(string id)
    {
        CliResult shown = await RunAsync(null, "notes", "show", id);
        shown.ExitCode.ShouldBe(0, shown.ToString());
        return shown.StdOut;
    }

    private async Task<byte[]> GetBytesAsync(string key)
    {
        (CliResult result, byte[] bytes) = await CliProcess.RunWithInputAsync(_folder.Path, Environment(), null, "kv", "get", key);
        result.ExitCode.ShouldBe(0, result.ToString());
        return bytes;
    }

    private async Task<JsonElement> JsonAsync(byte[]? input, params string[] arguments)
    {
        CliResult result = await RunAsync(input, arguments);
        result.ExitCode.ShouldBe(0, result.ToString());
        using var json = JsonDocument.Parse(result.StdOut);
        return json.RootElement.Clone();
    }

    private async Task<CliResult> RunAsync(byte[]? input, params string[] arguments) =>
        (await CliProcess.RunWithInputAsync(_folder.Path, Environment(), input, arguments)).Result;

    private Dictionary<string, string?> Environment() => new()
    {
        ["AZURE_STORAGE_CONNECTION_STRING"] = _storage.AzureStorage.ConnectionString,
        ["MYSYNC_CONTAINER"] = _container,
    };
}
