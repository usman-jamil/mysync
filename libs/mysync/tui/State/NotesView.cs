using System.Collections.Immutable;
using MySync.Domain.Notes;

namespace MySync.Tui.State;

/// <summary>The notes screen (<c>n</c>, CLAUDE.md §10e): the share's notes, newest first, and the highlighted one in full.</summary>
/// <param name="Loading">Reading them now (the last list, if any, stays shown).</param>
/// <param name="TextScroll">The first line of the highlighted note's text shown in the pane below the list.</param>
/// <param name="Error">Why they couldn't be read.</param>
/// <param name="SelectId">After the next read, highlight this note (one just added) instead of the current one.</param>
public sealed record NotesView(bool Loading, ImmutableArray<Note> Items, int Selected, int TextScroll, string? Error, string? SelectId = null)
{
    public static NotesView Load(NotesView? current, string? selectId = null) =>
        current is null ? new NotesView(true, [], 0, 0, null, selectId) : current with { Loading = true, Error = null, SelectId = selectId };

    public Note? Current => Selected >= 0 && Selected < Items.Length ? Items[Selected] : null;
}

/// <summary><c>a</c> on the notes screen: one line of text, at most <see cref="MaxLength"/> characters.</summary>
/// <param name="Error">Why Enter did nothing (empty), shown under the field.</param>
public sealed record NoteDialog(string Text, string? Error) : Dialog
{
    public const int MaxLength = 500;
}

/// <summary>The notes screen's layout, shared by Update (to clamp the scroll) and the view (to draw).</summary>
public static class NoteLayout
{
    /// <summary>The first row of the list.</summary>
    public const int ListTop = 6;

    /// <summary>The list's rows: half of what is left, at least 3.</summary>
    public static int ListRows(int height) => Math.Max(3, (height - 9) / 2);

    /// <summary>The rule above the highlighted note.</summary>
    public static int DetailTop(int height) => ListTop + ListRows(height);

    /// <summary>Rows for the highlighted note's text (below its rule and its header line, above the key bar's rule).</summary>
    public static int TextRows(int height) => Math.Max(1, height - 2 - (DetailTop(height) + 2));

    public static int TextWidth(int width) => Math.Max(10, width - 4);

    /// <summary>A note's text as the pane shows it: its lines, each wrapped at spaces (a longer word is cut) to <paramref name="width"/> cells; tabs as spaces.</summary>
    public static IReadOnlyList<string> Lines(string text, int width)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<string> lines = [];
        foreach (string raw in text.Replace('\t', ' ').Split('\n'))
        {
            if (raw.Length == 0)
            {
                lines.Add(string.Empty);
                continue;
            }

            System.Text.StringBuilder line = new();
            foreach (string word in raw.Split(' '))
            {
                string rest = word;
                while (Rendering.Text.Width(rest) > width)
                {
                    if (line.Length > 0)
                    {
                        lines.Add(line.ToString());
                        line.Clear();
                    }

                    int cut = Fits(rest, width);
                    lines.Add(rest[..cut]);
                    rest = rest[cut..];
                }

                if (line.Length > 0 && Rendering.Text.Width(line.ToString()) + 1 + Rendering.Text.Width(rest) > width)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }
                else if (line.Length > 0)
                {
                    line.Append(' ');
                }

                line.Append(rest);
            }

            lines.Add(line.ToString());
        }

        return lines;
    }

    // How many chars of text fit in width cells (at least one, never splitting a surrogate pair).
    private static int Fits(string text, int width)
    {
        int end = 0;
        while (end < text.Length)
        {
            int next = end + (char.IsHighSurrogate(text[end]) && end + 1 < text.Length ? 2 : 1);
            if (Rendering.Text.Width(text[..next]) > width)
            {
                break;
            }

            end = next;
        }

        return Math.Max(end, char.IsHighSurrogate(text[0]) && text.Length > 1 ? 2 : 1);
    }
}
