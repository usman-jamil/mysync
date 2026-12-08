using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MySync.Application;
using MySync.Application.Abstractions.Environment;
using MySync.Application.Abstractions.FileSystem;
using MySync.Application.Abstractions.Hashing;
using MySync.Application.Abstractions.Ignore;
using MySync.Application.Abstractions.Logging;
using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.State;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares.Init;
using MySync.Application.Sync.Run;
using MySync.Domain.Shares;
using MySync.Infrastructure;
using MySync.Testing;
using SharedKernel;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary>Machines sharing one in-memory store, each with the real handlers (as the TUI and web tests' worlds).</summary>
internal sealed class McpWorld
{
    public FixedDateTimeProvider Clock { get; } = new(new DateTime(2026, 12, 8, 11, 0, 0, DateTimeKind.Utc));

    public InMemoryShareStore Store { get; }

    public InMemoryAliasStore Aliases { get; } = new();

    /// <summary>When set, the machines use this name store instead of <see cref="Aliases"/> (a failing one, say).</summary>
    public IAliasStore? AliasStore { get; set; }

    public InMemoryNoteStore Notes { get; } = new();

    public InMemoryKeyValueStore KeyValues { get; } = new();

    /// <summary>Every log line of the connector and the machines' handlers, at every level (as <c>--verbose</c>).</summary>
    public CapturingLoggerFactory Logs { get; } = new();

    /// <summary>The folders <c>clone_share</c> made, by full path, with the machine that cloned into each.</summary>
    public Dictionary<string, McpMachine> Clones { get; } = new(StringComparer.Ordinal);

    public McpWorld() => Store = new InMemoryShareStore(Clock);

    /// <summary>An in-memory machine; its folder is made full for this OS (<c>D:\home\usman\work</c> on Windows), as a start folder always is.</summary>
    public McpMachine Machine(string name, string folder = "/home/usman/work") => new(this, name, Path.GetFullPath(folder));

    /// <summary>A machine whose folder is a real, empty temp folder (canonical: no link on the way), for the local tools.</summary>
    public McpMachine DiskMachine(string name) => new(this, name, NewFolder());

    /// <summary>A new, empty real folder, canonical (no link on the way), removed when the test process ends.</summary>
    public static string NewFolder() => TempFolders.Create();

    public static ILocalBrowser Browser { get; } = new ServiceCollection().AddLocalBrowser().BuildServiceProvider().GetRequiredService<ILocalBrowser>();
}

internal sealed class McpMachine
{
    public McpMachine(McpWorld world, string name, string folder)
    {
        Name = name;
        World = world;
        Folder = new InMemoryLocalFolder(world.Clock) { RootPath = folder };
        Sources = new InMemoryLocalSources(world.Clock) { CurrentDirectory = folder };

        ServiceCollection services = new();
        services.AddSingleton<ILoggerFactory>(world.Logs);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddSingleton<IShareStore>(world.Store);
        services.AddSingleton<IAliasStore>(world.AliasStore ?? world.Aliases);
        services.AddSingleton<INoteStore>(world.Notes);
        services.AddSingleton<IKeyValueStore>(world.KeyValues);
        services.AddSingleton<ILocalFolder>(Folder);
        services.AddSingleton<IFileScanner>(Folder);
        services.AddSingleton<ILocalSources>(Sources);
        PullFolders = new InMemoryLocalFolderFactory(world.Clock) { CurrentDirectory = folder };
        services.AddSingleton<ILocalFolderFactory>(PullFolders);
        services.AddSingleton<IPushRecordSerializer>(new TestPushRecordSerializer());
        services.AddSingleton<IInputSpool>(new InMemoryInputSpool());
        services.AddSingleton<IShareStateStore>(State);
        services.AddSingleton<IFolderLock>(Lock);
        services.AddSingleton<IConflictLog>(new RecordingConflictLog());
        services.AddSingleton<IIgnoreRulesLoader>(new FixedIgnoreRulesLoader(PathListIgnoreMatcher.BuiltInsOnly));
        services.AddSingleton<IMachineIdentity>(new FixedMachineIdentity(name));
        services.AddSingleton<IDateTimeProvider>(world.Clock);
        services.AddSingleton<IContentHasher>(new TestContentHasher());
        services.AddSingleton<TimeProvider>(new InstantTimeProvider());
        services.AddSingleton(new MySync.Application.Sync.SyncOptions());
        services.AddSingleton<Application.Abstractions.Updates.IReleaseSource>(new NoReleases());
        services.AddSingleton<Application.Abstractions.Updates.IExecutableInstaller>(new NotInstalled());
        services.AddSingleton<Application.Abstractions.Publishing.ISiteAssetSource>(new InMemorySiteAssetSource());
        services.AddSingleton<Application.Abstractions.Publishing.IPublishTarget>(new InMemoryPublishTarget(world.Store));
        services.AddSingleton<Application.Abstractions.Publishing.IPublicationVerifier>(provider =>
            new InMemoryPublicationVerifier((InMemoryPublishTarget)provider.GetRequiredService<Application.Abstractions.Publishing.IPublishTarget>()));
        services.AddSingleton<Application.Abstractions.Publishing.ISiteDataSerializer>(new TestSiteDataSerializer());
        services.AddSingleton<ICloneFolders>(new MachineCloneFolders(folder));
        services.AddSingleton<Application.Abstractions.Composition.ICloneRunner>(new MachineCloneRunner(world, name));
        services.AddSingleton<Application.Abstractions.Composition.IFolderScopes>(new MachineFolderScopes(this));
        services.AddLocalBrowser();
        services.AddApplication();
        Services = services.BuildServiceProvider();
    }

    public McpWorld World { get; }

    public string Name { get; }

    public InMemoryLocalFolder Folder { get; }

    public InMemoryLocalSources Sources { get; }

    /// <summary>The folders <c>pull</c> wrote, by full path.</summary>
    public InMemoryLocalFolderFactory PullFolders { get; }

    public InMemoryShareStateStore State { get; } = new();

    /// <summary>The folder lock: <see cref="InMemoryFolderLock.HoldElsewhere"/> plays a sync of the TUI or the web page.</summary>
    public InMemoryFolderLock Lock { get; } = new();

    public ServiceProvider Services { get; }

    public McpMachine Write(string path, string content)
    {
        Folder.WriteFile(path, content);
        Sources.WriteFile($"{Sources.CurrentDirectory}/{path}", content);
        return this;
    }

    /// <summary>Makes this machine's folder a share, as <c>mysync init</c> then <c>mysync sync</c>.</summary>
    public async Task<ShareId> CreateAsync(string name) =>
        (await CreatedShare.InitAndSyncAsync(
            Send<InitShareCommand, InitShareResponse>,
            Send<RunSyncCommand, SyncReport>,
            new InitShareCommand(ShareName.Create(name).Value))).Value.ShareId;

    /// <summary>The connector over this machine's services, started in its folder.</summary>
    public McpHarness Connect(Func<McpConnectorOptions, McpConnectorOptions>? configure = null, IReadOnlyList<string>? allow = null, string? startFolder = null)
    {
        McpConnectorOptions options = new()
        {
            Version = "9.9.9",
            Allowed = McpAllowedFolders.Resolve(McpWorld.Browser, allow ?? [], startFolder ?? Folder.RootPath).Value,
            ExitCodeOf = TestExitCodes.Of,
            SyncExitCodeOf = TestExitCodes.Of,
            LargeFileCount = 1000,
            LargeTotalBytes = 1024L * 1024 * 1024,
            Redact = text => (text ?? "").Replace(McpHarness.Secret, "***", StringComparison.Ordinal),
        };
        return McpHarness.Start(Services, configure is null ? options : configure(options), World.Logs);
    }

    public async Task<Result<TResponse>> Send<TCommand, TResponse>(TCommand command)
        where TCommand : ICommand<TResponse>
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandHandler<TCommand, TResponse>>().Handle(command, TestContext.Current.CancellationToken);
    }
}

