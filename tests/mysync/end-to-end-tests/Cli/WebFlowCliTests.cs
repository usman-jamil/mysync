using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MySync.Domain.State;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary><c>mysync web</c> on real Azure storage.</summary>
public sealed class AzureWebFlowCliTests(StorageFixture storage) : WebFlowCliTests(storage, storage.Azure);

/// <summary>The same on a real S3 bucket (at the bucket's root, as the CLI has no test prefix; removed afterwards).</summary>
public sealed class S3WebFlowCliTests(StorageFixture storage) : WebFlowCliTests(storage, storage.S3);

/// <summary>
/// <c>mysync web</c> as people use it (CLAUDE.md §10g): the built binary started with <c>--no-open</c>, its
/// printed link opened by an <see cref="HttpClient"/> playing the page, and the API driven through
/// everything the TUI does: rescan, sync with events, a file another machine added (downloaded as the
/// share's version before any sync), a conflict (its diff, then resolved), a push to another share that
/// a third machine pulls, notes, a publication, Quit and Ctrl+C. Written once, run once per provider.
/// </summary>
public abstract class WebFlowCliTests : IDisposable
{
    private readonly StorageFixture _storage;
    private readonly Backend _backend;
    private readonly string _place;
    private readonly TempShareFolder _a = new();
    private readonly TempShareFolder _b = new();
    private readonly TempShareFolder _c = new();
    private readonly string _name = "webcli-" + Guid.NewGuid().ToString("N")[..12];

    protected WebFlowCliTests(StorageFixture storage, Backend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _storage = storage;
        _backend = backend;
        _place = backend.NewPlace();
    }

