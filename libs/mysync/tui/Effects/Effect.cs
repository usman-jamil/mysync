using System.Collections.Immutable;
using MySync.Domain.Sync;

namespace MySync.Tui.Effects;

/// <summary>What Update asks the runtime to do: start a job (rescan, sync, resolve, push, publish, unpublish), load a diff or the publications, cancel, quit. Update itself does no I/O.</summary>
public abstract record Effect;

public sealed record StartRescan : Effect;

public sealed record StartSync(bool AllowMassDelete) : Effect;

/// <summary>Equal when the paths are the same, in order (an array is otherwise compared by reference).</summary>
public sealed record StartResolve(ImmutableArray<string> Paths, bool All, KeepSide Keep) : Effect
{
    public bool Equals(StartResolve? other) =>
        other is not null && All == other.All && Keep == other.Keep && Paths.SequenceEqual(other.Paths, StringComparer.Ordinal);

    public override int GetHashCode() => HashCode.Combine(All, Keep, Paths.Length);
}

public sealed record StartPush(string Path, string Share, bool Create) : Effect;

/// <param name="Title">The page's title; <c>null</c> for the default (the folder's name).</param>
public sealed record StartPublish(string? Title) : Effect;

public sealed record StartUnpublish(string PublishId) : Effect;

public sealed record LoadDiff(string Path) : Effect;

/// <summary>Read the share's publication records (read-only, also while a job runs).</summary>
public sealed record LoadPublications : Effect;

/// <summary>Read the share's notes (not a job: also while one runs).</summary>
public sealed record LoadNotes : Effect;

/// <summary>Add a note (not a job).</summary>
public sealed record AddNote(string Text) : Effect;

/// <summary>Delete a note by its ID (not a job).</summary>
public sealed record DeleteNote(string Id) : Effect;

/// <summary>Save the share's version of one file into a folder (not a job: also while one runs).</summary>
/// <param name="Folder">The folder's full path.</param>
public sealed record SaveShareFile(string Path, string Folder) : Effect;

/// <summary>Stop saving the share's version of a file.</summary>
public sealed record CancelSave : Effect;

public sealed record CancelJob : Effect;

/// <param name="ExitCode">0 for a normal quit; 130 when Ctrl+C ended it during a job.</param>
public sealed record Quit(int ExitCode) : Effect;
