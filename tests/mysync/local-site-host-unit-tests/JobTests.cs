using System.Net;
using System.Text.Json;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.LocalSiteHost.UnitTests;

/// <summary>
/// The page loads read-only, and every job starts the right session call, one at a time, followed
/// through the events (CLAUDE.md §10g).
/// </summary>
public sealed class JobTests : IAsyncLifetime
{
    private readonly WebWorld _world = new();
    private WebMachine _laptop = null!;
    private SiteHarness _site = null!;

    public async ValueTask InitializeAsync()
    {
        _laptop = _world.Machine("laptop");
        _laptop.Write("docs/readme.md", "hello").Write("deploy/run.sh", "echo run");
        await _laptop.CreateAsync("app-config");
        _site = await SiteHarness.StartAsync(_laptop);
    }

    public ValueTask DisposeAsync() => _site.DisposeAsync();

    private async Task RescanAsync()
    {
        _laptop.Session.Rescan().IsSuccess.ShouldBeTrue();
        await _laptop.Session.WhenIdleAsync();
    }

    [Fact]
    public async Task LoadingThePage_Should_ScanNothing_ReadNoStorage_AndWriteNothing()
    {
        await RescanAsync();
        (int manifests, int objects, int writes, int scans, int notes) before = Counters();

        using (HttpResponseMessage index = await _site.GetAsync("/"))
        using (HttpResponseMessage script = await _site.GetAsync("/assets/app.js"))
        {
            index.StatusCode.ShouldBe(HttpStatusCode.OK);
            script.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        JsonElement state = await _site.GetJsonAsync("/api/state");
        await using (EventStream events = await _site.EventsAsync())
        {
            (await events.NextAsync()).Type.ShouldBe("snapshot");
        }

        state.GetProperty("status").GetProperty("entries").GetArrayLength().ShouldBeGreaterThan(0);
        state.GetProperty("running").ValueKind.ShouldBe(JsonValueKind.Null);
        _laptop.Session.Running.ShouldBeNull();
        Counters().ShouldBe(before);
    }

    [Fact]
    public async Task TheState_Should_CarryTheShareAndTheStatus()
    {
        await RescanAsync();

        JsonElement state = await _site.GetJsonAsync("/api/state");

        JsonElement share = state.GetProperty("share");
        share.GetProperty("shareName").GetString().ShouldBe("app-config");
        share.GetProperty("folderPath").GetString().ShouldBe(_laptop.Folder.RootPath);
        share.GetProperty("mysyncVersion").GetString().ShouldBe("1.2.3-test");
        JsonElement status = state.GetProperty("status");
        status.GetProperty("headRevision").GetInt64().ShouldBe(2);
        status.GetProperty("storage").GetProperty("container").GetString().ShouldBe("mysync");
        status.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("path").GetString())
            .ShouldContain("docs/readme.md");
    }

    [Fact]
    public async Task Rescan_Should_RunTheSessionsRescan_AndReportThroughEvents()
    {
        await using EventStream events = await _site.EventsAsync();
        (await events.NextAsync()).Type.ShouldBe("snapshot");
        _laptop.Write("notes.txt", "new here");

        using HttpResponseMessage started = await _site.PostAsync("/api/rescan");

        started.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        SiteEvent first = await events.NextAsync("job");
        first.Kind().ShouldBe("started");
        first.Data.GetProperty("job").GetProperty("kind").GetString().ShouldBe("rescan");
        SiteEvent finished = await events.JobEndedAsync("rescan");
        finished.Kind().ShouldBe("finished");
        finished.Data.GetProperty("result").GetProperty("status").GetProperty("entries").EnumerateArray()
            .Single(entry => entry.GetProperty("path").GetString() == "notes.txt")
            .GetProperty("status").GetString().ShouldBe("new-here");
    }

