using System.Text;

namespace MySync.LocalSiteHost.Assets;

/// <summary>One file of the page: <c>index.html</c>, <c>assets/app.js</c>, <c>assets/app.css</c>, …</summary>
/// <param name="Path">Relative, with <c>/</c>: <c>index.html</c>, <c>assets/app.js</c>.</param>
public sealed record LocalSiteAsset(string Path, string ContentType, ReadOnlyMemory<byte> Content);

/// <summary>
/// The page <c>mysync web</c> serves (CLAUDE.md §10g). Defined here, not in Application: the
/// Application layer never learns that a web interface exists. <c>MySync.LocalSiteAssets</c> embeds
/// the real build; a Debug build without it has the placeholder, which <c>mysync web</c> refuses.
/// </summary>
public interface ILocalSiteAssetSource
{
    /// <summary>A development build's stand-in page, not the real one.</summary>
    bool IsPlaceholder { get; }

    /// <summary>The asset at <paramref name="path"/> (no leading <c>/</c>), or <c>null</c>.</summary>
    LocalSiteAsset? Find(string path);
}

/// <summary>A one-page stand-in for the real page: the host's own tests and a build without the page.</summary>
public sealed class PlaceholderLocalSiteAssets : ILocalSiteAssetSource
{
    private static readonly LocalSiteAsset Index = new(
        "index.html",
        "text/html; charset=utf-8",
        Encoding.UTF8.GetBytes("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>mysync</title></head><body><p>This mysync build has no web page embedded.</p></body></html>"));

    public bool IsPlaceholder => true;

    public LocalSiteAsset? Find(string path) => path == Index.Path ? Index : null;
}