/// <summary>
/// A machine's folder scopes: its own services for its own folder (in memory), and for any other folder
/// a folder with nothing synced (so a sync there says it isn't a share). The CLI's real ones are tested end to end.
/// </summary>
internal sealed class MachineFolderScopes(McpMachine machine) : Application.Abstractions.Composition.IFolderScopes
{
    public Application.Abstractions.Composition.FolderScope Open(string root)
    {
        if (string.Equals(root, machine.Folder.RootPath, StringComparison.Ordinal))
        {
            return new(machine.Services, () => ValueTask.CompletedTask);
        }

        McpMachine elsewhere = new(machine.World, machine.Name, root);
        return new(elsewhere.Services, () => elsewhere.Services.DisposeAsync());
    }
}

/// <summary>A stand-in for the CLI's table: validation 2, not found 8, the rest 1. The real mapping is the CLI's, checked end to end.</summary>
internal static class TestExitCodes
{
    public static int Of(SyncReport report)
    {
        if (report.Conflicts.Length > 0)
        {
            return 3;
        }

        return report.Skipped.Length > 0 ? 9 : 0;
    }

    public static int Of(Error error) => error.Type switch
    {
        ErrorType.Validation => 2,
        ErrorType.NotFound => 8,
        _ => 1,
    };
}

