using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using MySync.Domain.State;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>
/// <c>mysync web</c>'s start-up and stopping (CLAUDE.md §10g), through the built binary with storage
/// settings that point at a closed local port: the refusals happen before anything listens, and a
/// started server answers, holds the interface lock and stops as it should, without test storage.
/// The flows on real storage are in <see cref="WebFlowCliTests"/>.
/// </summary>
public sealed class WebCliTests : IDisposable
{
    private static readonly Dictionary<string, string?> NoStorage = new()
    {
        ["AZURE_STORAGE_CONNECTION_STRING"] = "DefaultEndpointsProtocol=http;AccountName=nostorage;AccountKey=c2VjcmV0LWtleS1mb3ItdGVzdHM=;BlobEndpoint=http://127.0.0.1:9/nostorage",
        ["MYSYNC_CONTAINER"] = "mysync",
    };

    private readonly TempShareFolder _folder = new();

    [Theory]
    [InlineData("80")]
    [InlineData("1023")]
    [InlineData("65536")]
    public async Task APortOutOfRange_Should_Exit2_BeforeAnything(string port)
    {
        WriteShareState();

        CliResult result = await CliProcess.RunWithoutStorageAsync(_folder.Path, "web", "--no-open", "--port", port);

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain("--port must be between 1024 and 65535");
        result.StdOut.ShouldBeEmpty();
        _folder.Exists(StateFileNames.InterfaceLock).ShouldBeFalse();
    }

    [Fact]
    public async Task AFolderThatIsNotAShare_Should_Exit4_WithoutListening()
    {
        CliResult result = await CliProcess.RunWithoutStorageAsync(_folder.Path, "web", "--no-open");

        result.ExitCode.ShouldBe(4, result.ToString());
        result.StdErr.ShouldContain("mysync init");
        result.StdOut.ShouldBeEmpty(); // no link: nothing listened
        _folder.Exists(StateFileNames.InterfaceLock).ShouldBeFalse();
    }

    [Fact]
    public async Task APortInUse_Should_Exit2()
    {
        WriteShareState();
        using TcpListener taken = new(IPAddress.Loopback, 0);
        taken.Start();
        int port = ((IPEndPoint)taken.LocalEndpoint).Port;

        CliResult result = await CliProcess.RunWithoutStorageAsync(_folder.Path, "web", "--no-open", "--port", port.ToString(CultureInfo.InvariantCulture));

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain($"Port {port} on 127.0.0.1 is already in use");
        result.StdOut.ShouldBeEmpty();
    }

    [Fact]
    public async Task AStartedServer_Should_PrintThreeLines_HoldTheLock_AndQuitWithZero()
    {
        WriteShareState();
        await using var web = RunningCli.Start(_folder.Path, NoStorage, "web", "--no-open");
        string url = await ReadLinkAsync(web);
        int port = new Uri(url).Port;

        using WebPage page = await WebPage.OpenAsync(url);
        JsonElement state = await page.StateAsync();
        state.GetProperty("share").GetProperty("shareId").GetString().ShouldBe(ShareId);

        // The lock names this web and its port, never the token; a second web is refused with both.
        if (!OperatingSystem.IsWindows())
        {
            string lockText = await ReadLockAsync();
            lockText.ShouldBe(string.Create(CultureInfo.InvariantCulture, $"{web.ProcessId}\nweb\n{port}\n"));
            lockText.ShouldNotContain(new Uri(url).Query[3..]);
        }

        CliResult second = await CliProcess.RunWithoutStorageAsync(_folder.Path, "web", "--no-open");
        second.ExitCode.ShouldBe(6, second.ToString());
        second.StdErr.ShouldContain("mysync web is already running in this folder");
        if (!OperatingSystem.IsWindows())
        {
            second.StdErr.ShouldContain(string.Create(CultureInfo.InvariantCulture, $"(process {web.ProcessId}, port {port})"));
        }

        // A tui in the same folder too (it needs a terminal to get as far as the lock).
        CliResult? tui = await CliProcess.RunInTerminalAsync(_folder.Path, NoStorage, 100, 30, "tui");
        if (tui is not null)
        {
            tui.ExitCode.ShouldBe(6, tui.ToString());
            tui.StdOut.ShouldContain("mysync web is already running in this folder");
        }

        await page.PostOkAsync("/api/quit");

        (await web.WaitForExitAsync()).ShouldBe(0, web.ToString());
        web.StdOut.Count.ShouldBe(3, web.ToString()); // and nothing after the link
        _folder.Exists(StateFileNames.InterfaceLock).ShouldBeFalse();
        web.StdErr.ShouldNotContain(new Uri(url).Query[3..]); // the token is never logged
    }

