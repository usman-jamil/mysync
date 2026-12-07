using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MySync.Application.Abstractions.Behaviors;
using MySync.Application.Abstractions.Messaging;
using MySync.Application.Shares;
using MySync.Application.Sync;
using MySync.Application.Sync.Pipeline;

namespace MySync.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.Scan(scan => scan.FromAssembliesOf(typeof(DependencyInjection))
            .AddClasses(classes => classes.AssignableTo(typeof(IQueryHandler<,>)), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo(typeof(ICommandHandler<>)), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo(typeof(ICommandHandler<,>)), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime());

        // Registration order is wrapping order: validation runs inside logging, so a rejected
        // request is still logged as a failure.
        services.TryDecorate(typeof(ICommandHandler<,>), typeof(ValidationDecorator.CommandHandler<,>));
        services.TryDecorate(typeof(ICommandHandler<>), typeof(ValidationDecorator.CommandBaseHandler<>));
        services.TryDecorate(typeof(IQueryHandler<,>), typeof(ValidationDecorator.QueryHandler<,>));

        services.TryDecorate(typeof(IQueryHandler<,>), typeof(LoggingDecorator.QueryHandler<,>));
        services.TryDecorate(typeof(ICommandHandler<,>), typeof(LoggingDecorator.CommandHandler<,>));
        services.TryDecorate(typeof(ICommandHandler<>), typeof(LoggingDecorator.CommandBaseHandler<>));

        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);

        // The sync pipeline (CLAUDE.md §9). Options and the delay clock can be replaced by the host.
        services.TryAddSingleton(new SyncOptions());
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<RemoteCommitter>();
        services.AddScoped<ObjectCodec>();
        services.AddScoped<ObjectTransfers>();
        services.AddScoped<Sync.Push.PushFiles>();
        services.AddScoped<LocalApplier>();
        services.AddScoped<SyncPipeline>();
        services.AddScoped<ShareFolder>();
        services.AddScoped<Session.ShareFiles.ShareFileLookup>();
        services.AddScoped<Conflicts.Diff.DiffSources>();
        services.AddScoped<ShareResolver>();
        services.AddScoped<ShareNames>();
        services.AddScoped<ShareAccess>();
        services.AddScoped<Publishing.PublishingShare>();
        services.AddScoped<Publishing.PublicationRegistryUpdater>();
        services.AddScoped<Publishing.PublicationRemover>();
        services.TryAddSingleton(Maintenance.Update.UpdateOptions.Production);

        // mysync tui's folder session: one per process, one job at a time (CLAUDE.md §10d).
        services.TryAddSingleton<Session.IFolderSession, Session.FolderSession>();

        return services;
    }
}
