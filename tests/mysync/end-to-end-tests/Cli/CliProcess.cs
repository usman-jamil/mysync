using System.Diagnostics;
using System.Text;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>What one run of <c>mysync</c> left behind: exit code, stdout and stderr, kept apart.</summary>
internal sealed record CliResult(int ExitCode, string StdOut, string StdErr)
{
    public override string ToString() => $"exit {ExitCode}\n--- stdout\n{StdOut}\n--- stderr\n{StdErr}";
}

/// <summary>
/// Runs the built <c>mysync</c> as a separate process, the only honest way to check exit codes,
/// the stdout/stderr split and how it behaves without a terminal (CLAUDE.md §4, §10). The
/// developer's own <c>AZURE_*</c> and <c>MYSYNC_*</c> variables never reach it; the <c>AWS_*</c>
/// ones do, as the standard credential chain the S3 runs sign with (CI: the test IAM user's keys).
/// </summary>
internal static class CliProcess
{
    /// <summary>
    /// A published binary to run instead of the build's <c>mysync.dll</c>: CI sets it to the trimmed
    /// release build (<c>tools/release/publish.sh</c>), so the same tests check that nothing they need
    /// was trimmed away.
    /// </summary>
    public const string BinaryVariable = "MYSYNC_TEST_CLI";

    private static readonly Lazy<string[]> Command = new(FindCommand);

    /// <summary>How <c>mysync</c> is started here: the binary in <see cref="BinaryVariable"/>, or <c>dotnet</c> and <c>mysync.dll</c>.</summary>
    public static IReadOnlyList<string> CommandLine => Command.Value;

    /// <summary>A published binary runs (see <see cref="BinaryVariable"/>), not <c>dotnet mysync.dll</c>.</summary>
    public static bool IsPublishedBinary => Environment.GetEnvironmentVariable(BinaryVariable) is { Length: > 0 };

    /// <summary>
    /// A run whose Azure settings are valid but point at a closed local port: for usage errors that
    /// must be reported before any storage call. Needs no test storage, sends nothing off the machine,
    /// and a command that did reach storage would fail with another exit code.
    /// </summary>
    public static Task<CliResult> RunWithoutStorageAsync(string workingDirectory, params string[] arguments) =>
        RunAsync(workingDirectory, new Dictionary<string, string?>
        {
            ["AZURE_STORAGE_CONNECTION_STRING"] = "DefaultEndpointsProtocol=http;AccountName=nostorage;AccountKey=c2VjcmV0LWtleS1mb3ItdGVzdHM=;BlobEndpoint=http://127.0.0.1:9/nostorage",
            ["MYSYNC_CONTAINER"] = "mysync",
        }, arguments);

    public static async Task<CliResult> RunAsync(string workingDirectory, IReadOnlyDictionary<string, string?> environment, params string[] arguments) =>
        (await RunForBytesAsync(workingDirectory, environment, arguments)).Result;

    /// <summary>
    /// A run inside a pseudo-terminal of <paramref name="columns"/> × <paramref name="rows"/>
    /// (<c>script</c>, on Linux and macOS), for <c>mysync tui</c>'s start-up checks. Stdout and stderr
    /// arrive together, as on a real terminal. <c>null</c> where there is no <c>script</c> (Windows).
    /// </summary>
    public static async Task<CliResult?> RunInTerminalAsync(string workingDirectory, IReadOnlyDictionary<string, string?> environment, int columns, int rows, params string[] arguments)
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/usr/bin/script"))
        {
            return null;
        }

