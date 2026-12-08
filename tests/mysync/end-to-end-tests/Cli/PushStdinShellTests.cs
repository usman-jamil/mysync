using System.Text;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>
/// The lines <c>docs/collecting-from-servers.md</c> gives for sending a command's output with
/// <c>mysync push --stdin</c>, run as written, through the real shell (sh, bash and zsh where they
/// are; pwsh 7 anywhere; Windows PowerShell 5.1 and cmd.exe on Windows), on real Azure storage. The
/// left-hand command is a fixture, <c>collect</c>, that writes a few lines to stdout (no final newline
/// in one, CRLF in another, non-ASCII on Unix), one to stderr, and exits 3. What reached the share is
/// fetched with <c>mysync pull … --latest</c> and compared with what the shell itself gives for the
/// left-hand side: byte for byte where the guide says bytes are kept, line by line where it says they
/// become text. A shell that isn't installed skips, saying which.
/// </summary>
public sealed class PushStdinShellTests(StorageFixture storage) : IDisposable
{
    private const string Share = "incident-logs";
    private const string GuidePath = "docs/collecting-from-servers.md";

    private readonly TempShareFolder _work = new();
    private readonly TempShareFolder _bin = new();
    private readonly TempShareFolder _init = new();
    private readonly TempShareFolder _laptop = new();

    /// <summary>What reaches the share: exactly collect's stdout, exactly stdout and stderr merged by the shell, or its lines as text.</summary>
    public enum Pushed { StdOut, Merged, Lines }

    /// <param name="Id">The case's name.</param>
    /// <param name="Shells">The shells it is written for.</param>
    /// <param name="Text">The guide's line(s), verbatim.</param>
    /// <param name="Pushed">What <c>run.log</c> holds afterwards.</param>
    /// <param name="Printed">What the line prints (an exit code), or <c>null</c>.</param>
    /// <param name="WithFolder">The <c>logs</c> folder is pushed too.</param>
    /// <param name="ErrorsFile">A separate <c>errors.log</c> is pushed too (the two-step form).</param>
    public sealed record Case(string Id, string[] Shells, string Text, Pushed Pushed, string? Printed = null, bool WithFolder = false, bool ErrorsFile = false);

    private static readonly string[] Posix = ["sh", "bash", "zsh"];

    public static readonly Case[] Cases =
    [
        new("output", Posix, "./collect | mysync push incident-logs --stdin run.log", Pushed.StdOut),
        new("merged", Posix, "./collect 2>&1 | mysync push incident-logs --stdin run.log", Pushed.Merged),
        new("folder", Posix, "./collect 2>&1 | mysync push incident-logs --stdin run.log logs", Pushed.Merged, WithFolder: true),
        new("pipefail", ["bash", "zsh"], "set -o pipefail\n./collect | mysync push incident-logs --stdin run.log\necho \"exit code: $?\"", Pushed.StdOut, "exit code: 3"),
        new("status-file", ["sh"], "{ ./collect; echo \"$?\" > collect.status; } | mysync push incident-logs --stdin run.log\necho \"collect exited $(cat collect.status)\"", Pushed.StdOut, "collect exited 3"),
        new("two-step", Posix, "./collect > run.log 2> errors.log\necho \"collect exited $?\"\nmysync push incident-logs run.log errors.log", Pushed.StdOut, "collect exited 3", ErrorsFile: true),

        new("ps-output", ["pwsh"], "./collect | mysync push incident-logs --stdin run.log", Pushed.StdOut),
        new("ps-merged-text", ["pwsh"], "./collect 2>&1 | mysync push incident-logs --stdin run.log", Pushed.Lines),
        new("ps-merged-unix", ["pwsh-unix"], "sh -c './collect 2>&1' | mysync push incident-logs --stdin run.log", Pushed.Merged),
        new("ps-merged-windows", ["pwsh-windows"], "cmd /c \"collect 2>&1\" | mysync push incident-logs --stdin run.log", Pushed.Merged),
        new("ps-folder", ["pwsh"], "./collect | mysync push incident-logs --stdin run.log logs", Pushed.StdOut, WithFolder: true),
        new("ps-exit", ["pwsh"], "./collect | mysync push incident-logs --stdin run.log\n\"mysync exited $LASTEXITCODE\"", Pushed.StdOut, "mysync exited 0"),
        new("ps-two-step", ["pwsh"], "./collect > run.log 2> errors.log\n\"collect exited $LASTEXITCODE\"\nmysync push incident-logs run.log errors.log", Pushed.StdOut, "collect exited 3", ErrorsFile: true),

        new("ps51-file", ["powershell"], "cmd /c \"collect > run.log 2>&1\"\nmysync push incident-logs run.log", Pushed.Merged),
        new("ps51-cmd-pipe", ["powershell"], "cmd /c \"collect 2>&1 | mysync push incident-logs --stdin run.log\"", Pushed.Merged),
        new("ps51-pipe-text", ["powershell"], "./collect | mysync push incident-logs --stdin run.log", Pushed.Lines),

        new("cmd-output", ["cmd"], "collect | mysync push incident-logs --stdin run.log", Pushed.StdOut),
        new("cmd-merged", ["cmd"], "collect 2>&1 | mysync push incident-logs --stdin run.log", Pushed.Merged),
        new("cmd-folder", ["cmd"], "collect 2>&1 | mysync push incident-logs --stdin run.log logs", Pushed.Merged, WithFolder: true),
        new("cmd-exit", ["cmd"], "collect | mysync push incident-logs --stdin run.log\necho mysync exited %ERRORLEVEL%", Pushed.StdOut, "mysync exited 0"),
        new("cmd-two-step", ["cmd"], "collect > run.log 2> errors.log\necho collect exited %ERRORLEVEL%\nmysync push incident-logs run.log errors.log", Pushed.StdOut, "collect exited 3", ErrorsFile: true),
    ];

