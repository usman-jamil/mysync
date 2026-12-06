using ConsoleAppFramework;
using MySync.Application.Notes.Add;
using MySync.Application.Notes.Delete;
using MySync.Application.Notes.List;
using MySync.Application.Notes.Show;
using MySync.Cli.Rendering;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using Spectre.Console;
using SharedKernel;

namespace MySync.Cli.Commands;

/// <summary><c>mysync notes</c> (CLAUDE.md §10e): short text anyone with the share can add and read.</summary>
internal sealed class NotesCommands(CommandRunner runner)
{
    /// <summary>The newest notes on the share, newest first.</summary>
    /// <param name="share">A share's name or ID (default: this folder's).</param>
    /// <param name="limit">How many to show (default 20).</param>
    /// <param name="all">Show every note.</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("notes")]
    public Task<int> List(string? share = null, int? limit = null, bool all = false, CancellationToken cancellationToken = default) =>
        RunAsync(runner, share, async reference =>
        {
            Result<NoteListResponse> listed = await runner.QueryAsync<ListNotesQuery, NoteListResponse>(
                new ListNotesQuery(reference, all ? null : limit ?? 20), cancellationToken);
            if (listed.IsFailure)
            {
                return runner.Fail(listed.Error);
            }

            if (runner.Options.Json)
            {
                return JsonOutput.Write(listed.Value, ExitCodes.Success);
            }

            NotesKvView.Render(listed.Value, all);
            return ExitCodes.Success;
        }, cancellationToken);

    /// <summary>Add a note to the share. The text: an argument, piped in (or -), or --file.</summary>
    /// <param name="text">The note (leave out, or -, to read it from standard input).</param>
    /// <param name="file">Read the note from this file.</param>
    /// <param name="share">A share's name or ID (default: this folder's).</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("notes add")]
    public async Task<int> Add([Argument] string? text = null, string? file = null, string? share = null, CancellationToken cancellationToken = default)
    {
        // The text first: a usage error never needs storage settings, and never waits for typing.
        Result<(string Text, bool FromArgument)> input = await TextInput.ReadAsync(
            text, file, Console.OpenStandardInput, Console.IsInputRedirected, Note.MaxTextBytes, NoteErrors.TooLong(Note.MaxTextBytes), cancellationToken);
        if (input.IsFailure)
        {
            return runner.Fail(input.Error);
        }

        return await RunAsync(runner, share, async reference =>
        {
            Result<AddNoteResponse> added = await runner.SendAsync<AddNoteCommand, AddNoteResponse>(new AddNoteCommand(reference, input.Value.Text), cancellationToken);
            if (added.IsFailure)
            {
                return runner.Fail(added.Error);
            }

            if (runner.Options.Json)
            {
                return JsonOutput.Write(added.Value, ExitCodes.Success);
            }

            AnsiConsole.MarkupLine(
                $"[green]Added note[/] [yellow]{added.Value.Note.Id.ShortId}[/] to {ConsoleOutput.Value(NotesKvView.ShareLabel(added.Value.ShareName, added.Value.ShareId))}.");
            return ExitCodes.Success;
        }, cancellationToken);
    }

    /// <summary>One note in full. Redirected, only its text.</summary>
    /// <param name="id">The note's ID, short ID, or at least 4 digits of it.</param>
    /// <param name="share">A share's name or ID (default: this folder's).</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("notes show")]
    public Task<int> Show([Argument] string id, string? share = null, CancellationToken cancellationToken = default) =>
        RunAsync(runner, share, async reference =>
        {
            Result<GetNoteResponse> shown = await runner.QueryAsync<GetNoteQuery, GetNoteResponse>(new GetNoteQuery(reference, id), cancellationToken);
            if (shown.IsFailure)
            {
                return runner.Fail(shown.Error);
            }

            if (runner.Options.Json)
            {
                return JsonOutput.Write(shown.Value.ShareId, shown.Value.Note, ExitCodes.Success);
            }

            if (Console.IsOutputRedirected)
            {
                // Only the text, exactly as stored (it holds no control characters but \n and \t).
                await using Stream stdout = Console.OpenStandardOutput();
                await stdout.WriteAsync(System.Text.Encoding.UTF8.GetBytes(shown.Value.Note.Text + "\n"), cancellationToken);
                return ExitCodes.Success;
            }

            NotesKvView.RenderOne(shown.Value.Note);
            return ExitCodes.Success;
        }, cancellationToken);

    /// <summary>Delete a note, at once.</summary>
    /// <param name="id">The note's ID, short ID, or at least 4 digits of it.</param>
    /// <param name="share">A share's name or ID (default: this folder's).</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("notes delete")]
    public Task<int> Delete([Argument] string id, string? share = null, CancellationToken cancellationToken = default) =>
        RunAsync(runner, share, async reference =>
        {
            Result<DeleteNoteResponse> deleted = await runner.SendAsync<DeleteNoteCommand, DeleteNoteResponse>(new DeleteNoteCommand(reference, id), cancellationToken);
            if (deleted.IsFailure)
            {
                return runner.Fail(deleted.Error);
            }

            if (runner.Options.Json)
            {
                return JsonOutput.Write(deleted.Value, ExitCodes.Success);
            }

            AnsiConsole.MarkupLine($"[green]Deleted note[/] [yellow]{deleted.Value.Id.ShortId}[/] ({ConsoleOutput.Value(deleted.Value.Id.Value)}).");
            return ExitCodes.Success;
        }, cancellationToken);

    /// <summary>The share argument, then the storage settings (before any request), then the command.</summary>
    internal static Task<int> RunAsync(CommandRunner runner, string? share, Func<ShareReference?, Task<int>> body, CancellationToken cancellationToken) =>
        runner.RunAsync(async () =>
        {
            Result<ShareReference?> reference = CommandRunner.ParseShare(share);
            if (reference.IsFailure)
            {
                return runner.Fail(reference.Error);
            }

            Result settings = runner.CheckStorage();
            return settings.IsFailure ? runner.Fail(settings.Error) : await body(reference.Value);
        }, cancellationToken);
}
