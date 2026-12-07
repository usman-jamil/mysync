using SharedKernel;

namespace MySync.Application.Abstractions.State;

/// <summary>Which interface holds <c>.mysynctool.ui</c>.</summary>
public enum InterfaceKind
{
    /// <summary><c>mysync tui</c> (CLAUDE.md §10d).</summary>
    Tui,

    /// <summary><c>mysync web</c> (CLAUDE.md §10g).</summary>
    Web,
}

/// <summary>
/// The one-interface-per-folder lock of <c>mysync tui</c> and <c>mysync web</c>: <c>.mysynctool.ui</c>,
/// held open while the interface runs with this process's ID and the interface's name inside, and
/// for <c>mysync web</c> its port (never its token). Separate from the sync lock, so a CLI
/// <c>mysync sync</c> in the same folder still works; a file left by a crash is taken over.
/// </summary>
public interface IInterfaceLock
{
    /// <returns>
    /// The held lock (dispose to release), or <c>Tui.AlreadyRunning</c> naming the other interface,
    /// its process ID and port as far as they can be read.
    /// </returns>
    Task<Result<IHeldInterfaceLock>> AcquireAsync(InterfaceKind kind, CancellationToken cancellationToken);
}

/// <summary>A held <see cref="IInterfaceLock"/>.</summary>
public interface IHeldInterfaceLock : IAsyncDisposable
{
    /// <summary>Adds the port <c>mysync web</c> listens on, once it is bound, so a second start can name it.</summary>
    Task RecordPortAsync(int port, CancellationToken cancellationToken);
}
