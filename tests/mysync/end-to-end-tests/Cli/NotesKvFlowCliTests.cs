using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>The notes and pairs flow through the built binary on real Azure storage.</summary>
public sealed class AzureNotesKvFlowCliTests(StorageFixture storage) : NotesKvFlowCliTests(storage, storage.Azure);

/// <summary>The same on a real S3 bucket (at the bucket's root, as the CLI has no test prefix; removed afterwards).</summary>
public sealed class S3NotesKvFlowCliTests(StorageFixture storage) : NotesKvFlowCliTests(storage, storage.S3);

/// <summary>
/// Notes and pairs as people use them (CLAUDE.md §10e, §10f): machine A writes by argument, pipe and
/// file; machine B, in its clone, reads them byte for byte, exports them in every format and deletes
/// one; a server with no clone writes a note and reads a pair with <c>--share</c>; <c>delete</c> removes
/// them. Every step is the built <c>mysync</c> as a process. Written once, run once per provider.
/// </summary>
public abstract class NotesKvFlowCliTests : IDisposable
{
    private const string Password = "p@ss 'single' \"double\" $HOME `id` \\ end";

    // Several lines, a trailing newline and CRLF in the middle: kept exactly with --exact.
    private const string Certificate = "-----BEGIN CERTIFICATE-----\nMIIB\r\nAbC=\n-----END CERTIFICATE-----\n";

    private readonly StorageFixture _storage;
    private readonly Backend _backend;
    private readonly string _place;
    private readonly TempShareFolder _a = new();
    private readonly TempShareFolder _b = new();
    private readonly TempShareFolder _server = new();
    private readonly string _name = "nkvcli-" + Guid.NewGuid().ToString("N")[..12];

    protected NotesKvFlowCliTests(StorageFixture storage, Backend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _storage = storage;
        _backend = backend;
        _place = backend.NewPlace();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TwoMachinesAndAServer_Should_ShareNotesAndPairs_ByteForByte()
    {
        _a.WriteFile("docs/readme.md", "# readme\n");
        JsonElement created = await JsonAsync(_a.Path, null, "init", "--name", _name, "--json");
        string shareId = created.GetProperty("shareId").GetString()!;
        try
        {
            await OkAsync(_a.Path, null, "sync");
            await OkAsync(_b.Path, null, "clone", _name, "copy");
            string copy = Path.Combine(_b.Path, "copy");

            // A: a note by argument, then one piped in (CRLF and trailing blanks normalised).
            string first = (await JsonAsync(_a.Path, null, "notes", "add", "Deployed 1.4 to staging", "--json")).GetProperty("shortId").GetString()!;
            await Task.Delay(20, Ct); // distinct milliseconds, so "newest first" is certain
            await OkAsync(_a.Path, Encoding.UTF8.GetBytes("Rollback plan:\r\n  1. stop web01\r\n  2. restore\r\n\r\n"), "notes", "add");

            // B, in its clone: both, newest first; one shown by its short ID, exactly.
            JsonElement listed = await JsonAsync(copy, null, "notes", "--json");
            listed.GetProperty("total").GetInt32().ShouldBe(2);
            listed.GetProperty("notes").EnumerateArray().Select(note => note.GetProperty("text").GetString()).ShouldBe(
                ["Rollback plan:\n  1. stop web01\n  2. restore", "Deployed 1.4 to staging"]);
            (await RunAsync(copy, null, "notes", "show", first)).StdOut.ShouldBe("Deployed 1.4 to staging\n");

            // A: a secret piped in (its trailing newline trimmed), a certificate from a file kept exactly, and a key no shell can hold.
            await OkAsync(_a.Path, Encoding.UTF8.GetBytes(Password + "\n"), "kv", "set", "DB_PASSWORD");
            await File.WriteAllTextAsync(Path.Combine(_a.Path, "cert.pem"), Certificate, Ct);
            await OkAsync(_a.Path, null, "kv", "set", "TLS_CERT", "--file", "cert.pem", "--exact");
            await OkAsync(_a.Path, null, "kv", "set", "app.name", "billing");

            // B: both values byte for byte, the keys in order.
            (await GetBytesAsync(copy, "DB_PASSWORD")).ShouldBe(Encoding.UTF8.GetBytes(Password));
            (await GetBytesAsync(copy, "TLS_CERT")).ShouldBe(Encoding.UTF8.GetBytes(Certificate));
            JsonElement keys = await JsonAsync(copy, null, "kv", "--json");
            keys.GetProperty("keys").EnumerateArray().Select(key => key.GetProperty("key").GetString()).ShouldBe(["DB_PASSWORD", "TLS_CERT", "app.name"]);

            await CheckExportsAsync(copy);

            // B deletes one; A no longer sees it.
            await OkAsync(copy, null, "kv", "delete", "app.name");
            (await RunAsync(_a.Path, null, "kv", "get", "app.name")).ExitCode.ShouldBe(8);

            // A server with no clone: a note and a pair through --share, nothing written to its folder.
            await OkAsync(_server.Path, null, "notes", "add", "web01 patched", "--share", _name);
            (await GetBytesAsync(_server.Path, "DB_PASSWORD", "--share", _name)).ShouldBe(Encoding.UTF8.GetBytes(Password));
            Directory.EnumerateFileSystemEntries(_server.Path).ShouldBeEmpty();
            (await JsonAsync(_a.Path, null, "notes", "--json")).GetProperty("total").GetInt32().ShouldBe(3);

            // Notes and pairs made no revision: the share is still at the first sync's.
            (await JsonAsync(_a.Path, null, "info", "--json")).GetProperty("remoteRevision").GetInt64().ShouldBe(2);

            JsonElement deleted = await JsonAsync(_a.Path, null, "delete", "--yes", "--json");
            deleted.GetProperty("notesRemoved").GetInt32().ShouldBe(3);
            deleted.GetProperty("keysRemoved").GetInt32().ShouldBe(2);
            (await RunAsync(_server.Path, null, "notes", "--share", _name)).ExitCode.ShouldBe(8);
        }
        finally
        {
            if (_backend is S3Backend)
            {
                await _storage.S3Storage.DeleteAsync(_storage.S3Storage.Bucket, [.. await _storage.S3Storage.ListAsync($"shares/{shareId}/"), .. await _storage.S3Storage.ListAsync($"aliases/{_name}")]);
            }
        }
    }

    /// <summary>Every format, checked by what a reader of it gets back: JSON parsed, the shell format run by <c>sh</c>, PowerShell's by <c>pwsh</c> when installed.</summary>
    private async Task CheckExportsAsync(string folder)
    {
        JsonElement json = await JsonAsync(folder, null, "kv", "export", "--format", "json");
        json.GetProperty("DB_PASSWORD").GetString().ShouldBe(Password);
        json.GetProperty("TLS_CERT").GetString().ShouldBe(Certificate);
        json.GetProperty("app.name").GetString().ShouldBe("billing");

        CliResult dotenv = await RunAsync(folder, null, "kv", "export", "--format", "dotenv");
        dotenv.ExitCode.ShouldBe(0, dotenv.ToString());
        dotenv.StdOut.ShouldStartWith("DB_PASSWORD=\"");
        dotenv.StdOut.ShouldNotContain("app.name");
        dotenv.StdErr.ShouldContain("app.name was left out");

        CliResult shell = await RunAsync(folder, null, "kv", "export", "--format", "shell");
        shell.ExitCode.ShouldBe(0, shell.ToString());
        if (!OperatingSystem.IsWindows())
        {
            string script = Path.Combine(folder, "..", "env.sh");
            await File.WriteAllTextAsync(script, shell.StdOut, Ct);
            (await RunProgramAsync("/bin/sh", "-c", $". '{script}'; printf %s \"$DB_PASSWORD\"")).ShouldBe(Password);
            (await RunProgramAsync("/bin/sh", "-c", $". '{script}'; printf %s \"$TLS_CERT\"")).ShouldBe(Certificate);
            File.Delete(script);
        }

        CliResult powershell = await RunAsync(folder, null, "kv", "export", "--format", "powershell");
        powershell.ExitCode.ShouldBe(0, powershell.ToString());
        powershell.StdOut.ShouldContain("$env:DB_PASSWORD = ");
        if (FindOnPath("pwsh") is { } pwsh)
        {
            string script = Path.Combine(folder, "..", "env.ps1");
            await File.WriteAllTextAsync(script, powershell.StdOut, Ct);
            (await RunProgramAsync(pwsh, "-NoProfile", "-Command", $". '{script}'; [Console]::Out.Write($env:DB_PASSWORD)")).ShouldBe(Password);
            File.Delete(script);
        }
    }

    private static string? FindOnPath(string program) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator)
            .Select(folder => Path.Combine(folder, program))
            .FirstOrDefault(File.Exists);

