using System.Text;
using ConsoleAppFramework;
using MySync.Application.KeyValues.Delete;
using MySync.Application.KeyValues.Export;
using MySync.Application.KeyValues.Get;
using MySync.Application.KeyValues.List;
using MySync.Application.KeyValues.Set;
using MySync.Cli.Rendering;
using MySync.Domain.KeyValues;
using Spectre.Console;
using SharedKernel;

namespace MySync.Cli.Commands;

/// <summary>
/// <c>mysync kv</c> (CLAUDE.md §10f): a share's key/value pairs. Values are usually secrets: only
/// <c>kv get</c> and <c>kv export</c> print one, never a list, a message, a warning or a log.
/// </summary>
internal sealed class KvCommands(CommandRunner runner)
{
    private static readonly Error InvalidFormat = Error.Validation(
        "Cli.InvalidExportFormat", "Use --format dotenv, shell, powershell or json.");

    /// <summary>The share's keys and when each was set. Never a value.</summary>
    /// <param name="share">A share's name or ID (default: this folder's).</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("kv")]
    public Task<int> List(string? share = null, CancellationToken cancellationToken = default) =>
        NotesCommands.RunAsync(runner, share, async reference =>
        {
            Result<KvListResponse> listed = await runner.QueryAsync<ListKvQuery, KvListResponse>(new ListKvQuery(reference), cancellationToken);
            if (listed.IsFailure)
            {
                return runner.Fail(listed.Error);
            }

            if (runner.Options.Json)
            {
                return JsonOutput.Write(listed.Value, ExitCodes.Success);
            }

            NotesKvView.Render(listed.Value);
            return ExitCodes.Success;
        }, cancellationToken);

    /// <summary>Set a key's value (replacing it). The value: an argument, piped in (or -), or --file. Prefer the pipe or --file for secrets.</summary>
    /// <param name="key">The key: a letter or '_', then letters, digits, '_', '.' or '-' (up to 128).</param>
    /// <param name="value">The value, used exactly (leave out, or -, to read it from standard input).</param>
    /// <param name="file">Read the value from this file.</param>
    /// <param name="exact">Keep every byte read (by default trailing line endings, and spaces before them, are dropped).</param>
    /// <param name="share">A share's name or ID (default: this folder's).</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("kv set")]
    public async Task<int> Set(
        [Argument] string key, [Argument] string? value = null, string? file = null, bool exact = false, string? share = null, CancellationToken cancellationToken = default)
    {
        if (KvKey.Create(key) is { IsFailure: true } badKey)
        {
            return runner.Fail(badKey.Error);
        }

        Result<(string Text, bool FromArgument)> input = await TextInput.ReadAsync(
            value, file, Console.OpenStandardInput, Console.IsInputRedirected, KvEntry.MaxValueBytes, KvErrors.ValueTooLong(KvEntry.MaxValueBytes), cancellationToken);
        if (input.IsFailure)
        {
            return runner.Fail(input.Error);
        }

        string text = input.Value.FromArgument || exact ? input.Value.Text : TextInput.TrimValue(input.Value.Text);
        if (!input.Value.FromArgument && text.Length == 0)
        {
            return runner.Fail(TextInput.ValueRequired); // an empty pipe: an empty value must be asked for with ""
        }

        return await NotesCommands.RunAsync(runner, share, async reference =>
        {
            Result<SetKvResponse> set = await runner.SendAsync<SetKvCommand, SetKvResponse>(new SetKvCommand(reference, key, text), cancellationToken);
            if (set.IsFailure)
            {
                return runner.Fail(set.Error);
            }

            if (runner.Options.Json)
            {
                return JsonOutput.Write(set.Value, ExitCodes.Success);
            }

            NotesKvView.Render(set.Value);
            return ExitCodes.Success;
        }, cancellationToken);
    }

