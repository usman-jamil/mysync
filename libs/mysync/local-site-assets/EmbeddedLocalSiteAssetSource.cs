using System.Reflection;
using MySync.LocalSiteHost.Assets;

namespace MySync.LocalSiteAssets;

/// <summary>
/// The page of <c>mysync web</c>, embedded in this assembly at build time
/// (<c>MySync.LocalSiteAssets.csproj</c>) as <c>local-site/…</c> resources, read once into memory: four
/// small files. <see cref="Assembly.GetManifestResourceStream(string)"/> works in a single-file publish too.
/// </summary>
internal sealed class EmbeddedLocalSiteAssetSource : ILocalSiteAssetSource
{
    internal const string PlaceholderResource = "mysync-local-site-placeholder";
    private const string Prefix = "local-site/";

    private readonly Dictionary<string, LocalSiteAsset> _assets;

    public EmbeddedLocalSiteAssetSource()
        : this(typeof(EmbeddedLocalSiteAssetSource).Assembly)
    {
    }

    internal EmbeddedLocalSiteAssetSource(Assembly assembly)
    {
        string[] names = assembly.GetManifestResourceNames();
        IsPlaceholder = names.Contains(PlaceholderResource, StringComparer.Ordinal);
        _assets = new Dictionary<string, LocalSiteAsset>(StringComparer.Ordinal);
        foreach (string name in names.Where(name => name.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using Stream stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The embedded resource {name} is missing.");
            using MemoryStream copy = new();
            stream.CopyTo(copy);
            string path = name[Prefix.Length..];
            _assets[path] = new LocalSiteAsset(path, ContentTypeOf(path), copy.ToArray());
        }
    }

    public bool IsPlaceholder { get; }

    /// <summary>Every embedded file, in ordinal path order (the hidden <c>debug local-site-assets</c>).</summary>
    public IReadOnlyList<LocalSiteAsset> All => [.. _assets.Values.OrderBy(asset => asset.Path, StringComparer.Ordinal)];

    public LocalSiteAsset? Find(string path) => _assets.GetValueOrDefault(path);

    /// <summary>The content type each kind of file must be served with (a module script with the wrong one doesn't run).</summary>
    internal static string ContentTypeOf(string path) => Path.GetExtension(path).ToUpperInvariant() switch
    {
        ".HTML" => "text/html; charset=utf-8",
        ".JS" => "text/javascript; charset=utf-8",
        ".CSS" => "text/css; charset=utf-8",
        ".TXT" => "text/plain; charset=utf-8",
        _ => "application/octet-stream",
    };
}
