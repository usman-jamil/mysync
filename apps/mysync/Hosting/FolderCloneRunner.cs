using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySync.Application.Abstractions.Composition;
using MySync.Application.Abstractions.Messaging;
using MySync.Application.Shares.Clone;
using MySync.Application.Sync.Run;
using MySync.Infrastructure.FileSystem;
using SharedKernel;

namespace MySync.Cli.Hosting;

/// <summary>
/// Runs <see cref="CloneShareCommand"/> in another folder: the process's own composition (every
/// registration of <paramref name="services"/>, which is the composition root's whole collection)
/// built again with <see cref="ShareRoot"/> set to that folder. So every folder-bound service
/// (folder, scanner, state file, lock, ignore rules, conflict log) works there, and every other
/// service is composed exactly as for the rest of the process. The current directory never changes.
/// Lives in the composition root, the one project that builds containers; the tests link it in.
/// </summary>
/// <remarks>
/// Logging is the one thing taken from the running process instead (<paramref name="parent"/>'s
/// <see cref="ILoggerFactory"/>): a second logger factory would write to the same sinks and could
/// dispose them when the folder's provider is disposed. Instance registrations (options, clocks,
/// stores a test registered) are shared as they are; factory singletons are built again.
/// </remarks>
/// <para>Also <see cref="IFolderScopes"/>: the same composition for any folder-bound handler
/// (<c>mysync mcp</c> runs <c>status</c> and <c>sync</c> in the folders it is given).</para>
internal sealed class FolderCloneRunner(IServiceCollection services, IServiceProvider parent) : ICloneRunner, IFolderScopes
{
    public async Task<Result<SyncReport>> CloneAsync(string root, CloneShareCommand command, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentNullException.ThrowIfNull(command);

        await using FolderScope folder = Open(root);
        return await folder.Services
            .GetRequiredService<ICommandHandler<CloneShareCommand, SyncReport>>()
            .Handle(command, cancellationToken);
    }

    public FolderScope Open(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);

        IServiceCollection folderServices = new ServiceCollection();
        folderServices.AddSingleton(new ShareRoot(root));
        foreach (ServiceDescriptor descriptor in services)
        {
            if (descriptor.ServiceType != typeof(ShareRoot) && descriptor.ServiceType != typeof(ILoggerFactory))
            {
                folderServices.Add(descriptor);
            }
        }

        if (parent.GetService<ILoggerFactory>() is { } loggers)
        {
            folderServices.AddSingleton(loggers);
        }

        ServiceProvider provider = folderServices.BuildServiceProvider();
        AsyncServiceScope scope = provider.CreateAsyncScope();
        return new FolderScope(scope.ServiceProvider, async () =>
        {
            await scope.DisposeAsync();
            await provider.DisposeAsync();
        });
    }
}