    /// <summary>Print a value and nothing else. Redirected, exactly its bytes; on a terminal, followed by a newline.</summary>
    /// <param name="key">The key.</param>
    /// <param name="share">A share's name or ID (default: this folder's).</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("kv get")]
    public Task<int> Get([Argument] string key, string? share = null, CancellationToken cancellationToken = default) =>
        NotesCommands.RunAsync(runner, share, async reference =>
        {
            Result<KvEntry> entry = await runner.QueryAsync<GetKvQuery, KvEntry>(new GetKvQuery(reference, key), cancellationToken);
            if (entry.IsFailure)
            {
                return runner.Fail(entry.Error);
            }

            if (runner.Options.Json)
            {
                return JsonOutput.Write(entry.Value, ExitCodes.Success);
            }

            string value = entry.Value.Value;
            if (!Console.IsOutputRedirected)
            {
                // A terminal: escape sequences shown, not run; then a newline.
                value = string.Join('\n', value.Split('\n').Select(TerminalText.Visible)) + "\n";
            }

            await using Stream stdout = Console.OpenStandardOutput();
            await stdout.WriteAsync(Encoding.UTF8.GetBytes(value), cancellationToken);
            return ExitCodes.Success;
        }, cancellationToken);

    /// <summary>Delete a key, at once.</summary>
    /// <param name="key">The key.</param>
    /// <param name="share">A share's name or ID (default: this folder's).</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("kv delete")]
    public Task<int> Delete([Argument] string key, string? share = null, CancellationToken cancellationToken = default) =>
        NotesCommands.RunAsync(runner, share, async reference =>
        {
            Result<DeleteKvResponse> deleted = await runner.SendAsync<DeleteKvCommand, DeleteKvResponse>(new DeleteKvCommand(reference, key), cancellationToken);
            if (deleted.IsFailure)
            {
                return runner.Fail(deleted.Error);
            }

            if (runner.Options.Json)
            {
                return JsonOutput.Write(deleted.Value, ExitCodes.Success);
            }

            AnsiConsole.MarkupLine($"[green]Deleted[/] {ConsoleOutput.Value(deleted.Value.Key.Value)}.");
            return ExitCodes.Success;
        }, cancellationToken);

    /// <summary>Print every pair: dotenv (default), shell (eval), powershell (Invoke-Expression) or json. Warnings go to stderr.</summary>
    /// <param name="format">dotenv, shell, powershell or json.</param>
    /// <param name="share">A share's name or ID (default: this folder's).</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("kv export")]
    public Task<int> Export(string format = "dotenv", string? share = null, CancellationToken cancellationToken = default)
    {
        KvExportFormat? chosen = format.ToUpperInvariant() switch
        {
            "DOTENV" => KvExportFormat.Dotenv,
            "SHELL" => KvExportFormat.Shell,
            "POWERSHELL" => KvExportFormat.PowerShell,
            "JSON" => KvExportFormat.Json,
            _ => null,
        };
        if (chosen is null)
        {
            return Task.FromResult(runner.Fail(InvalidFormat));
        }

        return NotesCommands.RunAsync(runner, share, async reference =>
        {
            KvExportFormat effective = runner.Options.Json ? KvExportFormat.Json : chosen.Value;
            Result<KvExportResponse> export = await runner.QueryAsync<ExportKvQuery, KvExportResponse>(new ExportKvQuery(reference, effective), cancellationToken);
            if (export.IsFailure)
            {
                return runner.Fail(export.Error);
            }

            if (runner.Options.Json)
            {
                return JsonOutput.Write(export.Value, ExitCodes.Success);
            }

            foreach (Error warning in export.Value.Warnings)
            {
                ConsoleOutput.Warn(warning.Description);
            }

            await using Stream stdout = Console.OpenStandardOutput();
            await stdout.WriteAsync(Encoding.UTF8.GetBytes(export.Value.Text), cancellationToken);
            return ExitCodes.Success;
        }, cancellationToken);
    }
}
