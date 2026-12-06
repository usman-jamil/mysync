using System.Runtime.CompilerServices;
using MySync.Application.Abstractions.Storage;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using SharedKernel;

namespace MySync.Testing;

/// <summary>
/// An <see cref="INoteStore"/> in memory, with the same blob names (<see cref="ShareLayout.Note"/>)
/// and the same create-if-absent rule as the real stores. Pinned by <see cref="Contracts.NoteStoreContractTests"/>,
/// which also runs against real Azure and S3 storage. Thread-safe.
/// </summary>
public sealed class InMemoryNoteStore : INoteStore
{
    private readonly Lock _gate = new();
    private readonly SortedDictionary<string, Note?> _blobs = new(StringComparer.Ordinal);

    /// <summary>Runs before each create is checked: lets a test take the ID first, as "another machine".</summary>
    public Func<Note, Task>? BeforeCreate { get; set; }

    /// <summary>Runs after <see cref="ListIdsAsync"/> has listed, before the caller downloads: lets a test delete a note mid-listing.</summary>
    public Action<ShareId>? AfterList { get; set; }

    /// <summary>When set, a listing yields this error first, as a store whose listing call failed (unreachable, unauthorized) does.</summary>
    public Error? ListFailure { get; set; }

    /// <summary>Every call: <c>create:&lt;id&gt;</c>, <c>list</c>, <c>get:&lt;id&gt;</c>, <c>delete:&lt;id&gt;</c>.</summary>
    public List<string> Operations { get; } = [];

    /// <summary>Every blob name held, sorted.</summary>
    public IReadOnlyList<string> BlobNames
    {
        get
        {
            lock (_gate)
            {
                return [.. _blobs.Keys];
            }
        }
    }

    /// <summary>A blob that isn't a readable note (a damaged one, a stray one, another prefix's): what a test plants "in the container".</summary>
    public void Plant(string blobName)
    {
        lock (_gate)
        {
            _blobs[blobName] = null;
        }
    }

    public async Task<Result> CreateAsync(ShareId shareId, Note note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(note);
        cancellationToken.ThrowIfCancellationRequested();
        if (BeforeCreate is { } hook)
        {
            await hook(note);
        }

        string name = ShareLayout.For(shareId).Note(note.Id);
        lock (_gate)
        {
            Operations.Add($"create:{note.Id}");
            if (_blobs.ContainsKey(name))
            {
                return Result.Failure(StorageErrors.AlreadyExists(name));
            }

            _blobs[name] = note;
            return Result.Success();
        }
    }

    public async IAsyncEnumerable<Result<NoteId>> ListIdsAsync(ShareId shareId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var layout = ShareLayout.For(shareId);
        List<string> names;
        lock (_gate)
        {
            Operations.Add("list");
            names = [.. _blobs.Keys.Where(name => name.StartsWith(layout.NotesPrefix, StringComparison.Ordinal))];
        }

        await Task.Yield();
        if (ListFailure is { } failure)
        {
            yield return Result.Failure<NoteId>(failure);
            yield break;
        }

        foreach (string name in names)
        {
            yield return layout.TryParseNote(name, out NoteId? id) ? id : Result.Failure<NoteId>(NoteErrors.Malformed(name));
        }

        AfterList?.Invoke(shareId);
    }

    public Task<Result<Note?>> GetAsync(ShareId shareId, NoteId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        cancellationToken.ThrowIfCancellationRequested();
        string name = ShareLayout.For(shareId).Note(id);
        lock (_gate)
        {
            Operations.Add($"get:{id}");
            if (!_blobs.TryGetValue(name, out Note? note))
            {
                return Task.FromResult(Result.Success<Note?>(null));
            }

            return Task.FromResult(note is null ? Result.Failure<Note?>(NoteErrors.Malformed(name)) : Result.Success<Note?>(note));
        }
    }

    public Task<Result> DeleteAsync(ShareId shareId, NoteId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            Operations.Add($"delete:{id}");
            _blobs.Remove(ShareLayout.For(shareId).Note(id));
        }

        return Task.FromResult(Result.Success());
    }
}
