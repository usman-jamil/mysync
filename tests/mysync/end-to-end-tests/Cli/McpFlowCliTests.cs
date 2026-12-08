using System.Text.Json;
using System.Text.Json.Nodes;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary><c>mysync mcp</c> on real Azure storage.</summary>
public sealed class AzureMcpFlowCliTests(StorageFixture storage) : McpFlowCliTests(storage, storage.Azure);

/// <summary>The same on a real S3 bucket (at the bucket's root, as the CLI has no test prefix; removed afterwards).</summary>
public sealed class S3McpFlowCliTests(StorageFixture storage) : McpFlowCliTests(storage, storage.S3);

/// <summary>
/// <c>mysync mcp</c> as Claude Code or Claude Desktop runs it (CLAUDE.md §10h): the built binary started
/// as a process and driven over its standard input and output, while other "machines" use the CLI. A folder
/// uploaded as a new share and pulled elsewhere with the returned command; a server's push found and pulled
/// with <c>latest</c>, then searched; a clone with a conflict; a transfer outliving the wait; notes, keys and
/// <c>delete_share</c>. Written once, run once per provider (and against the trimmed binary in CI).
/// </summary>
public abstract class McpFlowCliTests : IDisposable
{
    private readonly StorageFixture _storage;
    private readonly Backend _backend;
    private readonly string _place;
    private readonly TempShareFolder _laptop = new();
    private readonly TempShareFolder _server = new();
    private readonly TempShareFolder _work = new();
    private readonly string _name = "mcpcli-" + Guid.NewGuid().ToString("N")[..12];

