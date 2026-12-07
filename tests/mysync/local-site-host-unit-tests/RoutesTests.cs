using System.Reflection;
using MySync.Application.Session;
using MySync.LocalSiteHost.Hosting;
using Shouldly;
using Xunit;

namespace MySync.LocalSiteHost.UnitTests;

/// <summary>The routes are exactly the API table, and every session member has a route (the parity rule, CLAUDE.md §10g, §17).</summary>
public sealed class RoutesTests
{
    /// <summary>The API table of CLAUDE.md §10g, plus the page itself. An upload route, or a second route returning content, fails here.</summary>
    private static readonly string[] Expected =
    [
        "GET /",
        "GET /assets/{name}",
        "GET /api/state",
        "GET /api/events",
        "POST /api/rescan",
        "POST /api/sync",
        "POST /api/resolve",
        "GET /api/diff",
        "POST /api/push",
        "GET /api/publications",
        "POST /api/publish",
        "POST /api/unpublish",
        "GET /api/notes",
        "POST /api/notes",
        "POST /api/notes/delete",
        "GET /api/download",
        "POST /api/cancel",
        "POST /api/quit",
    ];

    [Fact]
    public async Task TheMappedEndpoints_Should_BeExactlyTheTable()
    {
        WebWorld world = new();
        WebMachine laptop = world.Machine("laptop");
        laptop.Write("a.txt", "a");
        await laptop.CreateAsync("app-config");
        await using SiteHarness site = await SiteHarness.StartAsync(laptop);

        site.Server.MappedEndpoints().Order(StringComparer.Ordinal).ShouldBe(Expected.Order(StringComparer.Ordinal));
        LocalSiteRoutes.Table.Select(route => $"{route.Method} {route.Pattern}").ShouldBe(Expected);
    }

    [Fact]
    public void EverySessionMember_Should_HaveARoute()
    {
        string[] members = SessionMembers();

        members.Except(LocalSiteParity.Routes.Keys).ShouldBeEmpty("a session member the page doesn't use: add it to the page and to LocalSiteParity");
        LocalSiteParity.Routes.Keys.Except(members).ShouldBeEmpty("LocalSiteParity names a member the session doesn't have");
        LocalSiteParity.Routes.Values.ShouldAllBe(route => Expected.Contains(route));
    }

    internal static string[] SessionMembers() =>
    [
        .. typeof(IFolderSession).GetMembers(BindingFlags.Public | BindingFlags.Instance)
            .Where(member => member is PropertyInfo || member is MethodInfo { IsSpecialName: false })
            .Select(member => member.Name)
            .Distinct(StringComparer.Ordinal),
    ];
}
