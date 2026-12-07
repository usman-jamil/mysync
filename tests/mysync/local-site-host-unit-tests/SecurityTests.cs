using System.Net;
using System.Text;
using MySync.LocalSiteHost.Hosting;
using Shouldly;
using Xunit;

namespace MySync.LocalSiteHost.UnitTests;

/// <summary>Every numbered security rule of <c>mysync web</c> (CLAUDE.md §10g "Security").</summary>
public sealed class SecurityTests : IAsyncLifetime
{
    private readonly WebWorld _world = new();
    private SiteHarness _site = null!;

    public async ValueTask InitializeAsync()
    {
        WebMachine laptop = _world.Machine("laptop");
        laptop.Write("docs/readme.md", "hello");
        await laptop.CreateAsync("app-config");
        _site = await SiteHarness.StartAsync(laptop);
    }

    public ValueTask DisposeAsync() => _site.DisposeAsync();

    public static TheoryData<string, string> EveryRoute()
    {
        TheoryData<string, string> routes = [];
        foreach ((string method, string pattern) in LocalSiteRoutes.Table)
        {
            routes.Add(method, pattern.Replace("{name}", "app.js", StringComparison.Ordinal));
        }

        return routes;
    }

    [Theory]
    [MemberData(nameof(EveryRoute))]
    public async Task WithoutTheCookie_EveryRoute_Should_Be401(string method, string path)
    {
        using HttpRequestMessage request = new(new HttpMethod(method), path);
        request.Headers.Add("Origin", _site.Origin);
        request.Headers.Add("X-MySync", "1");

        using HttpResponseMessage response = await _site.Anonymous.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("link mysync web printed");
    }

