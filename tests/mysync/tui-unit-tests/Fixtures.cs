using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using MySync.Application.Abstractions.Progress;
using MySync.Application.Abstractions.Publishing;
using MySync.Application.Notes.List;
using MySync.Application.Publishing.List;
using MySync.Application.Publishing.Publish;
using MySync.Application.Session;
using MySync.Application.Sync.Push;
using MySync.Application.Sync.Run;
using MySync.Domain.Manifests;
using MySync.Domain.Notes;
using MySync.Domain.Paths;
using MySync.Domain.Publishing;
using MySync.Domain.Shares;
using MySync.Domain.State;
using MySync.Domain.Sync;
using MySync.Domain.Sync.Push;
using MySync.Testing;
using MySync.Tui.Effects;
using MySync.Tui.Messages;
using MySync.Tui.Rendering;
using MySync.Tui.State;
using MySync.Tui.Update;
using Shouldly;
using Xunit;

namespace MySync.Tui.UnitTests;

/// <summary>States like the agreed mocks (a share <c>app-config</c> at revision 42), built without a session.</summary>
internal static class Fixtures
{
    public static readonly DateTimeOffset Now = new(2026, 11, 23, 11, 10, 0, TimeSpan.Zero);

    public static readonly ShareId ShareId = ShareId.TryParse("0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10", out ShareId? id) ? id! : throw new InvalidOperationException();

    public static readonly Revision Rev42 = Revision.TryCreate(42, out Revision? revision) ? revision! : throw new InvalidOperationException();

    public static TuiOptions Options(bool ascii = false) =>
        new(ascii, ColorDepth.TrueColor, @"C:\deploy\config", "APP-SRV-02", "usman@APP-SRV-02", LargeFileCount: 1000, LargeTotalBytes: 1L << 30);

    public static FileEntry File(string content, long size, DateTimeOffset mtime) =>
        FileEntry.Create(ManifestBuilder.HashOf(content), size, mtime, executable: false).Value;

    public static FolderEntry Entry(string path, FileStatus status, long? size = 1024, DateTimeOffset? mtime = null, string? detail = null) => new(
        path,
        IsFolder: false,
        status,
        size,
        mtime ?? Now.AddMinutes(-8),
        status is FileStatus.NewInShare or FileStatus.ChangedInShare or FileStatus.DeletedInShare or FileStatus.Conflict ? "ali@SERVER01" : null,
        status is FileStatus.NewInShare or FileStatus.ChangedInShare or FileStatus.DeletedInShare or FileStatus.Conflict ? Rev42 : null,
        status == FileStatus.Conflict ? ConflictKind.ModifyModify : null,
        detail);

    /// <summary>The main mock's folder: two changes here, two in the share, two deletes, a conflict, a skip, an ignore, synced files.</summary>
    public static FolderStatus Status(params FolderEntry[] extra)
    {
        FolderEntry[] entries =
        [
            Entry("config/app.yml", FileStatus.ChangedHere, 4300, Now.AddMinutes(-8)),
            Entry("config/app.staging.yml", FileStatus.ChangedInShare, 4198),
            Entry("config/secrets.template.env", FileStatus.Synced, 612),
            Entry("deploy/deploy.ps1", FileStatus.Conflict, 9011),
            Entry("deploy/notes.md", FileStatus.NewHere, 5734, Now.AddMinutes(-23)),
            Entry("logs/install-2026-11-22.log", FileStatus.NewInShare, 1_363_148),
            Entry("old-readme.txt", FileStatus.DeletedHere, 2048),
            Entry("retired.cfg", FileStatus.DeletedInShare, 300),
            Entry("cache/build.tmp", FileStatus.Ignored, 77, detail: "matched by .mysyncignore"),
            Entry("data/locked.db", FileStatus.Skipped, 8192, detail: "it is in use by another program"),
            Entry("README.md", FileStatus.Synced, 1500),
            Entry("LICENSE", FileStatus.Synced, 1100),
            Entry("scripts/run.sh", FileStatus.Synced, 220),
            .. extra,
        ];
        return StatusOf([.. entries.OrderBy(entry => entry.Path, StringComparer.Ordinal)], shareEntries: 11);
    }