    private static readonly string[] ConflictedPath = ["config/app.yml"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Copy => Path.Combine(_b.Path, "copy");

    [Fact]
    public async Task TheBrowserInterface_Should_DoWhatTheTuiDoes_OnRealStorage()
    {
        _a.WriteFile("config/app.yml", "port: 80\n").WriteFile("docs/readme.md", "# readme\n");
        await OkAsync(_a.Path, "init", "--name", _name);
        try
        {
            await OkAsync(_a.Path, "sync");
            await OkAsync(_b.Path, "clone", _name, "copy");

            await using var web = RunningCli.Start(Copy, _backend.Settings(_place), "web", "--no-open");
            (await web.NextLineAsync()).ShouldBe($"mysync web · {_name}", web.ToString());
            string url = (await web.NextLineAsync())["  Open:  ".Length..];
            (await web.NextLineAsync()).ShouldBe("  Press Ctrl+C to stop.");

            using WebPage page = await WebPage.OpenAsync(url);
            await using WebEvents events = await page.EventsAsync();

            // The automatic first rescan: everything synced.
            JsonElement state = await SettledAsync(page, s => WebPage.StatusOf(s, "docs/readme.md") == "synced");
            state.GetProperty("share").GetProperty("shareName").GetString().ShouldBe(_name);
            state.GetProperty("status").GetProperty("names").EnumerateArray().Select(n => n.GetString()).ShouldBe([_name]);

            // Files added here: new-here after Rescan; Sync uploads them, with its events.
            _b.WriteFile("copy/docs/runbook.md", "restart it\n").WriteFile("copy/logs/app.log", "line 1\n");
            await page.PostOkAsync("/api/rescan");
            await SettledAsync(page, s => WebPage.StatusOf(s, "docs/runbook.md") == "new-here");
            await page.PostOkAsync("/api/sync", new { });
            JsonElement synced = await events.JobFinishedAsync("sync");
            synced.GetProperty("sync").GetProperty("uploaded").GetProperty("files").GetInt32().ShouldBe(2);
            events.Seen.ShouldContain(e => e.Type == "phase");
            events.Seen.ShouldContain(e => e.Type == "planned");
            await OkAsync(_a.Path, "sync");
            _a.ReadText("docs/runbook.md").ShouldBe("restart it\n");

            // Another machine's CLI sync adds a file: new-in-share after Rescan, its exact bytes downloadable before any sync, then synced down.
            byte[] added = [0, 1, 2, 255, 13, 10, .. Encoding.UTF8.GetBytes("é\n")];
            await File.WriteAllBytesAsync(Path.Combine(_a.Path, "config", "added.bin"), added, Ct);
            await OkAsync(_a.Path, "sync");
            await SettledAsync(page, s => WebPage.StatusOf(s, "docs/runbook.md") == "synced"); // the rescan after the sync is done
            await page.PostOkAsync("/api/rescan");
            await SettledAsync(page, s => WebPage.StatusOf(s, "config/added.bin") == "new-in-share");
            (await page.DownloadAsync("config/added.bin")).ShouldBe(added);
            File.Exists(Path.Combine(Copy, "config", "added.bin")).ShouldBeFalse(); // a download is not a sync
            await page.PostOkAsync("/api/sync", new { });
            (await events.JobFinishedAsync("sync")).GetProperty("sync").GetProperty("downloaded").GetProperty("files").GetInt32().ShouldBe(1);
            (await File.ReadAllBytesAsync(Path.Combine(Copy, "config", "added.bin"), Ct)).ShouldBe(added);

            // A conflict: found by Rescan, recorded by Sync, its diff read, then resolved keeping this folder's version.
            _a.WriteFile("config/app.yml", "port: 8080 (laptop)\n");
            await OkAsync(_a.Path, "sync");
            await SettledAsync(page, s => WebPage.StatusOf(s, "config/added.bin") == "synced");
            _b.WriteFile("copy/config/app.yml", "port: 9090 (web)\n");
            await page.PostOkAsync("/api/rescan");
            await SettledAsync(page, s => WebPage.StatusOf(s, "config/app.yml") == "conflict");
            await page.PostOkAsync("/api/sync", new { });
            (await events.JobFinishedAsync("sync")).GetProperty("sync").GetProperty("conflicts").GetArrayLength().ShouldBe(1);
            state = await SettledAsync(page, s => WebPage.Entry(s, "config/app.yml")?.GetProperty("recorded").GetBoolean() == true);
            state.GetProperty("status").GetProperty("conflictDetails").GetArrayLength().ShouldBe(1);
            JsonElement diff = await page.GetJsonAsync("/api/diff?path=config%2Fapp.yml");
            JsonElement section = diff.GetProperty("items")[0].GetProperty("sections")[0];
            section.GetProperty("outcome").GetString().ShouldBe("text");
            section.GetProperty("hunks")[0].GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("text").GetString())
                .ShouldBe(["port: 9090 (web)", "port: 8080 (laptop)"], ignoreOrder: true);
            await page.PostOkAsync("/api/resolve", new { paths = ConflictedPath, all = false, keep = "local" });
            (await events.JobFinishedAsync("resolve")).GetProperty("sync").GetProperty("resolved").EnumerateArray().Select(p => p.GetString()).ShouldBe(["config/app.yml"]);
            await OkAsync(_a.Path, "sync");
            _a.ReadText("config/app.yml").ShouldBe("port: 9090 (web)\n");

            // A folder pushed to a second share (created): the report carries the hand-off, and a third machine runs it.
            await SettledAsync(page, s => WebPage.StatusOf(s, "config/app.yml") == "synced");
            await page.PostOkAsync("/api/push", new { path = "docs", share = _name + "-logs", create = true });
            JsonElement push = (await events.JobFinishedAsync("push")).GetProperty("push");
            push.GetProperty("created").GetBoolean().ShouldBeTrue();
            string pull = push.GetProperty("pullCommand").GetString()!;
            pull.ShouldBe($"mysync pull {_name}-logs");
            push.GetProperty("deleteCommand").GetString().ShouldBe($"mysync delete {_name}-logs --yes");
            await OkAsync(_c.Path, pull.Split(' ')[1..]);
            string pulled = Directory.EnumerateFiles(_c.Path, "runbook.md", SearchOption.AllDirectories).ShouldHaveSingleItem();
            (await File.ReadAllTextAsync(pulled, Ct)).ShouldBe("restart it\n");
            await page.PostRefusedAsync("/api/push", new { path = "docs", share = _name, create = false }, "Session.PushToOwnShare");

            // A note: added, listed, seen by another machine's CLI, deleted.
            JsonElement note = (await page.PostOkAsync("/api/notes", new { text = "Deployed from the browser" })).GetProperty("note");
            (await page.GetJsonAsync("/api/notes")).GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("text").GetString()).ShouldBe(["Deployed from the browser"]);
            JsonElement notes = await JsonAsync(_a.Path, "notes", "--json");
            notes.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("id").GetString()).ShouldBe([note.GetProperty("id").GetString()]);
            await page.PostOkAsync("/api/notes/delete", new { id = note.GetProperty("shortId").GetString() });
            (await JsonAsync(_a.Path, "notes", "--json")).GetProperty("total").GetInt32().ShouldBe(0);