/// <summary>Real temp folders for the local tools' tests, deleted when the test process ends.</summary>
internal static class TempFolders
{
    private static readonly List<string> Created = [];

    static TempFolders() => AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteAll();

    public static string Create()
    {
        string folder = Path.Combine(Path.GetTempPath(), "mysync-mcp-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);
        folder = McpWorld.Browser.Canonicalise(folder, folder).FullPath;
        lock (Created)
        {
            Created.Add(folder);
        }

        return folder;
    }

    private static void DeleteAll()
    {
        lock (Created)
        {
            foreach (string folder in Created)
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // left for the system's temp clean-up
                }
            }
        }
    }
}

/// <summary><c>clone_share</c>'s target folders, in memory: missing until created, then empty.</summary>
internal sealed class MachineCloneFolders(string currentFolder) : ICloneFolders
{
    private readonly Dictionary<string, InMemoryLocalFolder> _folders = new(StringComparer.Ordinal);

    public string CurrentFolder { get; } = currentFolder;

    public Result<CloneFolderProbe> Inspect(string fullPath) => new CloneFolderProbe(
        fullPath,
        _folders.ContainsKey(fullPath) ? CloneFolderKind.Folder : CloneFolderKind.Missing,
        [],
        Path.GetDirectoryName(fullPath) ?? fullPath,
        IsUnsafeRoot: false);

    public Result<IReadOnlyList<string>> Create(string fullPath)
    {
        _folders[fullPath] = new InMemoryLocalFolder { RootPath = fullPath };
        return Result.Success<IReadOnlyList<string>>([fullPath]);
    }

    public ILocalFolder Open(string fullPath) => _folders.TryGetValue(fullPath, out InMemoryLocalFolder? folder) ? folder : new InMemoryLocalFolder { RootPath = fullPath };

    public Result DeleteArtifact(string fullPath) => Result.Success();

    public Result<bool> DeleteFolderIfEmpty(string fullPath) => _folders.Remove(fullPath);
}

/// <summary>Runs the clone in a new machine rooted at the target (as the CLI's runner composes the services again), kept in <see cref="McpWorld.Clones"/>.</summary>
internal sealed class MachineCloneRunner(McpWorld world, string name) : Application.Abstractions.Composition.ICloneRunner
{
    public async Task<Result<SyncReport>> CloneAsync(string root, Application.Shares.Clone.CloneShareCommand command, CancellationToken cancellationToken)
    {
        McpMachine clone = new(world, name, root);
        lock (world.Clones)
        {
            world.Clones[root] = clone;
        }

        await using AsyncServiceScope scope = clone.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandHandler<Application.Shares.Clone.CloneShareCommand, SyncReport>>().Handle(command, cancellationToken);
    }
}

/// <summary>Keeps every log line (message and exception text), at every level.</summary>
internal sealed class CapturingLoggerFactory : ILoggerFactory
{
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_lines)
            {
                return [.. _lines];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Capturing(this, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private void Add(string line)
    {
        lock (_lines)
        {
            _lines.Add(line);
        }
    }

    private sealed class Capturing(CapturingLoggerFactory owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            owner.Add($"{logLevel} {category}: {formatter(state, exception)} {exception}");
    }
}

/// <summary>A file's bytes that arrive only once <see cref="Open"/> is called: holds a transfer (and its job) mid-way, cancellable.</summary>
internal sealed class Gate
{
    private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _waiting;

    /// <summary>A read has reached the gate.</summary>
    public bool Reached => Volatile.Read(ref _waiting) > 0;

    public void Open() => _open.TrySetResult();

    public Stream Wrap(byte[] bytes) => new GatedStream(this, bytes);

    public async Task WhenReachedAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!Reached)
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class GatedStream(Gate gate, byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref gate._waiting);
            await gate._open.Task.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count)
        {
            Interlocked.Increment(ref gate._waiting);
            gate._open.Task.Wait();
            return base.Read(buffer, offset, count);
        }
    }
}