    public static FolderStatus StatusOf(ImmutableArray<FolderEntry> entries, int shareEntries, CompressionSetting compression = CompressionSetting.Gzip)
    {
        ImmutableArray<Conflict> conflicts = [.. entries.Where(entry => entry.Status == FileStatus.Conflict).Select(entry => new Conflict(
            SharePath.Create(entry.Path).Value,
            entry.ConflictKind ?? ConflictKind.ModifyModify,
            File("base", 8000, Now.AddDays(-1)),
            entry.ConflictKind == ConflictKind.DeleteModify ? null : File("mine", 9011, Now.AddMinutes(-12)),
            entry.ConflictKind == ConflictKind.ModifyDelete ? null : File("theirs", 9318, Now.AddMinutes(-89)),
            Rev42,
            "ali@SERVER01",
            Now,
            Now))];

        return new FolderStatus(
            ShareId,
            [ShareName.Create("app-config").Value],
            new StorageLocation("azure-blob", "teamstore", "mysync"),
            @"C:\deploy\config",
            Rev42,
            "ali@SERVER01",
            Now.AddHours(-1),
            compression,
            shareEntries,
            entries,
            conflicts,
            [],
            ImmutableSortedDictionary.Create<SharePath, HashCacheEntry>(SharePath.OrdinalComparer),
            [.. conflicts.Select(conflict => conflict.Path.Value)]);
    }

    /// <summary>A state after the first rescan finished two minutes ago.</summary>
    public static TuiState MainScreen(int width = 100, int height = 30, bool ascii = false, FolderStatus? status = null)
    {
        TuiState state = TuiUpdate.Initial(Options(ascii), width, height, Now.AddMinutes(-2));
        state = Apply(state, new SessionMsg(new JobStarted(SessionJob.Rescan)));
        state = Apply(state, new SessionMsg(new JobFinished(SessionJob.Rescan, new JobResult(Status: status ?? Status()))));
        return Apply(state, new Tick(Now));
    }

    public static TuiState Apply(TuiState state, Msg message) => TuiUpdate.Update(state, message).State;

    public static (TuiState State, ImmutableArray<Effect> Effects) Press(TuiState state, params KeyInput[] keys)
    {
        ImmutableArray<Effect> effects = [];
        foreach (KeyInput key in keys)
        {
            (state, ImmutableArray<Effect> more) = TuiUpdate.Update(state, new KeyPressed(key));
            effects = effects.AddRange(more);
        }

        return (state, effects);
    }

    public static (TuiState State, ImmutableArray<Effect> Effects) Type(TuiState state, string text) =>
        Press(state, [.. text.Select(KeyInput.Of)]);

    public static KeyInput Key(KeyCode code, bool shift = false) => KeyInput.Of(code, shift);

    public static readonly PublishId PublishId = PublishId.TryParse("4fQ9xK2mT7bV1nR8sL3pZa", out PublishId? publishId) ? publishId! : throw new InvalidOperationException();

    /// <summary>What a finished publish of the main screen's share reports.</summary>
    public static PublishReport Publication(bool verified = true) => new(
        ShareId,
        PublishId,
        new Uri($"https://teampublish.z13.web.core.windows.net/p/{PublishId.Value}/"),
        new Uri($"https://teampublish.z13.web.core.windows.net/p/{PublishId.Value}/"),
        Rev42,
        "app-config",
        4,
        12_288,
        ImmutableDictionary<CopyMethod, int>.Empty.Add(CopyMethod.PutBlobFromUrl, 4),
        verified,
        verified ? null : "404 Not Found",
        [],
        []);

    public static Publication Record(string id, string title, PublicationStatus status, int minutesAgo, long revision = 42) => new(
        PublishId.TryParse(id, out PublishId? publishId) ? publishId! : throw new InvalidOperationException(),
        status,
        title,
        Revision.TryCreate(revision, out Revision? rev) ? rev! : throw new InvalidOperationException(),
        4,
        12_288,
        Now.AddMinutes(-minutesAgo),
        "usman@DEV-LAPTOP",
        "teampublish",
        $"https://teampublish.z13.web.core.windows.net/p/{id}/",
        "sha256:592cc1ec0e8772de");

