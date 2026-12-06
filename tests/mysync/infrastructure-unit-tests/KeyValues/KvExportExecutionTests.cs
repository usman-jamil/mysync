using System.Diagnostics;
using System.Text;
using MySync.Domain.KeyValues;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.Infrastructure.UnitTests.KeyValues;

/// <summary>
/// <c>mysync kv export</c>'s output run the way the README says to run it, in real shells, with values
/// other people wrote: every variable must hold exactly its value, and nothing in a value may run.
/// <c>sh</c> and <c>bash</c> are skipped on Windows; <c>pwsh</c> is skipped where it isn't installed.
/// </summary>
public sealed class KvExportExecutionTests : IDisposable
{
    private readonly TempShareFolder _folder = new();

    /// <summary>Hostile values, all valid environment values on every OS.</summary>
    private static readonly Dictionary<string, string> Values = new(StringComparer.Ordinal)
    {
        ["SINGLE"] = "it's 'quoted' '\\''",
        ["DOUBLE"] = "say \"hi\" \"",
        ["SUBST"] = "$(touch PWNED) $(New-Item PWNED)",
        ["BACKTICK"] = "`touch PWNED` `$(touch PWNED)`",
        ["CHAIN"] = "; touch PWNED && touch PWNED || touch PWNED | tee PWNED",
        ["DASH"] = "-n -e",
        ["VARS"] = "$HOME ${HOME} $env:HOME %PATH% $1 $$",
        ["UNICODE"] = "ünïcode 🔑 中文 ‘curly’ ‚low‛ “dq”",
        ["BACKSLASH"] = "C:\\temp\\new \\n not a newline \\",
        ["GLOB"] = "* ~ #hash !bang !! {a,b} [x]",
        ["EMPTY"] = string.Empty,
        ["SPACES"] = "  padded  ",
        ["MULTILINE"] = "line 1\n'@\n\"@\nline 4\n",
        ["CRLF"] = "a\r\nb\rc",
        ["TABS"] = "a\tb",
        ["ESCAPE"] = "\u001b[31mred\u001b[0m",
    };

    // Dotenv writes \n, \r and \t as escapes for dotenv libraries; a shell sourcing the file keeps them as text.
    private static readonly string[] DotenvEscaped = ["MULTILINE", "CRLF", "TABS"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("sh")]
    [InlineData("bash")]
    public async Task Shell_Should_SetEveryVariableExactly_AndRunNothing(string shell)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "--format shell is for POSIX shells.");

        await RunAsync(shell, KvExportFormat.Shell, "eval \"$(cat \"$1\")\"");

        AssertExact(Values.Keys);
    }

    [Fact]
    public async Task Dotenv_Should_SetEveryVariable_WhenAShellSourcesIt_AndRunNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Sourcing .env is for POSIX shells.");

        await RunAsync("sh", KvExportFormat.Dotenv, "set -a; . \"$1\"; set +a");

        AssertExact(Values.Keys.Except(DotenvEscaped));
        Read("MULTILINE").ShouldBe("line 1\\n'@\\n\"@\\nline 4\\n");
        Read("CRLF").ShouldBe("a\\r\\nb\\rc");
    }

    [Fact]
    public async Task PowerShell_Should_SetEveryVariableExactly_LineByLineThroughInvokeExpression()
    {
        Assert.SkipUnless(PowerShellAvailable.Value, "pwsh is not installed");

        string script = """
            Get-Content -LiteralPath $args[0] -Encoding utf8 | Invoke-Expression
            foreach ($name in (Get-Content -LiteralPath $args[1] -Encoding utf8)) {
                $value = [Environment]::GetEnvironmentVariable($name)
                if ($null -eq $value) { $value = '' }
                [IO.File]::WriteAllText((Join-Path 'out' $name), $value, [Text.UTF8Encoding]::new($false))
            }
            """;
        await RunPowerShellAsync(script);

        AssertExact(Values.Keys);
    }

    public void Dispose() => _folder.Dispose();

    private static readonly Lazy<bool> PowerShellAvailable = new(() =>
    {
        try
        {
            using Process pwsh = Process.Start(WithoutDotnetRoot(new ProcessStartInfo("pwsh", ["-NoProfile", "-Command", "exit 0"]) { RedirectStandardOutput = true }))!;
            pwsh.WaitForExit();
            return pwsh.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    });

    private void AssertExact(IEnumerable<string> keys)
    {
        File.Exists(_folder.Combine("PWNED")).ShouldBeFalse("a value ran a command");
        foreach (string key in keys)
        {
            Read(key).ShouldBe(Values[key], key);
        }
    }

    private string Read(string key) => File.ReadAllText(_folder.Combine("out/" + key), new UTF8Encoding(false));

    private string Export(KvExportFormat format)
    {
        KvExportOutput output = KvExport.Write(Values.Select(pair => new KeyValuePair<KvKey, string>(KvKey.Create(pair.Key).Value, pair.Value)), format);
        output.LeftOut.ShouldBeEmpty();
        string path = _folder.Combine("export.txt");
        File.WriteAllText(path, output.Text, new UTF8Encoding(false));
        Directory.CreateDirectory(_folder.Combine("out"));
        return path;
    }

    private async Task RunAsync(string shell, KvExportFormat format, string load)
    {
        string export = Export(format);
        StringBuilder script = new();
        script.Append(load).Append('\n');
        foreach (string key in Values.Keys)
        {
            script.Append(CultureInvariant($"printf '%s' \"${key}\" > out/{key}\n"));
        }

        string path = _folder.Combine("read.sh");
        await File.WriteAllTextAsync(path, script.ToString(), Ct);
        await RunProcessAsync(shell, [path, export]);
    }

    private async Task RunPowerShellAsync(string script)
    {
        string export = Export(KvExportFormat.PowerShell);
        string names = _folder.Combine("names.txt");
        await File.WriteAllLinesAsync(names, Values.Keys, Ct);
        string path = _folder.Combine("read.ps1");
        await File.WriteAllTextAsync(path, script, new UTF8Encoding(true), Ct);
        await RunProcessAsync("pwsh", ["-NoProfile", "-NonInteractive", "-File", path, export, names]);
    }

    private async Task RunProcessAsync(string file, string[] arguments)
    {
        ProcessStartInfo start = new(file, arguments)
        {
            WorkingDirectory = _folder.Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(WithoutDotnetRoot(start))!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(Ct);
        Task<string> stderr = process.StandardError.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        process.ExitCode.ShouldBe(0, await stdout + await stderr);
    }

    // The test host sets DOTNET_ROOT for itself; pwsh is a .NET app too, maybe of another version, and must find its own runtime.
    private static ProcessStartInfo WithoutDotnetRoot(ProcessStartInfo start)
    {
        foreach (string name in start.Environment.Keys.Where(name => name.StartsWith("DOTNET_ROOT", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(name);
        }

        return start;
    }

    private static string CultureInvariant(FormattableString text) => FormattableString.Invariant(text);
}
