namespace MySync.Application.Abstractions.Composition;

/// <summary>
/// Services rooted at another folder: every folder-bound service (folder, scanner, state file, lock,
/// ignore rules, conflict log) works there, everything else as in the rest of the process
/// (CLAUDE.md §9 "Running it there"). The composition root builds them; the current directory never changes.
/// </summary>
public interface IFolderScopes
{
    /// <summary>A scope rooted at <paramref name="root"/>; dispose it when done.</summary>
    FolderScope Open(string root);
}

/// <summary>A folder's services, and what to dispose with them.</summary>
public sealed class FolderScope(IServiceProvider services, Func<ValueTask> dispose) : IAsyncDisposable
{
    public IServiceProvider Services { get; } = services;

    public ValueTask DisposeAsync() => dispose();
}