    protected McpFlowCliTests(StorageFixture storage, Backend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _storage = storage;
        _backend = backend;
        _place = backend.NewPlace();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheConnector_Should_Share_Pull_Push_Clone_AndSync_OnRealStorage()
    {
        _laptop.WriteFile("scripts/backup.sql", "SELECT 1;\n").WriteFile("readme.md", "# scripts\n");
        await using McpProcess mcp = await StartAsync();
        try
        {
            // A folder uploaded as a new share; a second machine pulls it with the command the tool gave.
            JsonElement shared = await mcp.OkToTheEndAsync("share_folder", new JsonObject { ["folder"] = _laptop.Path, ["name"] = _name });
            shared.GetProperty("created").GetBoolean().ShouldBeTrue(shared.ToString());
            shared.GetProperty("sync").GetProperty("uploaded").GetProperty("files").GetInt32().ShouldBe(2);
            string pull = shared.GetProperty("serverCommands")[0].GetString()!;
            pull.ShouldBe($"mysync pull {_name}");
            await OkAsync(_server.Path, pull.Split(' ')[1..]);
            _server.ReadText("scripts/backup.sql").ShouldBe("SELECT 1;\n");

            // That machine pushes its logs; list_pushes shows the push, pull with latest brings it into an allowed folder, and a line is found in it.
            _server.WriteFile("logs/app.log", "started\nERROR disk full on /var\nstopped\n");
            await OkAsync(_server.Path, "push", _name, "logs", "--host", "srv01");
            JsonElement pushes = await mcp.OkAsync("list_pushes", new JsonObject { ["share"] = _name });
            pushes.GetProperty("pushes").EnumerateArray().ShouldHaveSingleItem().GetProperty("host").GetString().ShouldBe("srv01");
            string pulled = Path.Combine(_work.Path, "pulled");
            JsonElement fetched = await mcp.OkToTheEndAsync("pull", new JsonObject { ["share"] = _name, ["latest"] = true, ["to"] = pulled });
            fetched.GetProperty("downloaded").GetProperty("files").GetInt32().ShouldBe(2, fetched.ToString()); // app.log and the push record, _mysync-push.json
            JsonElement found = await mcp.OkAsync("search_local_text", new JsonObject { ["path"] = pulled, ["pattern"] = "disk full" });
            JsonElement match = found.GetProperty("matches").EnumerateArray().ShouldHaveSingleItem();
            match.GetProperty("line").GetInt64().ShouldBe(2);
            match.GetProperty("file").GetString().ShouldEndWith("app.log");

            // A clone, a file changed on both sides: sync_folder reports the conflict with its commands and leaves both versions.
            string copy = Path.Combine(_work.Path, "copy");
            await mcp.OkToTheEndAsync("clone_share", new JsonObject { ["share"] = _name, ["folder"] = copy });
            (await File.ReadAllTextAsync(Path.Combine(copy, "readme.md"), Ct)).ShouldBe("# scripts\n");
            _laptop.WriteFile("readme.md", "# scripts (laptop)\n");
            await OkAsync(_laptop.Path, "sync");
            await File.WriteAllTextAsync(Path.Combine(copy, "readme.md"), "# scripts (copy)\n", Ct);
            JsonElement synced = await mcp.OkToTheEndAsync("sync_folder", new JsonObject { ["folder"] = copy });
            synced.GetProperty("exitCode").GetInt32().ShouldBe(3, synced.ToString());
            synced.GetProperty("sync").GetProperty("conflicts").GetArrayLength().ShouldBe(1);
            JsonElement commands = synced.GetProperty("conflictCommands").EnumerateArray().ShouldHaveSingleItem();
            commands.GetProperty("path").GetString().ShouldBe("readme.md");
            commands.GetProperty("keepLocal").GetString().ShouldBe("mysync resolve readme.md --keep local");
            (await File.ReadAllTextAsync(Path.Combine(copy, "readme.md"), Ct)).ShouldBe("# scripts (copy)\n");

            (await mcp.CloseAsync()).ShouldBe(0, mcp.Process.ToString());
            mcp.Process.StdOut.ShouldAllBe(line => line.StartsWith('{'));
        }
        finally
        {
            await RemoveFromS3Async(_name);
        }
    }

    [Fact]
    public async Task ATransferOutlivingTheWait_Should_BePolledWithJobStatus()
    {
        // Big and random (nothing to compress), with the wait cut to a second: a job comes back, then its report.
        byte[] big = new byte[128 * 1024 * 1024];
        System.Security.Cryptography.RandomNumberGenerator.Fill(big);
        await File.WriteAllBytesAsync(Path.Combine(_laptop.Path, "big.bin"), big, Ct);
        await using McpProcess mcp = await StartAsync("--job-wait", "1");
        try
        {
            JsonElement started = await mcp.OkAsync("share_folder", new JsonObject { ["folder"] = _laptop.Path, ["name"] = _name }, progressToken: "upload-1");
            started.GetProperty("state").GetString().ShouldBe("running", started.ToString());
            string job = started.GetProperty("job").GetString()!;

            JsonElement status;
            do
            {
                status = await mcp.OkAsync("job_status", new JsonObject { ["job"] = job, ["wait_seconds"] = 30 });
            }
            while (status.GetProperty("state").GetString() == "running");

            status.GetProperty("state").GetString().ShouldBe("finished", status.ToString());
            status.GetProperty("result").GetProperty("sync").GetProperty("uploaded").GetProperty("bytes").GetInt64().ShouldBe(big.Length);
            (await mcp.OkAsync("list_jobs", [])).GetProperty("jobs").EnumerateArray().ShouldContain(j => j.GetProperty("job").GetString() == job);

            await OkAsync(_server.Path, "clone", _name, "again");
            (await File.ReadAllBytesAsync(Path.Combine(_server.Path, "again", "big.bin"), Ct)).ShouldBe(big);
        }
        finally
        {
            await RemoveFromS3Async(_name);
        }
    }

    [Fact]
    public async Task NotesKeys_AndDeleteShare_Should_Work_AndKeepTheValueOutOfTheConversation()
    {
        const string value = "mcp-e2e-v4lue-never-shown";
        _laptop.WriteFile("readme.md", "# readme\n");
        await OkAsync(_laptop.Path, "init", "--name", _name);
        try
        {
            await OkAsync(_laptop.Path, "sync");
            await using McpProcess mcp = await StartAsync("--verbose");

            JsonElement note = await mcp.OkAsync("notes_add", new JsonObject { ["share"] = _name, ["text"] = "Deployed build 412 from Claude." });
            JsonElement notes = await JsonAsync(_server.Path, "notes", "--share", _name, "--json");
            notes.GetProperty("notes").EnumerateArray().ShouldHaveSingleItem().GetProperty("id").GetString().ShouldBe(note.GetProperty("id").GetString());
            await mcp.OkAsync("notes_delete", new JsonObject { ["share"] = _name, ["id"] = note.GetProperty("shortId").GetString() });

            (await mcp.OkAsync("kv_set", new JsonObject { ["share"] = _name, ["key"] = "DB_PASSWORD", ["value"] = value })).GetProperty("key").GetString().ShouldBe("DB_PASSWORD");
            (await mcp.OkAsync("kv_list", new JsonObject { ["share"] = _name })).GetProperty("keys").EnumerateArray().ShouldHaveSingleItem().GetProperty("key").GetString().ShouldBe("DB_PASSWORD");
            (await mcp.CallAsync("kv_get", new JsonObject { ["share"] = _name, ["key"] = "DB_PASSWORD" })).Content.GetProperty("error").GetProperty("code").GetString().ShouldBe("Mcp.SecretValuesOff");
            CliResult got = await CliProcess.RunAsync(_server.Path, _backend.Settings(_place), "kv", "get", "DB_PASSWORD", "--share", _name);
            got.StdOut.ShouldBe(value);
            await mcp.OkAsync("kv_delete", new JsonObject { ["share"] = _name, ["key"] = "DB_PASSWORD" });

            (await mcp.CallAsync("delete_share", new JsonObject { ["name"] = _name, ["confirm_name"] = _name + "x" })).IsError.ShouldBeTrue();
            JsonElement deleted = await mcp.OkAsync("delete_share", new JsonObject { ["name"] = _name, ["confirm_name"] = _name });
            deleted.GetProperty("namesFreed").EnumerateArray().Select(n => n.GetString()).ShouldBe([_name]);
            (await CliProcess.RunAsync(_server.Path, _backend.Settings(_place), "info", _name)).ExitCode.ShouldBe(8);

            (await mcp.CloseAsync()).ShouldBe(0);
            mcp.Process.StdOut.ShouldAllBe(line => !line.Contains(value, StringComparison.Ordinal));
            mcp.Process.StdErr.ShouldNotContain(value);
        }
        finally
        {
            await RemoveFromS3Async(_name);
        }
    }

    public void Dispose()
    {
        _laptop.Dispose();
        _server.Dispose();
        _work.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The connector as a client starts it: in the work folder, the laptop's folder and the work folder allowed.</summary>
    private Task<McpProcess> StartAsync(params string[] more) =>
        McpProcess.StartAsync(_work.Path, _backend.Settings(_place), ["--allow", _laptop.Path, "--allow", _work.Path, .. more]);

    private async Task OkAsync(string folder, params string[] arguments)
    {
        CliResult result = await CliProcess.RunAsync(folder, _backend.Settings(_place), arguments);
        result.ExitCode.ShouldBe(0, result.ToString());
    }

    private async Task<JsonElement> JsonAsync(string folder, params string[] arguments)
    {
        CliResult result = await CliProcess.RunAsync(folder, _backend.Settings(_place), arguments);
        result.ExitCode.ShouldBe(0, result.ToString());
        using var json = JsonDocument.Parse(result.StdOut);
        return json.RootElement.Clone();
    }

    // The CLI writes at the bucket's root on S3: remove these shares and names (a container per test on Azure goes with the run).
    private async Task RemoveFromS3Async(params string[] names)
    {
        if (_backend is not S3Backend)
        {
            return;
        }

        foreach (string name in names)
        {
            List<Amazon.S3.Model.S3Object> keys = await _storage.S3Storage.ListAsync($"aliases/{name}");
            CliResult info = await CliProcess.RunAsync(_laptop.Path, _backend.Settings(_place), "info", name, "--json");
            if (info.ExitCode == 0)
            {
                using var json = JsonDocument.Parse(info.StdOut);
                keys.AddRange(await _storage.S3Storage.ListAsync($"shares/{json.RootElement.GetProperty("shareId").GetString()}/"));
            }

            if (keys.Count > 0)
            {
                await _storage.S3Storage.DeleteAsync(_storage.S3Storage.Bucket, keys);
            }
        }
    }
}
