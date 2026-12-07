using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using MySync.LocalSiteHost.Assets;
using MySync.LocalSiteHost.Hosting;
using Shouldly;
using Xunit;

namespace MySync.LocalSiteAssets.UnitTests;

/// <summary>
/// The page this build embedded. Needs the real page build (<c>nx build mysync-local-site</c>): the
/// first test fails with that advice if the assembly carries the Debug placeholder instead.
/// </summary>
public sealed partial class EmbeddedLocalSiteAssetSourceTests
{
    private static readonly string RepoRoot = FindRepoRoot();
    private readonly EmbeddedLocalSiteAssetSource _source = new();

    [Fact]
    public void ThePageBuild_Should_BeEmbedded_NotThePlaceholder() =>
        _source.IsPlaceholder.ShouldBeFalse(
            "MySync.LocalSiteAssets was built without the page. Run \"nx build mysync-local-site\" and build again, or run this test through Nx.");

    [Fact]
    public void TheAssets_Should_BeExactlyThePageBuildOutput() =>
        _source.All.Select(asset => asset.Path).ShouldBe(["assets/THIRD-PARTY-NOTICES.txt", "assets/app.css", "assets/app.js", "index.html"]);

    [Theory]
    [InlineData("index.html", "text/html; charset=utf-8")]
    [InlineData("assets/app.js", "text/javascript; charset=utf-8")]
    [InlineData("assets/app.css", "text/css; charset=utf-8")]
    [InlineData("assets/THIRD-PARTY-NOTICES.txt", "text/plain; charset=utf-8")]
    public void EachAsset_Should_CarryTheContentTypeBrowsersNeed(string path, string contentType) =>
        _source.Find(path)!.ContentType.ShouldBe(contentType);

    [Fact]
    public void IndexHtml_Should_LoadTheAppByRelativeUrls_AndNoSiteData()
    {
        string html = Text("index.html");

        html.ShouldContain("src=\"./assets/app.js\"");
        html.ShouldContain("href=\"./assets/app.css\"");
        html.ShouldNotContain("site-data.js");
    }

    /// <summary>The page's own CSP meta and the header mysync web sends are one policy.</summary>
    [Fact]
    public void TheEmbeddedPolicy_Should_EqualTheHeaderTheServerSends()
    {
        Match meta = CspMeta().Match(Text("index.html"));

        meta.Success.ShouldBeTrue("index.html has no Content-Security-Policy meta");
        meta.Groups[1].Value.ShouldBe(SecurityMiddleware.ContentSecurityPolicy);
    }

    [Fact]
    public void TheEmbeddedBytes_Should_EqualTheBuildOnDisk()
    {
        string dist = Path.Combine(RepoRoot, "dist", "apps", "mysync-local-site");
        foreach (LocalSiteAsset asset in _source.All)
        {
            asset.Content.ToArray().ShouldBe(File.ReadAllBytes(Path.Combine(dist, asset.Path)), asset.Path);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("site-data.js")]
    [InlineData("assets/missing.js")]
    [InlineData("../index.html")]
    public void AnythingElse_Should_NotBeFound(string path) => _source.Find(path).ShouldBeNull();

    [Fact]
    public void ThePlaceholder_Should_BeRecognised()
    {
        EmbeddedLocalSiteAssetSource placeholder = new(typeof(EmbeddedLocalSiteAssetSourceTests).Assembly);

        placeholder.IsPlaceholder.ShouldBeTrue();
        placeholder.Find("index.html").ShouldNotBeNull();
    }

    [Fact]
    public void AddLocalSiteAssets_Should_RegisterOneEmbeddedSource()
    {
        using ServiceProvider provider = new ServiceCollection().AddLocalSiteAssets().BuildServiceProvider();

        provider.GetRequiredService<ILocalSiteAssetSource>().ShouldBeOfType<EmbeddedLocalSiteAssetSource>().IsPlaceholder.ShouldBeFalse();
        provider.GetRequiredService<ILocalSiteAssetSource>().ShouldBeSameAs(provider.GetRequiredService<ILocalSiteAssetSource>());
    }

    [Fact]
    public void ListEmbedded_Should_GiveEveryFile() =>
        DependencyInjection.ListEmbedded().Assets.Count.ShouldBe(4);

    private string Text(string path) => Encoding.UTF8.GetString(_source.Find(path)!.Content.Span);

    private static string FindRepoRoot()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "mysync.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("mysync.slnx not found above the test's folder.");
    }

    [GeneratedRegex("<meta http-equiv=\"Content-Security-Policy\" content=\"([^\"]+)\"")]
    private static partial Regex CspMeta();
}