    [Fact]
    public async Task Json_Should_BeOneDocument_WhenItListens()
    {
        WriteShareState();
        await using var web = RunningCli.Start(_folder.Path, NoStorage, "web", "--no-open", "--json");

        string document = await ReadJsonDocumentAsync(web);
        using var json = JsonDocument.Parse(document);
        JsonElement root = json.RootElement;
        root.EnumerateObject().Select(property => property.Name).ShouldBe(["command", "url", "port", "folder", "shareId", "shareName"]);
        root.GetProperty("command").GetString().ShouldBe("web");
        root.GetProperty("shareId").GetString().ShouldBe(ShareId);
        root.GetProperty("folder").GetString()!.ShouldEndWith(Path.DirectorySeparatorChar + Path.GetFileName(_folder.Path)); // macOS: /private/var for /var
        root.GetProperty("shareName").ValueKind.ShouldBe(JsonValueKind.Null); // no name could be read: storage is unreachable
        int port = root.GetProperty("port").GetInt32();
        new Uri(root.GetProperty("url").GetString()!).Port.ShouldBe(port);

        using WebPage page = await WebPage.OpenAsync(root.GetProperty("url").GetString()!);
        await page.PostOkAsync("/api/quit");
        (await web.WaitForExitAsync()).ShouldBe(0, web.ToString());
        string.Join('\n', web.StdOut).ShouldBe(document); // nothing else on stdout
    }

    [Theory]
    [InlineData("TERM")]
    [InlineData("INT")]
    public async Task ASignal_WhileAJobRuns_Should_CancelIt_AndExitZero(string signal)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Signals are sent with kill.");
        WriteShareState();
        await using var web = RunningCli.Start(_folder.Path, NoStorage, "web", "--no-open");
        using WebPage page = await WebPage.OpenAsync(await ReadLinkAsync(web));

        // The first rescan is still retrying the unreachable storage: a job is running.
        JsonElement state = await page.StateAsync();
        state.GetProperty("running").ValueKind.ShouldBe(JsonValueKind.Object, state.ToString());

        await web.SignalAsync(signal);

        (await web.WaitForExitAsync(TimeSpan.FromSeconds(30))).ShouldBe(0, web.ToString());
        _folder.Exists(StateFileNames.InterfaceLock).ShouldBeFalse();
    }

    [Fact]
    public async Task AnSshSession_Should_PrintTheTunnel_OnStdErr_AndOpenNoBrowser()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Signals are sent with kill.");
        WriteShareState();
        Dictionary<string, string?> ssh = new(NoStorage) { ["SSH_CONNECTION"] = "10.0.0.2 51000 10.0.0.1 22" };

        // No --no-open: over SSH no browser is opened anyway.
        await using var web = RunningCli.Start(_folder.Path, ssh, "web");
        string url = await ReadLinkAsync(web);
        int port = new Uri(url).Port;
        await web.SignalAsync("TERM");

        (await web.WaitForExitAsync()).ShouldBe(0, web.ToString());
        web.StdOut.Count.ShouldBe(3, web.ToString());
        web.StdErr.ShouldContain(string.Create(CultureInfo.InvariantCulture, $"ssh -L {port}:127.0.0.1:{port} "));
    }

    public void Dispose() => _folder.Dispose();

    private const string ShareId = "0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10";

    /// <summary>The three lines, then the link out of the second.</summary>
    private async Task<string> ReadLinkAsync(RunningCli web)
    {
        (await web.NextLineAsync()).ShouldBe($"mysync web · {ShareId}", web.ToString());
        string open = await web.NextLineAsync();
        open.ShouldStartWith("  Open:  http://127.0.0.1:");
        (await web.NextLineAsync()).ShouldBe("  Press Ctrl+C to stop.");
        return open["  Open:  ".Length..];
    }

    private static async Task<string> ReadJsonDocumentAsync(RunningCli web)
    {
        List<string> lines = [];
        do
        {
            lines.Add(await web.NextLineAsync());
        }
        while (lines[^1] != "}");

        return string.Join('\n', lines);
    }

    private async Task<string> ReadLockAsync()
    {
        // The holder locks it against .NET readers on Unix: read it as cat would.
        using System.Diagnostics.Process cat = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cat")
        {
            ArgumentList = { Path.Combine(_folder.Path, StateFileNames.InterfaceLock) },
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        string text = await cat.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await cat.WaitForExitAsync(TestContext.Current.CancellationToken);
        return text;
    }

    /// <summary>A <c>.mysynctool</c> for the closed-port account: a share as far as the folder knows.</summary>
    private void WriteShareState() => _folder.WriteFile(StateFileNames.State, $$"""
        {
          "formatVersion": 1,
          "provider": "azure-blob",
          "accountName": "nostorage",
          "container": "mysync",
          "shareId": "{{ShareId}}",
          "baseRevision": 1,
          "base": {},
          "hashCache": {},
          "conflicts": []
        }
        """);
}
