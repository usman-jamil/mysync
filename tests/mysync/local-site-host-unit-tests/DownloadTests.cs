using System.Net;
using System.Text;
using MySync.Domain.Content;
using MySync.LocalSiteHost.Hosting;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.LocalSiteHost.UnitTests;

/// <summary><c>GET /api/download</c>: the share's version of a file, always an attachment, checked while it streams (CLAUDE.md §10g).</summary>
public sealed class DownloadTests : IAsyncLifetime
{
    private static readonly string Log = string.Concat(Enumerable.Range(0, 400).Select(i => $"line {i} of a log that compresses well\n"));

    private readonly WebWorld _world = new();
    private WebMachine _laptop = null!;
    private SiteHarness _site = null!;

    public async ValueTask InitializeAsync()
    {
        _laptop = _world.Machine("laptop");
        _laptop
            .Write("logs/app.log", Log)
            .Write("small.txt", "tiny")
            .Write("page.html", "<script>alert(1)</script>")
            .Write("image.svg", "<svg onload=\"alert(1)\"/>")
            .Write("docs/We \"said\" ñandú 日本.txt", "quoted");
        await _laptop.CreateAsync("app-config");
        _site = await SiteHarness.StartAsync(_laptop);
    }

    public ValueTask DisposeAsync() => _site.DisposeAsync();

    [Theory]
    [InlineData("logs/app.log", "gzip")]
    [InlineData("small.txt", null)]
    public async Task ADownload_Should_BeTheExactBytes_RawOrCompressed(string path, string? storedAs)
    {
        string expected = path == "small.txt" ? "tiny" : Log;
        _world.Store.ContentEncodingOf(ShareIdOf(), ManifestBuilder.HashOf(expected)).ShouldBe(storedAs);
        int writes = _world.Store.Writes;

        using HttpResponseMessage response = await _site.GetAsync("/api/download?path=" + Uri.EscapeDataString(path));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe(expected);
        response.Content.Headers.ContentLength.ShouldBe(Encoding.UTF8.GetByteCount(expected));
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/octet-stream");
        response.Content.Headers.ContentDisposition!.DispositionType.ShouldBe("attachment");
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldBe("sandbox");
        response.Headers.GetValues("X-Content-Type-Options").Single().ShouldBe("nosniff");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        _world.Store.Writes.ShouldBe(writes);
        _laptop.Folder.StagedFileCount.ShouldBe(0);
    }

    [Theory]
    [InlineData("page.html")]
    [InlineData("image.svg")]
    public async Task HtmlAndSvg_Should_StillArriveAsOctetStreamAttachments(string path)
    {
        using HttpResponseMessage response = await _site.GetAsync("/api/download?path=" + path);

        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/octet-stream");
        response.Content.Headers.ContentDisposition!.DispositionType.ShouldBe("attachment");
        response.Content.Headers.ContentDisposition.FileNameStar.ShouldBe(path);
    }