        static string Quote(string text) => "'" + text.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
        string command = string.Join(' ', Command.Value.Concat(arguments).Select(Quote));
        string shell = $"stty cols {columns} rows {rows}; exec {command}";
        string[] script = OperatingSystem.IsMacOS()
            ? ["-q", "/dev/null", "/bin/sh", "-c", shell]
            : ["-qec", shell, "/dev/null"];
        return await RunProgramAsync("/usr/bin/script", workingDirectory, environment, script);
    }

    private static async Task<CliResult> RunProgramAsync(string program, string workingDirectory, IReadOnlyDictionary<string, string?> environment, string[] arguments)
    {
        ProcessStartInfo start = new(program)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (string name in start.Environment.Keys.ToList())
        {
            if (name.StartsWith("MYSYNC_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("AZURE_", StringComparison.OrdinalIgnoreCase))
            {
                start.Environment.Remove(name);
            }
        }

        foreach ((string name, string? value) in environment)
        {
            start.Environment[name] = value;
        }

        using Process process = Process.Start(start)!;
        process.StandardInput.Close();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Task<string> stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return new CliResult(process.ExitCode, (await stdout).Replace("\r\n", "\n", StringComparison.Ordinal), await stderr);
    }

    /// <summary>
    /// How every run starts: the built <c>mysync</c> (or <see cref="BinaryVariable"/>'s), in that folder,
    /// with stdin, stdout and stderr redirected, and the developer's own settings removed.
    /// </summary>
    public static ProcessStartInfo StartInfo(string workingDirectory, IReadOnlyDictionary<string, string?> environment, IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(arguments);
        ProcessStartInfo start = new(Command.Value[0])
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        foreach (string part in Command.Value.Skip(1))
        {
            start.ArgumentList.Add(part);
        }

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return Cleaned(start, environment);
    }

    /// <summary>
    /// Any other program (a shell running documented mysync lines) started like <see cref="StartInfo"/>:
    /// in that folder, everything redirected, the developer's own settings removed, <paramref name="environment"/> added.
    /// </summary>
    public static Task<(CliResult Result, byte[] StdOut)> RunOtherAsync(
        string program, IEnumerable<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string?> environment, byte[]? input = null)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);
        ProcessStartInfo start = new(program)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return RunStartedAsync(Cleaned(start, environment), input);
    }

    private static ProcessStartInfo Cleaned(ProcessStartInfo start, IReadOnlyDictionary<string, string?> environment)
    {
        foreach (string name in start.Environment.Keys.ToList())
        {
            if (name.StartsWith("MYSYNC_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("AZURE_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("DOTNET_ENVIRONMENT", StringComparison.OrdinalIgnoreCase)
                || name.Equals("GITHUB_TOKEN", StringComparison.OrdinalIgnoreCase) || name.StartsWith("SSH_", StringComparison.Ordinal))
            {
                start.Environment.Remove(name);
            }
        }

        foreach ((string name, string? value) in environment)
        {
            start.Environment[name] = value;
        }

        return start;
    }

    /// <summary>The same run, with stdout also kept as raw bytes (for <c>diff --print</c>).</summary>
    public static Task<(CliResult Result, byte[] StdOut)> RunForBytesAsync(string workingDirectory, IReadOnlyDictionary<string, string?> environment, params string[] arguments) =>
        RunWithInputAsync(workingDirectory, environment, input: null, arguments);

    /// <summary>
    /// The same run with <paramref name="input"/> piped into standard input and then closed (for
    /// <c>notes add</c> and <c>kv set</c>); <c>null</c>: closed at once, as with no pipe at all.
    /// </summary>
    public static Task<(CliResult Result, byte[] StdOut)> RunWithInputAsync(
        string workingDirectory, IReadOnlyDictionary<string, string?> environment, byte[]? input, params string[] arguments) =>
        RunStartedAsync(StartInfo(workingDirectory, environment, arguments), input);

    private static async Task<(CliResult Result, byte[] StdOut)> RunStartedAsync(ProcessStartInfo start, byte[]? input)
    {
        using Process process = Process.Start(start)!;
        Task<byte[]> stdoutRead = ReadAllAsync(process.StandardOutput.BaseStream);
        Task<string> stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        if (input is not null)
        {
            try
            {
                await process.StandardInput.BaseStream.WriteAsync(input, TestContext.Current.CancellationToken);
            }
            catch (IOException)
            {
                // The command didn't read it all (an argument wins over a pipe): that is allowed.
            }
        }

        try
        {
            process.StandardInput.Close(); // no keyboard: a prompt must never wait for one
        }
        catch (IOException)
        {
            // Already gone: the command exited without reading everything.
        }

        Task<byte[]> stdout = stdoutRead;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        byte[] raw = await stdout;
        return (new CliResult(process.ExitCode, Encoding.UTF8.GetString(raw), await stderr), raw);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using MemoryStream bytes = new();
        await stream.CopyToAsync(bytes, TestContext.Current.CancellationToken);
        return bytes.ToArray();
    }

    /// <summary>The program and its first arguments: the binary in <see cref="BinaryVariable"/>, else <c>dotnet mysync.dll</c>.</summary>
    private static string[] FindCommand()
    {
        if (Environment.GetEnvironmentVariable(BinaryVariable) is { Length: > 0 } binary)
        {
            string full = Path.GetFullPath(binary);
            return File.Exists(full) ? [full] : throw new FileNotFoundException($"{BinaryVariable} names a binary that doesn't exist: {full}", full);
        }

        return [Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", FindCli()];
    }

    /// <summary>The repository's root, where <c>mysync.slnx</c> is.</summary>
    public static string RepositoryRoot
    {
        get
        {
            DirectoryInfo repository = new(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(repository.FullName, "mysync.slnx")))
            {
                repository = repository.Parent ?? throw new DirectoryNotFoundException("mysync.slnx not found above the test output.");
            }

            return repository.FullName;
        }
    }

    // <repo>/tests/.../bin/<Configuration>/<framework>/ → <repo>/apps/mysync/bin/<Configuration>/<framework>/mysync.dll
    private static string FindCli()
    {
        DirectoryInfo output = new(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        string framework = output.Name;
        string configuration = output.Parent!.Name;
        string cli = Path.Combine(RepositoryRoot, "apps", "mysync", "bin", configuration, framework, "mysync.dll");

        return File.Exists(cli) ? cli : throw new FileNotFoundException($"Build the CLI first: {cli} is missing.", cli);
    }
}