    /// <summary>The publications screen with three records: published today, a failed one, an older published one (given oldest first, as the registry keeps them).</summary>
    public static TuiState PublicationsScreen(int width = 100, int height = 30, bool ascii = false, params Publication[] records)
    {
        TuiState state = TuiUpdate.Update(MainScreen(width, height, ascii), new KeyPressed(KeyInput.Of('P'))).State;
        Publication[] all = records.Length > 0 ? records :
        [
            Record("2bQ9xK2mT7bV1nR8sL3pZb", "Q2 reports", PublicationStatus.Published, 60 * 24 * 40, revision: 17),
            Record("3cQ9xK2mT7bV1nR8sL3pZc", "app-config", PublicationStatus.Failed, 60 * 3, revision: 41),
            Record(PublishId.Value, "Q3 reports", PublicationStatus.Published, 12),
        ];
        return Apply(state, new PublicationsLoaded(new PublicationListResponse(ShareId, [.. all]), null));
    }

    /// <summary>A note written <paramref name="minutesAgo"/> minutes before <see cref="Now"/>; <paramref name="seed"/> makes its ID.</summary>
    public static Note NoteOf(byte seed, string text, int minutesAgo, string author = "ali@SERVER01") =>
        Note.Create(NoteId.Create(Now.AddMinutes(-minutesAgo), [0x5e, 0xed, 0x00, seed]), Now.AddMinutes(-minutesAgo), author, Rev42, text).Value;

    /// <summary>Three notes, newest first, as the listing gives them.</summary>
    public static Note[] ThreeNotes() =>
    [
        NoteOf(3, "Rotated the staging keys.\nThe old ones stop working on Friday; ask Ali for the new ones.", 120),
        NoteOf(2, "Deploy config for web03 is in config/app.staging.yml", 60 * 26, "usman@DEV-LAPTOP"),
        NoteOf(1, "Share created for the Q3 rollout.", 60 * 24 * 9),
    ];

    public static NoteListResponse NoteList(params Note[] notes) =>
        new(ShareId, ShareName.Create("app-config").Value, notes.Length, notes, []);

    /// <summary>The notes screen, opened from the main screen and loaded with <paramref name="notes"/> (three by default).</summary>
    public static TuiState NotesScreen(int width = 100, int height = 30, bool ascii = false, params Note[] notes)
    {
        TuiState state = TuiUpdate.Update(MainScreen(width, height, ascii), new KeyPressed(KeyInput.Of('n'))).State;
        return Apply(state, new NotesLoaded(NoteList(notes.Length > 0 ? notes : ThreeNotes()), null));
    }

    /// <summary>A publish in progress: the files being copied.</summary>
    /// <summary>The push of the main screen's <c>deploy</c> folder to <c>server-logs</c> (with "create" ticked, or not), running.</summary>
    public static TuiState Pushing(int width = 100, int height = 30, bool ascii = false, bool create = false)
    {
        TuiState state = MainScreen(width, height, ascii);
        state = Press(state with { Selected = state.Rows.IndexOf(state.Rows.First(row => row.Path == "deploy")) }, KeyInput.Of('p')).State;
        state = Type(state, "server-logs").State;
        if (create)
        {
            state = Press(state, Key(KeyCode.Tab), KeyInput.Of(' ')).State;
        }

        state = Press(state, Key(KeyCode.Enter)).State;
        return Apply(state, new SessionMsg(new JobStarted(state.Running!)));
    }

    /// <summary>What a finished push of <c>deploy</c> to <c>server-logs</c> reports; <paramref name="created"/>: the push made the share.</summary>
    public static PushReport Pushed(bool created = false, string target = "DEV-LAPTOP/20261206-101500Z") => new(
        ShareId.TryParse("7c1d2e3f-4a5b-4c6d-8e9f-0a1b2c3d4e5f", out ShareId? id) ? id : throw new InvalidOperationException(),
        ShareName.Create("server-logs").Value,
        target,
        RevisionOf(created ? 2 : 17),
        Committed: true,
        DryRun: false,
        Created: created,
        Files: 2,
        Bytes: 14_745,
        new TransferTotals(2, 14_745),
        new TransferTotals(0, 0),
        CommitAttempts: 1,
        [],
        [],
        IgnoredByShare: 0,
        Filters: null,
        PushFilteredOut.None,
        [],
        CompressionSetting.Gzip);