    [Fact]
    public async Task AWrongToken_Should_NotSetTheCookie()
    {
        using HttpResponseMessage response = await _site.Anonymous.GetAsync("/?t=" + SiteHarness.Token[..^1] + "x", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
    }

    [Fact]
    public async Task TheTokenExchange_Should_SetASessionCookie_AndRedirectToTheRoot()
    {
        using HttpResponseMessage response = await _site.Anonymous.GetAsync("/?t=" + SiteHarness.Token, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.SeeOther);
        response.Headers.Location!.OriginalString.ShouldBe("/");
        string cookie = response.Headers.GetValues("Set-Cookie").ShouldHaveSingleItem();
        cookie.ShouldStartWith($"mysync-{_site.Server.Port}={SiteHarness.Token}");
        cookie.ShouldContain("httponly", Case.Insensitive);
        cookie.ShouldContain("samesite=strict", Case.Insensitive);
        cookie.ShouldContain("path=/", Case.Insensitive);
        cookie.ShouldNotContain("expires", Case.Insensitive); // session-only
        cookie.ShouldNotContain("max-age", Case.Insensitive);

        using HttpRequestMessage page = new(HttpMethod.Get, "/");
        page.Headers.Add("Cookie", cookie.Split(';')[0]);
        using HttpResponseMessage index = await _site.Anonymous.SendAsync(page, TestContext.Current.CancellationToken);
        index.StatusCode.ShouldBe(HttpStatusCode.OK);
        index.Content.Headers.ContentType!.MediaType.ShouldBe("text/html");
    }

    [Theory]
    [InlineData("localhost:{port}")]
    [InlineData("127.0.0.1")]
    [InlineData("evil.example:{port}")]
    [InlineData("127.0.0.1:1")]
    public async Task AnyOtherHost_Should_Be400(string host)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/state");
        request.Headers.Host = host.Replace("{port}", _site.Server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

        using HttpResponseMessage response = await _site.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(null, "1")]
    [InlineData("http://evil.example", "1")]
    [InlineData("http://localhost:{port}", "1")]
    [InlineData("null", "1")]
    [InlineData("{origin}", null)]
    [InlineData("{origin}", "0")]
    public async Task APost_WithoutTheOriginAndTheHeader_Should_Be403(string? origin, string? header)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/rescan");
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin.Replace("{origin}", _site.Origin, StringComparison.Ordinal).Replace("{port}", _site.Server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        }

        if (header is not null)
        {
            request.Headers.Add("X-MySync", header);
        }

        using HttpResponseMessage response = await _site.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task NoCorsHeaders_Should_EverBeSent()
    {
        List<HttpResponseMessage> responses = [];
        foreach (HttpMethod method in new[] { HttpMethod.Options, HttpMethod.Get, HttpMethod.Post })
        {
            using HttpRequestMessage request = new(method, "/api/state");
            request.Headers.Add("Origin", "http://evil.example");
            request.Headers.Add("Access-Control-Request-Method", "POST");
            responses.Add(await _site.SendAsync(request));
        }

        responses.Add(await _site.PostAsync("/api/rescan"));
        foreach (HttpResponseMessage response in responses)
        {
            response.Headers.Select(header => header.Key).ShouldNotContain(name => name.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
            response.Dispose();
        }
    }

    [Fact]
    public async Task TheSecurityHeaders_Should_BeOnEveryResponse()
    {
        List<HttpResponseMessage> responses =
        [
            await _site.GetAsync("/"),
            await _site.GetAsync("/api/state"),
            await _site.GetAsync("/api/nothing-here"),
            await _site.GetAsync("/assets/app.js"),
            await _site.Anonymous.GetAsync("/api/state", TestContext.Current.CancellationToken),
            await _site.Anonymous.GetAsync("/?t=wrong", TestContext.Current.CancellationToken),
            await _site.PostAsync("/api/sync", "{not json"),
        ];
        using HttpRequestMessage wrongHost = new(HttpMethod.Get, "/");
        wrongHost.Headers.Host = "localhost";
        responses.Add(await _site.SendAsync(wrongHost));

        foreach (HttpResponseMessage response in responses)
        {
            response.Headers.GetValues("Content-Security-Policy").ShouldHaveSingleItem().ShouldBe(SecurityMiddleware.ContentSecurityPolicy);
            response.Headers.GetValues("X-Content-Type-Options").ShouldHaveSingleItem().ShouldBe("nosniff");
            response.Headers.GetValues("Referrer-Policy").ShouldHaveSingleItem().ShouldBe("no-referrer");
            response.Headers.Contains("Server").ShouldBeFalse();
            response.Dispose();
        }
    }

    [Fact]
    public async Task CacheControl_Should_BeNoStore_ExceptThePagesOwnFiles()
    {
        using HttpResponseMessage state = await _site.GetAsync("/api/state");
        using HttpResponseMessage script = await _site.GetAsync("/assets/app.js");
        using HttpResponseMessage index = await _site.GetAsync("/");

        state.Headers.CacheControl!.NoStore.ShouldBeTrue();
        script.Headers.CacheControl!.NoStore.ShouldBeFalse();
        script.Headers.CacheControl.NoCache.ShouldBeTrue();
        index.Headers.CacheControl!.NoStore.ShouldBeFalse();

        using HttpRequestMessage again = new(HttpMethod.Get, "/assets/app.js");
        again.Headers.TryAddWithoutValidation("If-None-Match", script.Headers.ETag!.Tag);
        using HttpResponseMessage notModified = await _site.SendAsync(again);
        notModified.StatusCode.ShouldBe(HttpStatusCode.NotModified);
    }

    [Fact]
    public async Task TheCsp_Should_BeThePublicationPagesPlusConnectSelf()
    {
        SecurityMiddleware.ContentSecurityPolicy.ShouldBe(
            "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; font-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'");
        using HttpResponseMessage response = await _site.GetAsync("/");
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldNotContain("unsafe");
    }

    [Fact]
    public async Task AnOversizedBody_Should_BeRefused()
    {
        string huge = "{\"text\":\"" + new string('a', LocalSiteRoutes.MaxBodyBytes) + "\"}";

        using HttpResponseMessage response = await _site.PostAsync("/api/notes", huge);

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        _world.Notes.Operations.ShouldNotContain(operation => operation.StartsWith("create", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData("multipart/form-data; boundary=x")]
    public async Task ABodyThatIsntJson_Should_Be415(string contentType)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/notes");
        request.Headers.Add("Origin", _site.Origin);
        request.Headers.Add("X-MySync", "1");
        request.Content = new StringContent("text=hello", Encoding.UTF8);
        request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);

        using HttpResponseMessage response = await _site.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    public async Task MalformedJson_Should_Be400(string body)
    {
        using HttpResponseMessage response = await _site.PostAsync("/api/push", body);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("Web.InvalidRequest");
    }

    [Fact]
    public async Task TheToken_Should_AppearInNoResponse_AndNoLogLine()
    {
        List<HttpResponseMessage> responses =
        [
            await _site.Anonymous.GetAsync("/?t=" + SiteHarness.Token, TestContext.Current.CancellationToken),
            await _site.Anonymous.GetAsync("/?t=wrong", TestContext.Current.CancellationToken),
            await _site.GetAsync("/"),
            await _site.GetAsync("/api/state"),
            await _site.GetAsync("/api/download?path=nothing"),
            await _site.PostAsync("/api/sync", "{not json"),
            await _site.PostAsync("/api/rescan"),
        ];
        await _world.Machine("laptop").Session.WhenIdleAsync();

        foreach (HttpResponseMessage response in responses)
        {
            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain(SiteHarness.Token);
            foreach ((string name, IEnumerable<string> values) in response.Headers.Concat(response.Content.Headers))
            {
                if (!name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                {
                    values.ShouldAllBe(value => !value.Contains(SiteHarness.Token, StringComparison.Ordinal));
                }
            }

            response.Dispose();
        }

        _site.Logs.Lines.ShouldNotBeEmpty();
        _site.Logs.Lines.ShouldAllBe(line => !line.Contains(SiteHarness.Token, StringComparison.Ordinal));
    }

    [Fact]
    public void TheTokenOfAServer_Should_BeNewEachStart_And32Bytes()
    {
        var one = SessionToken.New();
        var two = SessionToken.New();

        one.Value.ShouldNotBe(two.Value);
        one.Value.Length.ShouldBe(43); // 32 bytes, base64url without padding
        one.ToString().ShouldBe("***");
        one.Matches(one.Value).ShouldBeTrue();
        one.Matches(two.Value).ShouldBeFalse();
        one.Matches(null).ShouldBeFalse();
        one.Matches(one.Value[..^1]).ShouldBeFalse();
    }

    [Fact]
    public async Task TheServer_Should_ListenOnLoopbackOnly()
    {
        _site.Server.Origin.ShouldStartWith("http://127.0.0.1:");
        System.Net.IPAddress[] others =
        [
            .. System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(nic => nic.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                .SelectMany(nic => nic.GetIPProperties().UnicastAddresses)
                .Select(unicast => unicast.Address)
                .Where(address => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(address)),
        ];
        Assert.SkipWhen(others.Length == 0, "This machine has no address other than loopback.");

        foreach (System.Net.IPAddress address in others)
        {
            using System.Net.Sockets.TcpClient client = new();
            await Should.ThrowAsync<System.Net.Sockets.SocketException>(() => client.ConnectAsync(address, _site.Server.Port, TestContext.Current.CancellationToken).AsTask());
        }

        using System.Net.Sockets.TcpClient ipv6 = new(System.Net.Sockets.AddressFamily.InterNetworkV6);
        await Should.ThrowAsync<System.Net.Sockets.SocketException>(() => ipv6.ConnectAsync(System.Net.IPAddress.IPv6Loopback, _site.Server.Port, TestContext.Current.CancellationToken).AsTask());
    }

    [Fact]
    public async Task APortInUse_Should_BeAClearError()
    {
        WebMachine other = _world.Machine("laptop");
        LocalSiteSettings settings = new(
            other.Session,
            new Assets.PlaceholderLocalSiteAssets(),
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
            text => text,
            new LocalSiteOptions(_site.Server.Port, "/x", null, null, "1"));

        SharedKernel.Result<LocalSiteServer> second = await LocalSiteServer.StartAsync(settings, TestContext.Current.CancellationToken);

        second.IsFailure.ShouldBeTrue();
        second.Error.Code.ShouldBe("Web.PortInUse");
    }
}