    /// <summary>Every (shell, case) this OS can have: sh, bash and zsh off Windows, PowerShell 5.1 and cmd on it, pwsh on both.</summary>
    public static TheoryData<string, string> Runs()
    {
        TheoryData<string, string> runs = [];
        foreach (Case one in Cases)
        {
            foreach (string shell in one.Shells)
            {
                bool here = shell switch
                {
                    "sh" or "bash" or "zsh" or "pwsh-unix" => !OperatingSystem.IsWindows(),
                    "powershell" or "cmd" or "pwsh-windows" => OperatingSystem.IsWindows(),
                    _ => true,
                };
                if (here)
                {
                    runs.Add(shell, one.Id);
                }
            }
        }

        return runs;
    }

    [Fact]
    public void EveryLineRunHere_Should_BeInTheGuide_Verbatim()
    {
        string guide = File.ReadAllText(Path.Combine(CliProcess.RepositoryRoot, GuidePath)).Replace("\r\n", "\n", StringComparison.Ordinal);
        foreach (Case one in Cases)
        {
            guide.ShouldContain(one.Text, customMessage: $"{one.Id} is not in {GuidePath} as written here");
        }
    }

    [Theory]
    [MemberData(nameof(Runs))]
    public async Task TheGuidesLine_Should_PushWhatItSays(string shell, string id)
    {
        Case run = Cases.Single(one => one.Id == id);
        string program = Program(shell) ?? throw Xunit.Sdk.SkipException.ForSkip($"{shell} isn't installed here, so the guide's {id} line isn't run in it.");
        Dictionary<string, string?> environment = storage.Azure.Settings(storage.Azure.NewPlace());
        environment["PATH"] = _bin.Path + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        WriteFixtures();

        await MysyncAsync(_init.Path, environment, "init", "--name", Share);
        (byte[] stdout, byte[] merged) = await LeftHandSideAsync(environment);

        (CliResult result, _) = await RunShellAsync(shell, program, run.Text, environment);
        if (run.Printed is not null)
        {
            result.StdOut.ShouldContain(run.Printed, customMessage: result.ToString());
        }

        await MysyncAsync(_laptop.Path, environment, "pull", Share, "--latest", "--to", "out");
        string pushedFolder = Path.GetDirectoryName(Directory.GetFiles(_laptop.Combine("out"), "run.log", SearchOption.AllDirectories).ShouldHaveSingleItem(result.ToString()))!;
        byte[] pushed = await File.ReadAllBytesAsync(Path.Combine(pushedFolder, "run.log"), Ct);
        switch (run.Pushed)
        {
            case Pushed.StdOut:
                pushed.ShouldBe(stdout, $"{shell}: {id}\n{result}");
                break;
            case Pushed.Merged:
                pushed.ShouldBe(merged, $"{shell}: {id}\n{result}");
                break;
            default:
                string text = Encoding.UTF8.GetString(pushed);
                text.ShouldContain("first line", customMessage: text);
                text.ShouldContain("last line", customMessage: text);
                break;
        }

        if (run.WithFolder)
        {
            (await File.ReadAllTextAsync(Path.Combine(pushedFolder, "logs", "app.log"), Ct)).ShouldBe("pushed next to the output\n");
        }

        if (run.ErrorsFile)
        {
            (await File.ReadAllTextAsync(Path.Combine(pushedFolder, "errors.log"), Ct)).ShouldContain("a warning");
        }
    }

