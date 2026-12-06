using System.Globalization;
using MySync.Application.KeyValues.List;
using MySync.Application.KeyValues.Set;
using MySync.Application.Notes.List;
using MySync.Domain.Notes;
using MySync.Domain.Shares;
using Spectre.Console;

namespace MySync.Cli.Rendering;

/// <summary>
/// <c>mysync notes</c> and <c>mysync kv</c> on screen (CLAUDE.md §10e, §10f). Note text comes from
/// other people: always escaped. A key/value pair's value is never shown here.
/// </summary>
internal static class NotesKvView
{
    public static void Render(NoteListResponse listed, bool all)
    {
        ArgumentNullException.ThrowIfNull(listed);
        foreach (SharedKernel.Error warning in listed.Warnings)
        {
            ConsoleOutput.Warn(warning.Description);
        }

        if (listed.Total == 0)
        {
            AnsiConsole.MarkupLine("No notes yet. Add one with: mysync notes add \"<text>\"");
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        Table table = new Table().Border(TableBorder.None).HideHeaders().HideRowSeparators();
        table.AddColumn(new TableColumn(string.Empty).PadLeft(0).PadRight(2).NoWrap());
        table.AddColumn(new TableColumn(string.Empty).PadRight(2).NoWrap());
        table.AddColumn(new TableColumn(string.Empty).PadRight(2).NoWrap());
        table.AddColumn(new TableColumn(string.Empty).NoWrap());
        foreach (Note note in listed.Notes)
        {
            table.AddRow(
                new Markup($"[yellow]{note.Id.ShortId}[/]"),
                new Markup(ConsoleOutput.Value(Domain.Paths.PathErrors.Display(note.Author))),
                new Markup(ConsoleOutput.Muted(Age.Of(note.CreatedUtc, now))),
                new Text(note.FirstLine.Replace('\t', ' ')).Overflow(Overflow.Ellipsis));
        }

        AnsiConsole.Write(table);
        int older = listed.Total - listed.Notes.Count;
        if (!all && older > 0)
        {
            AnsiConsole.MarkupLine(ConsoleOutput.Muted(string.Create(CultureInfo.InvariantCulture, $"… {older} older {(older == 1 ? "note" : "notes")} (mysync notes --all)")));
        }
    }

    /// <summary><c>notes show</c> on a terminal: a header line, then the text.</summary>
    public static void RenderOne(Note note)
    {
        ArgumentNullException.ThrowIfNull(note);
        string when = note.CreatedUtc.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        AnsiConsole.MarkupLine(
            $"[yellow]{note.Id.ShortId}[/]  {ConsoleOutput.Value(Domain.Paths.PathErrors.Display(note.Author))}  {ConsoleOutput.Muted($"{when} · revision {note.Revision.Value}")}");
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Text(note.Text + "\n"));
    }

    public static void Render(KvListResponse listed)
    {
        ArgumentNullException.ThrowIfNull(listed);
        foreach (SharedKernel.Error warning in listed.Warnings)
        {
            ConsoleOutput.Warn(warning.Description);
        }

        if (listed.Keys.Count == 0)
        {
            AnsiConsole.MarkupLine("No keys yet. Set one with: mysync kv set <key>");
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        Table table = new Table().Border(TableBorder.None).HideHeaders().HideRowSeparators();
        table.AddColumn(new TableColumn(string.Empty).PadLeft(0).PadRight(2).NoWrap());
        table.AddColumn(new TableColumn(string.Empty).NoWrap());
        foreach (Application.Abstractions.Storage.KvKeyInfo key in listed.Keys)
        {
            table.AddRow(ConsoleOutput.Value(key.Key.Value), ConsoleOutput.Muted(Age.Of(key.LastModifiedUtc, now)));
        }

        AnsiConsole.Write(table);
    }

    public static void Render(SetKvResponse set)
    {
        ArgumentNullException.ThrowIfNull(set);
        AnsiConsole.MarkupLine($"[green]{(set.Replaced ? "Replaced" : "Set")}[/] {ConsoleOutput.Value(set.Key.Value)} in {ConsoleOutput.Value(ShareLabel(set.ShareName, set.ShareId))}.");
    }

    public static string ShareLabel(ShareName? name, ShareId id) => name?.Value ?? id.ToString();
}