    private static async Task<string> RunProgramAsync(string program, params string[] arguments)
    {
        ProcessStartInfo start = new(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        string output = await process.StandardOutput.ReadToEndAsync(Ct);
        string error = await process.StandardError.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        process.ExitCode.ShouldBe(0, error);
        return output;
    }

    private async Task<byte[]> GetBytesAsync(string folder, params string[] arguments)
    {
        (CliResult result, byte[] bytes) = await CliProcess.RunWithInputAsync(folder, Settings(), null, ["kv", "get", .. arguments]);
        result.ExitCode.ShouldBe(0, result.ToString());
        return bytes;
    }

    private async Task OkAsync(string folder, byte[]? input, params string[] arguments)
    {
        CliResult result = await RunAsync(folder, input, arguments);
        result.ExitCode.ShouldBe(0, result.ToString());
    }

    private async Task<JsonElement> JsonAsync(string folder, byte[]? input, params string[] arguments)
    {
        CliResult result = await RunAsync(folder, input, arguments);
        result.ExitCode.ShouldBe(0, result.ToString());
        using var json = JsonDocument.Parse(result.StdOut);
        return json.RootElement.Clone();
    }

    private async Task<CliResult> RunAsync(string folder, byte[]? input, params string[] arguments) =>
        (await CliProcess.RunWithInputAsync(folder, Settings(), input, arguments)).Result;

    // The backend's settings for this test's place: an Azure container of its own; on S3 the bucket (the CLI has no prefix).
    private Dictionary<string, string?> Settings() => _backend.Settings(_place);

    public void Dispose()
    {
        _a.Dispose();
        _b.Dispose();
        _server.Dispose();
        GC.SuppressFinalize(this);
    }
}