            // Quit: exit 0, the lock gone, three lines on stdout and no token on stderr.
            await page.PostOkAsync("/api/quit");
            (await web.WaitForExitAsync()).ShouldBe(0, web.ToString());
            web.StdOut.Count.ShouldBe(3);
            web.StdErr.ShouldNotContain(new Uri(url).Query[3..]);
            File.Exists(Path.Combine(Copy, StateFileNames.InterfaceLock)).ShouldBeFalse();
        }
        finally
        {
            await RemoveFromS3Async(_name, _name + "-logs");
        }
    }

    [Fact]
    public async Task APublication_Should_BeMade_Listed_AndTakenDown_FromThePage()
    {
        _ = _backend.PublishBaseUrl; // skips (or fails) without a publishing account or bucket
        _a.WriteFile("report.md", "# Q3\n");
        await OkAsync(_a.Path, "init", "--name", _name);
        try
        {
            await OkAsync(_a.Path, "sync");
            Dictionary<string, string?> settings = new(_backend.Settings(_place));
            foreach ((string key, string? value) in _backend.PublishSettings())
            {
                settings[key] = value;
            }

            await using var web = RunningCli.Start(_a.Path, settings, "web", "--no-open");
            await web.NextLineAsync();
            string url = (await web.NextLineAsync())["  Open:  ".Length..];
            using WebPage page = await WebPage.OpenAsync(url);
            await using WebEvents events = await page.EventsAsync();
            await SettledAsync(page, s => WebPage.StatusOf(s, "report.md") == "synced");

            await page.PostOkAsync("/api/publish", new { title = "Q3 from the browser" });
            JsonElement published = (await events.JobFinishedAsync("publish")).GetProperty("publish");
            published.GetProperty("verified").GetBoolean().ShouldBeTrue(published.ToString());
            string publishId = published.GetProperty("publishId").GetString()!;
            string link = published.GetProperty("url").GetString()!;

            JsonElement listed = (await page.GetJsonAsync("/api/publications")).GetProperty("publications").EnumerateArray().ShouldHaveSingleItem();
            listed.GetProperty("id").GetString().ShouldBe(publishId);
            listed.GetProperty("status").GetString().ShouldBe("published");
            listed.GetProperty("url").GetString().ShouldBe(link);

            await page.PostOkAsync("/api/unpublish", new { publishId });
            (await events.JobFinishedAsync("unpublish")).GetProperty("unpublish").GetProperty("publishId").GetString().ShouldBe(publishId);
            (await page.GetJsonAsync("/api/publications")).GetProperty("publications").GetArrayLength().ShouldBe(0);
            (await _backend.ListPublishedAsync($"p/{publishId}/")).ShouldBeEmpty();

            await page.PostOkAsync("/api/quit");
            (await web.WaitForExitAsync()).ShouldBe(0, web.ToString());
        }
        finally
        {
            await RemoveFromS3Async(_name);
        }
    }

    [Fact]
    public async Task CtrlC_DuringASync_Should_CancelItSafely_AndExitZero()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Signals are sent with kill.");
        _a.WriteFile("readme.md", "# readme\n");
        await OkAsync(_a.Path, "init", "--name", _name);
        try
        {
            await OkAsync(_a.Path, "sync");

            // Big and random (nothing to compress): the upload is still running when Ctrl+C arrives.
            byte[] big = new byte[96 * 1024 * 1024];
            System.Security.Cryptography.RandomNumberGenerator.Fill(big);
            await File.WriteAllBytesAsync(Path.Combine(_a.Path, "big.bin"), big, Ct);

            await using var web = RunningCli.Start(_a.Path, _backend.Settings(_place), "web", "--no-open");
            await web.NextLineAsync();
            string url = (await web.NextLineAsync())["  Open:  ".Length..];
            using WebPage page = await WebPage.OpenAsync(url);
            await using WebEvents events = await page.EventsAsync();
            await SettledAsync(page, s => WebPage.StatusOf(s, "big.bin") == "new-here");

            await page.PostOkAsync("/api/sync", new { });
            while ((await events.NextAsync(TimeSpan.FromMinutes(1))).Type != "progress")
            {
                // until bytes are moving
            }

            await web.SignalAsync("INT");

            (await web.WaitForExitAsync()).ShouldBe(0, web.ToString());
            File.Exists(Path.Combine(_a.Path, StateFileNames.InterfaceLock)).ShouldBeFalse();

            // Nothing half-done: the folder's state still reads, and a sync now finishes the upload.
            JsonElement synced = await JsonAsync(_a.Path, "sync", "--json");
            synced.GetProperty("exitCode").GetInt32().ShouldBe(0);
            await OkAsync(_c.Path, "clone", _name, "again");
            (await File.ReadAllBytesAsync(Path.Combine(_c.Path, "again", "big.bin"), Ct)).ShouldBe(big);
        }
        finally
        {
            await RemoveFromS3Async(_name);
        }
    }

    public void Dispose()
    {
        _a.Dispose();
        _b.Dispose();
        _c.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The state once no job runs and <paramref name="until"/> holds.</summary>
    private static async Task<JsonElement> SettledAsync(WebPage page, Func<JsonElement, bool> until)
    {
        var waited = Stopwatch.StartNew();
        JsonElement state;
        do
        {
            state = await page.StateAsync();
            if (state.GetProperty("running").ValueKind == JsonValueKind.Null
                && state.GetProperty("status").ValueKind == JsonValueKind.Object
                && until(state))
            {
                return state;
            }

            await Task.Delay(250, Ct);
        }
        while (waited.Elapsed < TimeSpan.FromMinutes(3));

        throw new ShouldAssertException($"The page's state never got there:\n{state}");
    }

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
            CliResult info = await CliProcess.RunAsync(_a.Path, _backend.Settings(_place), "info", name, "--json");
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