    /// <summary><c>collect</c> (and <c>collect.cmd</c>), the <c>logs</c> folder, and <c>mysync</c> on the PATH (the build, or the trimmed binary).</summary>
    private void WriteFixtures()
    {
        _work.WriteFile("logs/app.log", "pushed next to the output\n");
        string[] command = [.. CliProcess.CommandLine];
        if (OperatingSystem.IsWindows())
        {
            _work.WriteFile("collect.cmd", "@echo off\r\necho first line\r\n>&2 echo a warning\r\necho.\r\necho last line\r\nexit /b 3\r\n");
            string line = string.Join(' ', command.Select(part => '"' + part + '"'));
            _bin.WriteFile("mysync.cmd", $"@echo off\r\n{line} %*\r\nexit /b %ERRORLEVEL%\r\n");
        }
        else
        {
            _work.WriteFile("collect", "#!/bin/sh\nprintf 'first line\\n'\nprintf 'caf\\303\\251 \\342\\234\\223 no final newline'\nprintf 'a warning\\n' >&2\nprintf '\\nlast line\\r\\n'\nexit 3\n", executable: true);
            string line = string.Join(' ', command.Select(part => "'" + part.Replace("'", "'\\''", StringComparison.Ordinal) + "'"));
            _bin.WriteFile("mysync", $"#!/bin/sh\nexec {line} \"$@\"\n", executable: true);
        }
    }

    /// <summary>What the shell itself gives for <c>collect</c>'s stdout alone, and for stdout and stderr merged.</summary>
    private async Task<(byte[] StdOut, byte[] Merged)> LeftHandSideAsync(Dictionary<string, string?> environment)
    {
        (string program, string[] alone, string[] both) = OperatingSystem.IsWindows()
            ? ("cmd.exe", new[] { "/d", "/c", "collect" }, new[] { "/d", "/c", "collect 2>&1" })
            : ("/bin/sh", ["-c", "./collect"], ["-c", "./collect 2>&1"]);
        (CliResult first, byte[] stdout) = await CliProcess.RunOtherAsync(program, alone, _work.Path, environment);
        first.ExitCode.ShouldBe(3, first.ToString());
        (_, byte[] merged) = await CliProcess.RunOtherAsync(program, both, _work.Path, environment);
        return (stdout, merged);
    }

    private Task<(CliResult Result, byte[] StdOut)> RunShellAsync(string shell, string program, string text, Dictionary<string, string?> environment)
    {
        switch (shell)
        {
            case "cmd":
                // Typed at cmd's prompt, line by line, as a person would (a batch file would stop at the first batch it calls).
                return CliProcess.RunOtherAsync(program, ["/d", "/q"], _work.Path, environment, Encoding.ASCII.GetBytes(text.Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\nexit\r\n"));
            case "pwsh" or "pwsh-unix" or "pwsh-windows" or "powershell":
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(text));
                return CliProcess.RunOtherAsync(program, ["-NoProfile", "-NonInteractive", "-EncodedCommand", encoded], _work.Path, environment);
            default:
                return CliProcess.RunOtherAsync(program, ["-c", text], _work.Path, environment);
        }
    }

    /// <summary>The shell's full path, or <c>null</c> when it isn't installed.</summary>
    private static string? Program(string shell)
    {
        string name = shell switch
        {
            "pwsh-unix" or "pwsh-windows" => "pwsh",
            "powershell" => "powershell",
            "cmd" => "cmd",
            _ => shell,
        };
        string[] extensions = OperatingSystem.IsWindows() ? [".exe"] : [""];
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(folder => extensions.Select(extension => Path.Combine(folder, name + extension)))
            .FirstOrDefault(File.Exists);
    }

    private static async Task MysyncAsync(string folder, Dictionary<string, string?> environment, params string[] arguments)
    {
        CliResult result = await CliProcess.RunAsync(folder, environment, arguments);
        result.ExitCode.ShouldBe(0, result.ToString());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _work.Dispose();
        _bin.Dispose();
        _init.Dispose();
        _laptop.Dispose();
        GC.SuppressFinalize(this);
    }
}
