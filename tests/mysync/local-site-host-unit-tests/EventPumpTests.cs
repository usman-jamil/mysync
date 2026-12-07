using System.Threading.Channels;
using MySync.Application.Abstractions.Progress;
using MySync.Application.Session;
using MySync.Domain.Paths;
using MySync.LocalSiteHost.Events;
using MySync.LocalSiteHost.Json;
using Shouldly;
using Xunit;

namespace MySync.LocalSiteHost.UnitTests;

/// <summary>The one reader of the session's events: fan-out, the snapshot, and listeners that can't keep up (CLAUDE.md §10g).</summary>
public sealed class EventPumpTests
{
    private readonly EventPump _pump;

    public EventPumpTests()
    {
        WebMachine laptop = new WebWorld().Machine("laptop");
        _pump = new EventPump(laptop.Session, new LocalSiteMapping(text => text), new ShareInfoDto(null, null, "/home/usman/app-config", "1.2.3"), TimeProvider.System);
    }

    [Fact]
    public void AStalledListener_Should_BeDropped_NeverWaitedFor()
    {
        ChannelReader<ServerEvent> stalled = _pump.Subscribe();
        ChannelReader<ServerEvent> reading = _pump.Subscribe();
        List<ServerEvent> received = [];

        _pump.Apply(new JobStarted(SessionJob.Sync));
        for (int i = 0; i < 5_000; i++)
        {
            _pump.Apply(new FileFinished(TransferDirection.Upload, SharePath.Create($"f{i}.txt").Value));
            while (reading.TryRead(out ServerEvent? next))
            {
                received.Add(next);
            }
        }

        stalled.Completion.IsCompleted.ShouldBeFalse(); // closed for writing; the page drains what it has, then reconnects
        int buffered = 0;
        while (stalled.TryRead(out _))
        {
            buffered++;
        }

        stalled.Completion.IsCompleted.ShouldBeTrue();
        buffered.ShouldBeLessThan(5_000);
        received.Count.ShouldBe(5_000 + 2); // the snapshot, job started, then every file
        received[0].Type.ShouldBe("snapshot");
    }

    [Fact]
    public void ANewListener_Should_GetTheSnapshotFirst_WithTheRunningJob()
    {
        _pump.Apply(new JobStarted(SessionJob.Sync));
        _pump.Apply(new PhaseStarted(SyncPhase.Downloading));
        _pump.Apply(new TransfersPlanned(TransferDirection.Download, 3, 300));
        _pump.Apply(new TransferProgress(TransferDirection.Download, 100, 50));
        _pump.Apply(new FileStarted(TransferDirection.Download, SharePath.Create("b.txt").Value));
        _pump.Apply(new FileFinished(TransferDirection.Download, SharePath.Create("a.txt").Value));

        ChannelReader<ServerEvent> reader = _pump.Subscribe();

        reader.TryRead(out ServerEvent? first).ShouldBeTrue();
        first!.Type.ShouldBe("snapshot");
        RunningDto running = _pump.State().Running!;
        running.Job.Kind.ShouldBe("sync");
        running.Phase.ShouldBe("downloading");
        running.Download.ShouldBe(new DirectionDto(3, 300, 1, 100, 50, "b.txt"));
        running.Finished.ShouldBe(["a.txt"]);
    }

    [Fact]
    public void AFinishedJob_Should_BeTheLastOutcome_AndAnActivityLine()
    {
        _pump.Apply(new JobStarted(SessionJob.Sync));
        _pump.Apply(new JobFailed(SessionJob.Sync, MySync.Domain.Sync.SyncErrors.CommitRetriesExhausted(5)));

        StateDto state = _pump.State();

        state.Running.ShouldBeNull();
        state.Last!.Outcome.ShouldBe("failed");
        state.Last.Error!.Code.ShouldBe("Sync.CommitRetriesExhausted");
        state.Activity.ShouldHaveSingleItem().Tone.ShouldBe("error");
    }

    [Fact]
    public void AFailedRescan_Should_BeTheProblem_UntilOneSucceeds()
    {
        _pump.Apply(new JobFailed(SessionJob.Rescan, MySync.Domain.Storage.StorageErrors.Unreachable));
        _pump.State().Problem!.Code.ShouldBe("Storage.Unreachable");

        _pump.Apply(new JobFinished(SessionJob.Rescan, new JobResult()));

        _pump.State().Problem.ShouldBeNull();
    }
}
