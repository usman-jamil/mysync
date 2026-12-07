using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MySync.LocalSiteHost.Assets;

namespace MySync.LocalSiteAssets;

public static class DependencyInjection
{
    /// <summary>Registers the page of <c>mysync web</c> embedded in this binary.</summary>
    public static IServiceCollection AddLocalSiteAssets(this IServiceCollection services)
    {
        services.TryAddSingleton<EmbeddedLocalSiteAssetSource>();
        services.TryAddSingleton<ILocalSiteAssetSource>(provider => provider.GetRequiredService<EmbeddedLocalSiteAssetSource>());
        return services;
    }

    /// <summary>Every embedded file with its bytes, in path order; and whether it is the Debug placeholder.</summary>
    public static (IReadOnlyList<LocalSiteAsset> Assets, bool IsPlaceholder) ListEmbedded()
    {
        EmbeddedLocalSiteAssetSource source = new();
        return (source.All, source.IsPlaceholder);
    }
}