    [Fact]
    public async Task AnAwkwardName_Should_BeEncodedSafely()
    {
        using HttpResponseMessage response = await _site.GetAsync("/api/download?path=" + Uri.EscapeDataString("docs/We \"said\" ñandú 日本.txt"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string header = response.Content.Headers.GetValues("Content-Disposition").Single();
        header.ShouldBe("attachment; filename=\"We _said_ _and_ __.txt\"; filename*=UTF-8''We%20%22said%22%20%C3%B1and%C3%BA%20%E6%97%A5%E6%9C%AC.txt");
        response.Content.Headers.ContentDisposition!.FileNameStar.ShouldBe("We \"said\" ñandú 日本.txt");
    }

    [Theory]
    [InlineData("a/b\\c.txt", "attachment; filename=\"abc.txt\"; filename*=UTF-8''abc.txt")]
    [InlineData("tab\there\u0007.txt", "attachment; filename=\"tabhere.txt\"; filename*=UTF-8''tabhere.txt")]
    [InlineData("100%;x.txt", "attachment; filename=\"100__x.txt\"; filename*=UTF-8''100%25%3Bx.txt")]
    [InlineData("/\\", "attachment; filename=\"download\"; filename*=UTF-8''download")]
    [InlineData("..", "attachment; filename=\"download\"; filename*=UTF-8''download")]
    public void TheDisposition_Should_DropSeparatorsAndControlCharacters(string name, string expected) =>
        DownloadRoute.ContentDisposition(name).ShouldBe(expected);

    [Theory]
    [InlineData("nothing.txt", HttpStatusCode.NotFound, "Session.NotInShare")]
    [InlineData("logs", HttpStatusCode.BadRequest, "Session.FolderInShare")]
    [InlineData("../outside.txt", HttpStatusCode.BadRequest, null)]
    [InlineData("/etc/passwd", HttpStatusCode.BadRequest, null)]
    public async Task APathThatIsntAFile_Should_BeRefused(string path, HttpStatusCode status, string? code)
    {
        using HttpResponseMessage response = await _site.GetAsync("/api/download?path=" + Uri.EscapeDataString(path));

        response.StatusCode.ShouldBe(status);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        if (code is not null)
        {
            body.ShouldContain(code);
        }

        if (code == "Session.FolderInShare")
        {
            body.ShouldContain("mysync pull");
        }
    }

    [Fact]
    public async Task AHashMismatch_Should_AbortTheConnection()
    {
        _world.Store.DownloadStream = (hash, bytes) => new MemoryStream([.. bytes.Select(b => (byte)(b ^ 1))]);

        await Should.ThrowAsync<HttpRequestException>(async () =>
        {
            using HttpResponseMessage response = await _site.GetStreamingAsync("/api/download?path=small.txt");
            await using Stream body = await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken);
            await body.CopyToAsync(Stream.Null, TestContext.Current.CancellationToken);
        });
        _site.Logs.Lines.ShouldContain(line => line.Contains("the download of small.txt was stopped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALargeFile_WithAMismatchAtTheEnd_Should_NeverArriveComplete()
    {
        string big = string.Concat(Enumerable.Range(0, 30_000).Select(i => $"{i:000000} some text that doesn't repeat {i * 7919 % 10007}\n"));
        WebMachine laptop = _laptop.Write("big.txt", big);
        await laptop.SyncAsync();
        byte[] original = Encoding.UTF8.GetBytes(big);
        ContentHash hash = ManifestBuilder.HashOf(big);
        _world.Store.DownloadStream = (h, bytes) =>
        {
            if (h != hash)
            {
                return new MemoryStream(bytes);
            }

            byte[] wrong = [.. original];
            wrong[^1] ^= 1; // decoded, it differs only in its last byte
            return new MemoryStream(_world.Store.ContentEncodingOf(ShareIdOf(), hash) == "gzip" ? Gzip(wrong) : wrong);
        };

        long received = 0;
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stalled.CancelAfter(TimeSpan.FromSeconds(15));
        Exception failure = await Should.ThrowAsync<Exception>(async () =>
        {
            using HttpResponseMessage response = await _site.GetStreamingAsync("/api/download?path=big.txt");
            await using Stream body = await response.Content.ReadAsStreamAsync(stalled.Token);
            byte[] buffer = new byte[65536];
            int read;
            while ((read = await body.ReadAsync(buffer, stalled.Token)) > 0)
            {
                received += read;
            }
        });

        // The last chunk was held back and the connection aborted: the browser reports a failed download.
        received.ShouldBeLessThan(original.Length);
        _site.Logs.Lines.ShouldContain(line => line.Contains("the download of big.txt was stopped", StringComparison.Ordinal));

        // Kestrel's abort closes with a reset, and a loaded macOS sometimes drops a reset on loopback (seen
        // with netstat: the server's side gone, the client's still ESTABLISHED; about 1 run in 50 on a busy
        // Mac, and it hung CI for hours). The file still never arrives complete; only the end is a stall.
        if (failure is not OperationCanceledException || !stalled.IsCancellationRequested)
        {
            failure.ShouldBeAssignableTo<IOException>();
        }
    }

    [Fact]
    public async Task ADownload_DuringASync_Should_Work()
    {
        WebMachine server = _world.Machine("server");
        await server.CloneAsync("app-config");
        server.Write("incoming.txt", "from the server");
        await server.SyncAsync();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ContentHash held = ManifestBuilder.HashOf("from the server");
        _world.Store.DownloadStream = (hash, bytes) => hash == held ? new HeldStream(bytes, started, release.Task) : new MemoryStream(bytes);
        using HttpResponseMessage sync = await _site.PostAsync("/api/sync");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        using HttpResponseMessage response = await _site.GetAsync("/api/download?path=small.txt");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("tiny");
        _laptop.Session.Running.ShouldNotBeNull();
        release.TrySetResult();
        await _laptop.Session.WhenIdleAsync();
    }

    [Fact]
    public async Task TheShareVersion_Should_BeServed_ForAFileChangedHere()
    {
        _laptop.Write("small.txt", "changed here, not synced");

        using HttpResponseMessage response = await _site.GetAsync("/api/download?path=small.txt");

        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("tiny");
    }

    [Fact]
    public async Task TheFifthDownloadAtOnce_Should_Be429()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int opened = 0;
        TaskCompletionSource allFour = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _world.Store.DownloadStream = (hash, bytes) =>
        {
            if (Interlocked.Increment(ref opened) == DownloadRoute.MaxConcurrent)
            {
                allFour.TrySetResult();
            }

            return new HeldStream(bytes, new TaskCompletionSource(), release.Task);
        };
        List<Task<HttpResponseMessage>> four = [.. Enumerable.Range(0, DownloadRoute.MaxConcurrent)
            .Select(_ => _site.GetStreamingAsync("/api/download?path=small.txt"))];
        await allFour.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        using HttpResponseMessage fifth = await _site.GetAsync("/api/download?path=small.txt");

        fifth.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await fifth.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("Web.TooManyDownloads");
        release.TrySetResult();
        foreach (HttpResponseMessage response in await Task.WhenAll(four))
        {
            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("tiny");
            response.Dispose();
        }

        using HttpResponseMessage after = await _site.GetAsync("/api/download?path=small.txt");
        after.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private MySync.Domain.Shares.ShareId ShareIdOf() => _laptop.Session.Status?.ShareId ?? ShareIdFromStore();

    private MySync.Domain.Shares.ShareId ShareIdFromStore()
    {
        string name = _world.Store.BlobNames.First(blob => blob.StartsWith("shares/", StringComparison.Ordinal));
        return MySync.Domain.Shares.ShareId.TryParse(name.Split('/')[1], out MySync.Domain.Shares.ShareId? id) ? id : throw new InvalidOperationException(name);
    }

    private static byte[] Gzip(byte[] content)
    {
        using MemoryStream output = new();
        using (System.IO.Compression.GZipStream gzip = new(output, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(content);
        }

        return output.ToArray();
    }
}
