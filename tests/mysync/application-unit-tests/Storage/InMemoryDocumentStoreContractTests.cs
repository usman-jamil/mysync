using MySync.Application.Abstractions.Storage;
using MySync.Testing;
using MySync.Testing.Contracts;

namespace MySync.Application.UnitTests.Storage;

/// <summary>The notes fake against the contract the real providers also meet.</summary>
public sealed class InMemoryNoteStoreContractTests : NoteStoreContractTests
{
    protected override Task<INoteStore> CreateStoreAsync() => Task.FromResult<INoteStore>(new InMemoryNoteStore());

    protected override Task PlantAsync(INoteStore store, string blobName, byte[] bytes)
    {
        ((InMemoryNoteStore)store).Plant(blobName);
        return Task.CompletedTask;
    }
}

/// <summary>The key/value fake against the contract the real providers also meet.</summary>
public sealed class InMemoryKeyValueStoreContractTests : KeyValueStoreContractTests
{
    protected override Task<IKeyValueStore> CreateStoreAsync() => Task.FromResult<IKeyValueStore>(new InMemoryKeyValueStore());

    protected override Task PlantAsync(IKeyValueStore store, string blobName, byte[] bytes)
    {
        ((InMemoryKeyValueStore)store).Plant(blobName);
        return Task.CompletedTask;
    }
}