    [Fact]
    public async Task Sync_Should_UploadWhatChangedHere_WithEventsInOrder()
    {
        await RescanAsync();
        _laptop.Write("docs/new.md", "a new file");
        await using EventStream events = await _site.EventsAsync();
        (await events.NextAsync()).Type.ShouldBe("snapshot");

        using HttpResponseMessage started = await _site.PostAsync("/api/sync", "{\"allowMassDelete\":false,\"noDelete\":false}");

        started.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        List<string> seen = [];
        SiteEvent next;
        do
        {
            next = await events.NextAsync();
            seen.Add(next.Type == "job" ? $"job:{next.Kind()}:{next.Data.GetProperty("job").GetProperty("kind").GetString()}" : next.Type);
        }
        while (!(next.Type == "job" && next.Kind() == "finished" && next.Data.GetProperty("job").GetProperty("kind").GetString() == "sync"));

        seen[0].ShouldBe("job:started:sync");
        seen.ShouldContain("phase");
        seen.IndexOf("planned").ShouldBeLessThan(seen.IndexOf("file-finished"));
        seen[^1].ShouldBe("job:finished:sync");
        next.Data.GetProperty("result").GetProperty("sync").GetProperty("uploaded").GetProperty("files").GetInt32().ShouldBe(1);
        _world.Store.BlobNames.ShouldContain(name => name.EndsWith(ManifestBuilder.HashOf("a new file").Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASecondJob_WhileOneRuns_Should_Be409_AndCancel_Should_StopIt()
    {
        (TaskCompletionSource started, TaskCompletionSource release) = await HoldASyncMidDownloadAsync();
        await using EventStream events = await _site.EventsAsync();
        (await events.NextAsync()).Type.ShouldBe("snapshot");

        using HttpResponseMessage sync = await _site.PostAsync("/api/sync");
        sync.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        foreach ((string path, string? body) in new (string, string?)[] { ("/api/rescan", null), ("/api/sync", null), ("/api/publish", null), ("/api/push", "{\"path\":\"deploy\",\"share\":\"logs\",\"create\":true}") })
        {
            using HttpResponseMessage busy = await _site.PostAsync(path, body);
            busy.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await busy.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("Session.Busy");
        }

        using HttpResponseMessage cancel = await _site.PostAsync("/api/cancel");
        cancel.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await events.JobEndedAsync("sync")).Kind().ShouldBe("cancelled");
        release.TrySetResult();
    }

    [Fact]
    public async Task AReload_DuringASync_Should_ShowTheJobAndItsProgress_AndStartNothing()
    {
        (TaskCompletionSource started, TaskCompletionSource release) = await HoldASyncMidDownloadAsync();
        using HttpResponseMessage sync = await _site.PostAsync("/api/sync");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        (int manifests, int objects, int writes, int scans, int notes) before = Counters();

        JsonElement state = await _site.GetJsonAsync("/api/state");
        await using EventStream second = await _site.EventsAsync();
        SiteEvent snapshot = await second.NextAsync();

        JsonElement running = state.GetProperty("running");
        running.GetProperty("job").GetProperty("kind").GetString().ShouldBe("sync");
        running.GetProperty("phase").GetString().ShouldBe("downloading");
        running.GetProperty("download").GetProperty("files").GetInt32().ShouldBe(1);
        snapshot.Type.ShouldBe("snapshot");
        snapshot.Data.GetProperty("running").GetProperty("job").GetProperty("kind").GetString().ShouldBe("sync");
        Counters().ShouldBe(before);
        release.TrySetResult();
        await _laptop.Session.WhenIdleAsync();
        (await _site.GetJsonAsync("/api/state")).GetProperty("last").GetProperty("outcome").GetString().ShouldBe("finished");
    }

    [Fact]
    public async Task Resolve_Should_DecideARecordedConflict()
    {
        WebMachine server = _world.Machine("server");
        await server.CloneAsync("app-config");
        server.Write("docs/readme.md", "theirs");
        await server.SyncAsync();
        _laptop.Write("docs/readme.md", "mine");
        await using EventStream events = await _site.EventsAsync();
        using (HttpResponseMessage sync = await _site.PostAsync("/api/sync"))
        {
            sync.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        SiteEvent synced = await events.JobEndedAsync("sync");
        synced.Data.GetProperty("result").GetProperty("sync").GetProperty("conflicts")[0].GetProperty("path").GetString().ShouldBe("docs/readme.md");
        await _laptop.Session.WhenIdleAsync();

        // Both sides, for the conflicts screen: yours (4 bytes) and theirs (6 bytes, who and which revision).
        JsonElement detail = (await _site.GetJsonAsync("/api/state")).GetProperty("status").GetProperty("conflictDetails").EnumerateArray().Single();
        detail.GetProperty("path").GetString().ShouldBe("docs/readme.md");
        detail.GetProperty("kind").GetString().ShouldBe("modify/modify");
        detail.GetProperty("local").GetProperty("type").GetString().ShouldBe("file");
        detail.GetProperty("local").GetProperty("size").GetInt64().ShouldBe(4);
        detail.GetProperty("remote").GetProperty("size").GetInt64().ShouldBe(6);
        detail.GetProperty("remoteUpdatedBy").GetString()!.ShouldContain("server");
        detail.GetProperty("remoteRevision").GetInt64().ShouldBeGreaterThan(1);

        using HttpResponseMessage resolve = await _site.PostAsync("/api/resolve", "{\"paths\":[\"docs/readme.md\"],\"keep\":\"local\"}");

        resolve.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        SiteEvent resolved = await events.JobEndedAsync("resolve");
        resolved.Kind().ShouldBe("finished");
        resolved.Data.GetProperty("result").GetProperty("sync").GetProperty("resolved").EnumerateArray().Select(path => path.GetString()).ShouldBe(["docs/readme.md"]);
    }

    [Theory]
    [InlineData("{\"paths\":[\"a\"],\"keep\":\"both\"}")]
    [InlineData("{\"paths\":[\"a\"],\"all\":true,\"keep\":\"local\"}")]
    [InlineData("{\"keep\":\"local\"}")]
    [InlineData("{\"all\":true}")]
    public async Task AResolve_OfTheWrongShape_Should_Be400(string body)
    {
        using HttpResponseMessage response = await _site.PostAsync("/api/resolve", body);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        _laptop.Session.Running.ShouldBeNull();
    }

    [Fact]
    public async Task Push_Should_RunThePush_AndCarryTheHandOffCommands()
    {
        await using EventStream events = await _site.EventsAsync();

        using HttpResponseMessage started = await _site.PostAsync("/api/push", "{\"path\":\"deploy\",\"share\":\"server-logs\",\"create\":true}");

        started.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        SiteEvent finished = await events.JobEndedAsync("push");
        finished.Kind().ShouldBe("finished", finished.Data.ToString());
        JsonElement push = finished.Data.GetProperty("result").GetProperty("push");
        push.GetProperty("created").GetBoolean().ShouldBeTrue();
        push.GetProperty("pullCommand").GetString().ShouldBe("mysync pull server-logs");
        push.GetProperty("deleteCommand").GetString().ShouldBe("mysync delete server-logs --yes");
    }

    [Fact]
    public async Task APushToTheFoldersOwnShare_Should_BeRefused()
    {
        await RescanAsync();

        using HttpResponseMessage response = await _site.PostAsync("/api/push", "{\"path\":\"deploy\",\"share\":\"app-config\",\"create\":false}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("Session.PushToOwnShare");
    }

    [Fact]
    public async Task PublishAndUnpublish_Should_RunTheirJobs_AndTellOtherPages()
    {
        await RescanAsync();
        await using EventStream events = await _site.EventsAsync();
        await using EventStream otherTab = await _site.EventsAsync();

        using (HttpResponseMessage started = await _site.PostAsync("/api/publish", "{\"title\":\"Q3\"}"))
        {
            started.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        SiteEvent published = await events.JobEndedAsync("publish");
        published.Kind().ShouldBe("finished", published.Data.ToString());
        string publishId = published.Data.GetProperty("result").GetProperty("publish").GetProperty("publishId").GetString()!;
        (await otherTab.NextAsync("publications-changed")).Data.GetProperty("what").GetString().ShouldBe("publications");

        JsonElement list = await _site.GetJsonAsync("/api/publications");
        JsonElement record = list.GetProperty("publications").EnumerateArray().Single();
        record.GetProperty("id").GetString().ShouldBe(publishId);
        record.GetProperty("title").GetString().ShouldBe("Q3");
        record.GetProperty("status").GetString().ShouldBe("published");
        record.GetProperty("shellCommand").GetString().ShouldNotBeNullOrEmpty();

        using (HttpResponseMessage unpublish = await _site.PostAsync("/api/unpublish", $"{{\"publishId\":\"{publishId}\"}}"))
        {
            unpublish.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        (await events.JobEndedAsync("unpublish")).Kind().ShouldBe("finished");
        (await _site.GetJsonAsync("/api/publications")).GetProperty("publications").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Diff_Should_ReturnTheDiffOfOnePath()
    {
        await RescanAsync();
        _laptop.Write("docs/readme.md", "hello\nworld");

        JsonElement diff = await _site.GetJsonAsync("/api/diff?path=docs/readme.md");

        JsonElement item = diff.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("path").GetString().ShouldBe("docs/readme.md");
        item.GetProperty("sections")[0].GetProperty("outcome").GetString().ShouldBe("text");
    }

    [Theory]
    [InlineData("/api/diff?path=../etc/passwd")]
    [InlineData("/api/diff?path=/etc/passwd")]
    [InlineData("/api/diff")]
    public async Task ADiffOfABadPath_Should_Be400(string url)
    {
        using HttpResponseMessage response = await _site.GetAsync(url);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Quit_Should_CancelTheJob_AndAskTheServerToStop()
    {
        (TaskCompletionSource started, TaskCompletionSource release) = await HoldASyncMidDownloadAsync();
        using HttpResponseMessage sync = await _site.PostAsync("/api/sync");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        using HttpResponseMessage quit = await _site.PostAsync("/api/quit");

        quit.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        await _site.Server.QuitRequested.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await _laptop.Session.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        (await _site.GetJsonAsync("/api/state")).GetProperty("last").GetProperty("outcome").GetString().ShouldBe("cancelled");
        release.TrySetResult();
    }

    /// <summary>Another machine adds a file; this one's next sync waits in the middle of downloading it.</summary>
    private async Task<(TaskCompletionSource Started, TaskCompletionSource Release)> HoldASyncMidDownloadAsync()
    {
        WebMachine server = _world.Machine("server");
        await server.CloneAsync("app-config");
        server.Write("incoming.txt", "from the server");
        await server.SyncAsync();
        await RescanAsync();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MySync.Domain.Content.ContentHash held = ManifestBuilder.HashOf("from the server");
        _world.Store.DownloadStream = (hash, bytes) => hash == held ? new HeldStream(bytes, started, release.Task) : new MemoryStream(bytes);
        return (started, release);
    }

    private (int Manifests, int Objects, int Writes, int Scans, int Notes) Counters() =>
        (_world.Store.ManifestReads, _world.Store.ObjectReads, _world.Store.Writes, _laptop.Folder.Scans, _world.Notes.Operations.Count);
}
