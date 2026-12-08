using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using MySync.Domain.Shares;
using MySync.Domain.State;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>
/// The jobs (CLAUDE.md §10h): a transfer answers with its report when it ends within the wait, else with
/// its job, followed with <c>job_status</c>; cancelled with <c>cancel_job</c> or the connector ending, never
/// by a cancelled request; at most four at once and one per folder.
/// </summary>
public sealed class JobTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(200);

    /// <summary>A disk machine with a synced share and one new file whose upload waits at <paramref name="gate"/>.</summary>
    private static async Task<(McpWorld World, McpMachine Laptop, ShareId ShareId)> HeldSync(Gate gate)
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.txt", "a");
        ShareId id = await laptop.CreateAsync("next-wave");
        laptop.Write("b.txt", "bbb");
        laptop.Folder.ReadStream = (_, bytes) => gate.Wrap(bytes);
        return (world, laptop, id);
    }

    private static JsonObject SyncArguments(McpMachine machine) => new() { ["folder"] = machine.Folder.RootPath };

    private static async Task<long> HeadRevision(McpWorld world, ShareId id) =>
        (await world.Store.GetManifestAsync(id, TestContext.Current.CancellationToken)).Value!.Manifest.Revision.Value;

    [Fact]
    public async Task ATransferEndingWithinTheWait_Should_AnswerWithItsReport()
    {
        McpMachine laptop = new McpWorld().DiskMachine("laptop").Write("a.txt", "a");
        await using McpHarness mcp = laptop.Connect();
        await mcp.InitializeAsync();

        JsonElement result = (await mcp.CallAsync("share_folder", new JsonObject { ["folder"] = laptop.Folder.RootPath, ["name"] = "next-wave" })).ShouldSucceed();

        result.GetProperty("command").GetString().ShouldBe("share_folder");
        result.TryGetProperty("job", out _).ShouldBeFalse();
        result.GetProperty("sync").GetProperty("committed").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task ATransferOutlivingTheWait_Should_AnswerWithItsJob_ThenJobStatusGivesTheReport()
    {
        Gate gate = new();
        (McpWorld world, McpMachine laptop, ShareId id) = await HeldSync(gate);
        await using McpHarness mcp = laptop.Connect(options => options with { JobWait = Short });
        await mcp.InitializeAsync();

        JsonElement running = (await mcp.CallAsync("sync_folder", SyncArguments(laptop))).ShouldSucceed();

        running.GetProperty("state").GetString().ShouldBe("running");
        running.GetProperty("tool").GetString().ShouldBe("sync_folder");
        string job = running.GetProperty("job").GetString()!;
        job.ShouldStartWith("job-");
        JsonElement stillRunning = (await mcp.CallAsync("job_status", new JsonObject { ["job"] = job })).ShouldSucceed();
        stillRunning.GetProperty("state").GetString().ShouldBe("running");
        stillRunning.GetProperty("result").ValueKind.ShouldBe(JsonValueKind.Null);

        gate.Open();
        JsonElement finished = (await mcp.CallAsync("job_status", new JsonObject { ["job"] = job, ["wait_seconds"] = 20 })).ShouldSucceed();

        finished.GetProperty("state").GetString().ShouldBe("finished");
        finished.GetProperty("finishedUtc").GetString().ShouldNotBeNull();
        finished.GetProperty("result").GetProperty("command").GetString().ShouldBe("sync_folder");
        finished.GetProperty("result").GetProperty("sync").GetProperty("uploaded").GetProperty("files").GetInt32().ShouldBe(1);
        (await HeadRevision(world, id)).ShouldBe(3);
        JsonElement listed = (await mcp.CallAsync("list_jobs")).ShouldSucceed();
        listed.GetProperty("jobs").EnumerateArray().ShouldHaveSingleItem().GetProperty("state").GetString().ShouldBe("finished");
    }

    [Fact]
    public async Task JobStatusWait_Should_WaitThatLong_WhileTheJobRuns()
    {
        Gate gate = new();
        (_, McpMachine laptop, _) = await HeldSync(gate);
        await using McpHarness mcp = laptop.Connect(options => options with { JobWait = Short });
        await mcp.InitializeAsync();
        string job = (await mcp.CallAsync("sync_folder", SyncArguments(laptop))).ShouldSucceed().GetProperty("job").GetString()!;

        var watch = Stopwatch.StartNew();
        JsonElement status = (await mcp.CallAsync("job_status", new JsonObject { ["job"] = job, ["wait_seconds"] = 1 })).ShouldSucceed();

        watch.Elapsed.ShouldBeGreaterThan(TimeSpan.FromMilliseconds(900));
        status.GetProperty("state").GetString().ShouldBe("running");
        status.GetProperty("progress").GetProperty("phase").GetString().ShouldBe("uploading");
        gate.Open();
    }

    [Fact]
    public async Task ProgressNotifications_Should_BeSent_WhenTheClientSentAToken()
    {
        Gate gate = new();
        (_, McpMachine laptop, _) = await HeldSync(gate);
        await using McpHarness mcp = laptop.Connect(options => options with { JobWait = TimeSpan.FromSeconds(2) });
        await mcp.InitializeAsync();

        JsonElement response = await mcp.RequestAsync("tools/call", new JsonObject
        {
            ["name"] = "sync_folder",
            ["arguments"] = SyncArguments(laptop),
            ["_meta"] = new JsonObject { ["progressToken"] = "sync-1" },
        });

        response.GetProperty("result").GetProperty("structuredContent").GetProperty("state").GetString().ShouldBe("running");
        List<JsonElement> notifications = [.. mcp.Lines.Select(line => JsonDocument.Parse(line).RootElement)
            .Where(message => message.TryGetProperty("method", out JsonElement method) && method.GetString() == "notifications/progress")];
        notifications.ShouldNotBeEmpty();
        notifications.ShouldAllBe(message => message.GetProperty("params").GetProperty("progressToken").GetString() == "sync-1");
        notifications[^1].GetProperty("params").GetProperty("message").GetString()!.ShouldContain("uploading");
        gate.Open();
    }

    [Fact]
    public async Task NoProgressToken_Should_MeanNoNotifications()
    {
        McpMachine laptop = new McpWorld().DiskMachine("laptop").Write("a.txt", "a");
        await using McpHarness mcp = laptop.Connect();
        await mcp.InitializeAsync();

        (await mcp.CallAsync("share_folder", new JsonObject { ["folder"] = laptop.Folder.RootPath, ["name"] = "next-wave" })).ShouldSucceed();

        mcp.Lines.ShouldNotContain(line => line.Contains("notifications/progress", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancelJob_Should_StopTheJob_WithNothingCommitted()
    {
        Gate gate = new();
        (McpWorld world, McpMachine laptop, ShareId id) = await HeldSync(gate);
        await using McpHarness mcp = laptop.Connect(options => options with { JobWait = Short });
        await mcp.InitializeAsync();
        string job = (await mcp.CallAsync("sync_folder", SyncArguments(laptop))).ShouldSucceed().GetProperty("job").GetString()!;
        await gate.WhenReachedAsync();

        JsonElement cancelled = (await mcp.CallAsync("cancel_job", new JsonObject { ["job"] = job })).ShouldSucceed();

        cancelled.GetProperty("state").GetString().ShouldBe("cancelled");
        cancelled.GetProperty("result").GetProperty("error").GetProperty("code").GetString().ShouldBe("Mcp.JobCancelled");
        (await HeadRevision(world, id)).ShouldBe(2);
        laptop.Lock.IsHeld.ShouldBeFalse();
        (await mcp.CallAsync("cancel_job", new JsonObject { ["job"] = job })).ShouldSucceed().GetProperty("state").GetString().ShouldBe("cancelled");
        (await mcp.CallAsync("cancel_job", new JsonObject { ["job"] = "job-00000000" })).ShouldFail("Mcp.JobNotFound");
    }

    [Fact]
    public async Task CancellingTheRequest_Should_StopOnlyTheWaiting_NotTheJob()
    {
        Gate gate = new();
        (McpWorld world, McpMachine laptop, ShareId id) = await HeldSync(gate);
        await using McpHarness mcp = laptop.Connect(options => options with { JobWait = TimeSpan.FromSeconds(30) });
        await mcp.InitializeAsync();

        await mcp.SendLineAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 900,
            ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "sync_folder", ["arguments"] = SyncArguments(laptop) },
        }.ToJsonString());
        await gate.WhenReachedAsync();
        await mcp.SendLineAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "notifications/cancelled",
            ["params"] = new JsonObject { ["requestId"] = 900, ["reason"] = "the person moved on" },
        }.ToJsonString());

        JsonElement job = (await mcp.CallAsync("list_jobs")).ShouldSucceed().GetProperty("jobs").EnumerateArray().ShouldHaveSingleItem();
        job.GetProperty("state").GetString().ShouldBe("running");
        gate.Open();
        JsonElement finished = (await mcp.CallAsync("job_status", new JsonObject { ["job"] = job.GetProperty("job").GetString(), ["wait_seconds"] = 20 })).ShouldSucceed();
        finished.GetProperty("state").GetString().ShouldBe("finished");
        (await HeadRevision(world, id)).ShouldBe(3);
    }

    [Fact]
    public async Task OneFolder_Should_HaveOneJobAtATime()
    {
        Gate gate = new();
        (_, McpMachine laptop, _) = await HeldSync(gate);
        await using McpHarness mcp = laptop.Connect(options => options with { JobWait = Short });
        await mcp.InitializeAsync();
        string first = (await mcp.CallAsync("sync_folder", SyncArguments(laptop))).ShouldSucceed().GetProperty("job").GetString()!;

        ToolResult second = await mcp.CallAsync("share_folder", SyncArguments(laptop));

        second.ShouldFail("Mcp.FolderBusy");
        second.Text.ShouldContain(first);
        gate.Open();
    }

    [Fact]
    public async Task AFolderLockedByAnotherInterface_Should_FailWithTheLockError()
    {
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.txt", "a");
        await laptop.CreateAsync("next-wave");
        await using McpHarness mcp = laptop.Connect();
        await mcp.InitializeAsync();

        await using (laptop.Lock.HoldElsewhere())
        {
            ToolResult locked = await mcp.CallAsync("sync_folder", SyncArguments(laptop));

            locked.ShouldFail("State.FolderLocked");
        }
    }

    [Fact]
    public async Task AFifthTransfer_Should_WaitForOneOfFour()
    {
        Gate gate = new();
        McpWorld world = new();
        McpMachine laptop = world.DiskMachine("laptop").Write("a.txt", "a");
        await laptop.CreateAsync("next-wave");
        laptop.Sources.ReadStream = (_, bytes) => gate.Wrap(bytes);
        await using McpHarness mcp = laptop.Connect(options => options with { JobWait = Short });
        await mcp.InitializeAsync();
        JsonObject Push() => new() { ["share"] = "next-wave", ["paths"] = new JsonArray(laptop.Folder.RootPath + "/a.txt") };

        for (int i = 0; i < 4; i++)
        {
            (await mcp.CallAsync("push", Push())).ShouldSucceed().GetProperty("state").GetString().ShouldBe("running");
        }

        ToolResult fifth = await mcp.CallAsync("push", Push());

        fifth.ShouldFail("Mcp.TooManyJobs");
        gate.Open();
    }

    [Fact]
    public async Task TheConnectorEnding_Should_CancelRunningJobs_LeavingTheFolderAsAfterCtrlC()
    {
        Gate gate = new();
        (McpWorld world, McpMachine laptop, ShareId id) = await HeldSync(gate);
        ShareState before = (await laptop.State.LoadAsync(TestContext.Current.CancellationToken)).Value!;
        McpHarness mcp = laptop.Connect(options => options with { JobWait = Short });
        await using (mcp)
        {
            await mcp.InitializeAsync();
            (await mcp.CallAsync("sync_folder", SyncArguments(laptop))).ShouldSucceed().GetProperty("state").GetString().ShouldBe("running");
            await gate.WhenReachedAsync();

            await mcp.CloseInputAsync();
        }

        mcp.Server.IsCompletedSuccessfully.ShouldBeTrue();
        (await HeadRevision(world, id)).ShouldBe(2);
        laptop.Lock.IsHeld.ShouldBeFalse();
        ShareState after = (await laptop.State.LoadAsync(TestContext.Current.CancellationToken)).Value!;
        after.BaseRevision.ShouldBe(before.BaseRevision);
        after.Base.Keys.ShouldBe(before.Base.Keys, ignoreOrder: true);
    }
}
