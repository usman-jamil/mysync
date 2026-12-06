using System.Runtime.CompilerServices;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MySync.Application.Abstractions.Storage;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using MySync.Domain.Storage;
using SharedKernel;

namespace MySync.Storage.Azure;

/// <summary>
/// A share's notes in the share container: <c>shares/&lt;id&gt;/notes/&lt;noteId&gt;.json</c>
/// (<see cref="ShareLayout.Note"/>), one block blob each, created with <c>If-None-Match: *</c>.
/// </summary>
internal sealed class AzureNoteStore : INoteStore
{
    private readonly AzureDocuments _documents;
    private readonly INoteSerializer _serializer;

    public AzureNoteStore(IOptions<AzureStorageOptions> options, INoteSerializer serializer, ILogger<AzureNoteStore>? logger = null)
        : this(options, serializer, AzureTransferSettings.Default, logger)
    {
    }

    internal AzureNoteStore(IOptions<AzureStorageOptions> options, INoteSerializer serializer, AzureTransferSettings settings, ILogger? logger)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _documents = new AzureDocuments(options, settings, logger ?? NullLogger.Instance);
    }

    public async Task<Result> CreateAsync(ShareId shareId, Note note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(note);
        string name = ShareLayout.For(shareId).Note(note.Id);
        Result<bool> created = await _documents.PutAsync(name, _serializer.Serialize(note), ifAbsent: true, cancellationToken);
        if (created.IsFailure)
        {
            return Result.Failure(created.Error);
        }

        return created.Value ? Result.Success() : Result.Failure(StorageErrors.AlreadyExists(name));
    }

    public async IAsyncEnumerable<Result<NoteId>> ListIdsAsync(ShareId shareId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var layout = ShareLayout.For(shareId);
        await foreach (Result<BlobItem> item in _documents.ListAsync(layout.NotesPrefix, cancellationToken))
        {
            if (item.IsFailure)
            {
                yield return Result.Failure<NoteId>(item.Error);
                yield break;
            }

            yield return layout.TryParseNote(item.Value.Name, out NoteId? id)
                ? id
                : Result.Failure<NoteId>(NoteErrors.Malformed(item.Value.Name));
        }
    }

    public async Task<Result<Note?>> GetAsync(ShareId shareId, NoteId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        string name = ShareLayout.For(shareId).Note(id);
        Result<StoredDocument?> read = await _documents.ReadAsync(name, Note.MaxDocumentBytes, cancellationToken);
        if (read.IsFailure)
        {
            return Result.Failure<Note?>(read.Error);
        }

        if (read.Value is not { } document)
        {
            return Result.Success<Note?>(null);
        }

        Result<Note> note = document.TooLarge
            ? Result.Failure<Note>(NoteErrors.Malformed(name))
            : _serializer.Deserialize(document.Bytes, id, name);
        return note.IsSuccess ? note.Value : Result.Failure<Note?>(note.Error);
    }

    public async Task<Result> DeleteAsync(ShareId shareId, NoteId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        Result<bool> deleted = await _documents.DeleteAsync(ShareLayout.For(shareId).Note(id), cancellationToken);
        return deleted.IsSuccess ? Result.Success() : Result.Failure(deleted.Error);
    }
}
