using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>
/// A <c>mysync</c> that keeps running (<c>mysync web</c>, <c>mysync mcp</c>): started as a process like every
/// CLI test's, its stdout read line by line as it comes, stderr kept, signals sent with <c>kill</c>; its stdin
/// closed at once, or kept open to write to (<see cref="StartWithInput"/>). Killed on dispose if it is still running.
/// </summary>
internal sealed class RunningCli : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    private readonly List<string> _stdout = [];
    private readonly StringBuilder _stderr = new();
    private readonly Task _reading;

    private RunningCli(Process process)
    {
        _process = process;
        _reading = Task.WhenAll(ReadStdOutAsync(), ReadStdErrAsync());
    }

    public int ProcessId => _process.Id;

    /// <summary>Every stdout line so far.</summary>
    public IReadOnlyList<string> StdOut
    {
        get
        {
            lock (_stdout)
            {
                return [.. _stdout];
            }
        }
    }

    public string StdErr
    {
        get
        {
            lock (_stderr)
            {
                return _stderr.ToString();
            }
        }
    }

    public static RunningCli Start(string workingDirectory, IReadOnlyDictionary<string, string?> environment, params string[] arguments)
    {
        Process process = Process.Start(CliProcess.StartInfo(workingDirectory, environment, arguments))!;
        process.StandardInput.Close(); // no keyboard: web never needs one
        return new RunningCli(process);
    }

    /// <summary>Started with stdin open, for <see cref="WriteLineAsync"/> (a client of <c>mysync mcp</c>).</summary>
    public static RunningCli StartWithInput(string workingDirectory, IReadOnlyDictionary<string, string?> environment, params string[] arguments)
    {
        ProcessStartInfo start = CliProcess.StartInfo(workingDirectory, environment, arguments);
        start.StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Process process = Process.Start(start)!;
        return new RunningCli(process);
    }

    /// <summary>One line to stdin, LF-terminated, flushed.</summary>
    public async Task WriteLineAsync(string line)
    {
        await _process.StandardInput.WriteAsync(line + "\n");
        await _process.StandardInput.FlushAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Ends stdin, as a client that has gone.</summary>
    public void CloseInput() => _process.StandardInput.Close();

    /// <summary>The next stdout line; fails the test if none comes in time (or the process ended).</summary>
    public async Task<string> NextLineAsync(TimeSpan? timeout = null)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        wait.CancelAfter(timeout ?? TimeSpan.FromMinutes(1));
        try
        {
            return await _lines.Reader.ReadAsync(wait.Token);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ChannelClosedException)
        {
            throw new ShouldAssertException($"mysync printed no further line.\n--- stdout\n{string.Join('\n', StdOut)}\n--- stderr\n{StdErr}");
        }
    }

    /// <summary>Sends a signal (<c>INT</c>, <c>TERM</c>), as Ctrl+C or a service manager would. Unix only.</summary>
    public async Task SignalAsync(string signal)
    {
        using Process kill = Process.Start(new ProcessStartInfo("kill") { ArgumentList = { "-s", signal, ProcessId.ToString(CultureInfo.InvariantCulture) }, UseShellExecute = false })!;
        await kill.WaitForExitAsync(TestContext.Current.CancellationToken);
    }

    public async Task<int> WaitForExitAsync(TimeSpan? timeout = null)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        wait.CancelAfter(timeout ?? TimeSpan.FromMinutes(2));
        try
        {
            await _process.WaitForExitAsync(wait.Token);
        }
        catch (OperationCanceledException)
        {
            throw new ShouldAssertException($"mysync didn't exit.\n--- stdout\n{string.Join('\n', StdOut)}\n--- stderr\n{StdErr}");
        }

        await _reading;
        return _process.ExitCode;
    }

    public override string ToString() => $"--- stdout\n{string.Join('\n', StdOut)}\n--- stderr\n{StdErr}";

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync(CancellationToken.None);
        }

        try
        {
            await _reading;
        }
        catch (IOException)
        {
            // Killed mid-read.
        }

        _process.Dispose();
    }

    private async Task ReadStdOutAsync()
    {
        while (await _process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
        {
            lock (_stdout)
            {
                _stdout.Add(line);
            }

            await _lines.Writer.WriteAsync(line, CancellationToken.None);
        }

        _lines.Writer.TryComplete();
    }

    private async Task ReadStdErrAsync()
    {
        char[] buffer = new char[4096];
        int read;
        while ((read = await _process.StandardError.ReadAsync(buffer, CancellationToken.None)) > 0)
        {
            lock (_stderr)
            {
                _stderr.Append(buffer, 0, read);
            }
        }
    }
}
