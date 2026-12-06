using System.Runtime.CompilerServices;
using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MySync.Application.Abstractions.Storage;
using MySync.Infrastructure;
using MySync.Testing;
using MySync.Testing.Contracts;
using Xunit;

namespace MySync.Storage.Azure.IntegrationTests;

/// <summary>The notes contract on real Azure storage: each store gets its own container.</summary>
public sealed class AzureNoteStoreContractTests(AzureStorageFixture azure) : NoteStoreContractTests
{
    protected override async Task<INoteStore> CreateStoreAsync()
    {
        BlobContainerClient container = await AzureDocumentStores.NewContainerAsync(azure.ConnectionString);
        AzureNoteStore store = new(AzureDocumentStores.Options(azure.ConnectionString, container.Name), AzureDocumentStores.NoteSerializer, AzureStores.TestSettings, logger: null);
        AzureDocumentStores.Containers.AddOrUpdate(store, container);
        return store;
    }

    protected override Task PlantAsync(INoteStore store, string blobName, byte[] bytes) => AzureDocumentStores.PlantAsync(store, blobName, bytes);
}

/// <summary>The key/value contract on real Azure storage: each store gets its own container.</summary>
public sealed class AzureKeyValueStoreContractTests(AzureStorageFixture azure) : KeyValueStoreContractTests
{
    protected override async Task<IKeyValueStore> CreateStoreAsync()
    {
        BlobContainerClient container = await AzureDocumentStores.NewContainerAsync(azure.ConnectionString);
        AzureKeyValueStore store = new(AzureDocumentStores.Options(azure.ConnectionString, container.Name), AzureDocumentStores.KeyValueSerializer, AzureStores.TestSettings, logger: null);
        AzureDocumentStores.Containers.AddOrUpdate(store, container);
        return store;
    }

    protected override Task PlantAsync(IKeyValueStore store, string blobName, byte[] bytes) => AzureDocumentStores.PlantAsync(store, blobName, bytes);
}

internal static class AzureDocumentStores
{
    private static readonly ServiceProvider Infrastructure = new ServiceCollection().AddInfrastructure().BuildServiceProvider();

    public static INoteSerializer NoteSerializer { get; } = Infrastructure.GetRequiredService<INoteSerializer>();

    public static IKeyValueSerializer KeyValueSerializer { get; } = Infrastructure.GetRequiredService<IKeyValueSerializer>();

    public static ConditionalWeakTable<object, BlobContainerClient> Containers { get; } = [];

    public static IOptions<AzureStorageOptions> Options(string connectionString, string container) =>
        Microsoft.Extensions.Options.Options.Create(new AzureStorageOptions { ConnectionString = connectionString, Container = container });

    public static async Task<BlobContainerClient> NewContainerAsync(string connectionString)
    {
        BlobContainerClient container = new(connectionString, AzureTestStorage.NewContainerName());
        await container.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);
        return container;
    }

    public static async Task PlantAsync(object store, string blobName, byte[] bytes)
    {
        BlobContainerClient container = Containers.TryGetValue(store, out BlobContainerClient? found) ? found : throw new ArgumentException("Not a store from here.", nameof(store));
        await container.GetBlobClient(blobName).UploadAsync(BinaryData.FromBytes(bytes), overwrite: true, TestContext.Current.CancellationToken);
    }
}