    private static Revision RevisionOf(long value) => Revision.TryCreate(value, out Revision? revision) ? revision : throw new InvalidOperationException();

    public static TuiState PushFinished(int width = 100, int height = 30, bool ascii = false, bool created = false, PushReport? report = null)
    {
        TuiState state = Pushing(width, height, ascii, created);
        return Apply(state, new SessionMsg(new JobFinished(state.Running!, new JobResult(Push: report ?? Pushed(created)))));
    }

    public static TuiState Publishing(int width = 100, int height = 30, bool ascii = false)
    {
        TuiState state = MainScreen(width, height, ascii);
        SessionEvent[] events =
        [
            new JobStarted(SessionJob.Publish),
            new PhaseStarted(SyncPhase.Uploading),
            new TransfersPlanned(TransferDirection.Upload, 4, 12_288),
            new FileStarted(TransferDirection.Upload, SharePath.Create("README.md").Value),
            new TransferProgress(TransferDirection.Upload, 1024, 0),
            new FileFinished(TransferDirection.Upload, SharePath.Create("README.md").Value),
            new FileStarted(TransferDirection.Upload, SharePath.Create("config/app.staging.yml").Value),
        ];
        return events.Aggregate(state, (current, e) => Apply(current, new SessionMsg(e)));
    }

    /// <summary>A sync in progress: planned both ways, part uploaded, one download running.</summary>
    public static TuiState Syncing(int width = 100, int height = 30, bool ascii = false)
    {
        TuiState state = MainScreen(width, height, ascii);
        SessionEvent[] events =
        [
            new JobStarted(SessionJob.Sync),
            new PhaseStarted(SyncPhase.Uploading),
            new TransfersPlanned(TransferDirection.Upload, 2, 10_034),
            new FileStarted(TransferDirection.Upload, SharePath.Create("config/app.yml").Value),
            new TransferProgress(TransferDirection.Upload, 4300, 0),
            new FileFinished(TransferDirection.Upload, SharePath.Create("config/app.yml").Value),
            new FileStarted(TransferDirection.Upload, SharePath.Create("deploy/notes.md").Value),
            new TransferProgress(TransferDirection.Upload, 6246, 51_200),
            new PhaseStarted(SyncPhase.Downloading),
            new TransfersPlanned(TransferDirection.Download, 2, 1_367_346),
            new FileStarted(TransferDirection.Download, SharePath.Create("logs/install-2026-11-22.log").Value),
            new TransferProgress(TransferDirection.Download, 419_840, 2_516_582),
        ];
        return events.Aggregate(state, (current, e) => Apply(current, new SessionMsg(e)));
    }
}

/// <summary>
/// Saved screens: a frame's text and its styles compared with <c>Snapshots/&lt;name&gt;.txt</c>. A
/// missing snapshot is written and the test fails, so a new one is reviewed before it counts;
/// <c>MYSYNC_UPDATE_SNAPSHOTS=1</c> rewrites them all.
/// </summary>
internal static class Snapshot
{
    public static void Match(Frame frame, string name, [CallerFilePath] string caller = "")
    {
        string directory = Path.Combine(Path.GetDirectoryName(caller)!, "Snapshots");
        string path = Path.Combine(directory, name + ".txt");
        string cursor = frame.Cursor is { } at ? $"cursor {at.X},{at.Y}\n" : "cursor hidden\n";
        string actual = frame.ToText() + "--- styles (foreground | background; upper case is bold) ---\n" + frame.ToRoles() + cursor;

        bool exists = System.IO.File.Exists(path);
        if (!exists || Environment.GetEnvironmentVariable("MYSYNC_UPDATE_SNAPSHOTS") == "1")
        {
            Directory.CreateDirectory(directory);
            System.IO.File.WriteAllText(path, actual);
            if (!exists)
            {
                Assert.Fail($"Snapshot {name} was created; review {path} and run the tests again.");
            }

            return;
        }

        System.IO.File.ReadAllText(path).ReplaceLineEndings("\n").ShouldBe(actual, $"snapshot {name}");
    }
}
