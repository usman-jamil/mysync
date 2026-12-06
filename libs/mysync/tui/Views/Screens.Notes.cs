using System.Globalization;
using MySync.Domain.Notes;
using MySync.Tui.Rendering;
using MySync.Tui.State;

namespace MySync.Tui.Views;

/// <summary>The notes screen and its dialog (CLAUDE.md §10e). A note's text is drawn as plain text: tabs as spaces, nothing interpreted.</summary>
public static partial class Screens
{
    /// <summary>
    /// The header's <c>· 3 notes, newest 2 hours ago</c>; nothing without notes or when unknown. Never
    /// cut: without room for all of it, <c>· 3 notes</c>; without room for that, nothing.
    /// </summary>
    private static string NotesSummary(TuiState state, int room)
    {
        if (state.NoteCount is not (> 0 and int count))
        {
            return string.Empty;
        }

        string shortForm = $" {state.Options.Symbols.Dot} {Update.TuiUpdate.Count(count, "note")}";
        string longForm = state.NewestNoteUtc is { } when ? $"{shortForm}, newest {Rendering.Text.Ago(when, state.Now)}" : shortForm;
        if (Rendering.Text.Width(longForm) <= room)
        {
            return longForm;
        }

        return Rendering.Text.Width(shortForm) <= room ? shortForm : string.Empty;
    }

    private static void NotesScreen(Frame frame, TuiState state)
    {
        Symbols symbols = state.Options.Symbols;
        NotesView view = state.Notes ?? NotesView.Load(null);
        int x = 2;
        x += frame.Put(x, 3, "Notes", new Style(Role.Text, Bold: true));
        string share = state.Status?.ShareLabel ?? "this share";
        string about = view.Items.IsEmpty switch
        {
            true when view.Loading => "reading the share's notes…",
            true when view.Error is not null => $"the notes of {share} couldn't be read",
            true => $"{share} has no notes yet {symbols.Dot} everyone with the share will see them",
            false => $"{Update.TuiUpdate.Count(view.Items.Length, "note")} on {share}, newest first {symbols.Dot} everyone with the share sees them",
        };
        frame.Put(x + 2, 3, Rendering.Text.Fit(about, state.Width - x - 4, symbols.Ellipsis), new Style(Role.Muted));
        BannerRow(frame, state, 4);

        bool withAuthor = state.Width >= 100;
        const int idX = 3;
        const int ageX = idX + 10;
        int authorX = ageX + 16;
        int textX = withAuthor ? authorX + 22 : authorX;
        frame.Put(idX, 5, "Note", new Style(Role.Muted));
        frame.Put(ageX, 5, "Written", new Style(Role.Muted));
        if (withAuthor)
        {
            frame.Put(authorX, 5, "By", new Style(Role.Muted));
        }

        frame.Put(textX, 5, "Text", new Style(Role.Muted));

        int top = NoteLayout.ListTop;
        int detailTop = NoteLayout.DetailTop(state.Height);
        if (view.Error is { } error)
        {
            frame.Put(2, top, Rendering.Text.Fit(error, state.Width - 4, symbols.Ellipsis), new Style(Role.Conflict));
        }
        else if (view.Items.IsEmpty && !view.Loading)
        {
            frame.Put(2, top, "No notes yet. Press a to add one.", new Style(Role.Muted));
        }

        int rows = detailTop - top;
        int start = Math.Clamp(view.Selected - rows + 1, 0, Math.Max(0, view.Items.Length - rows));
        for (int i = start; i < view.Items.Length && i - start < rows; i++)
        {
            Note note = view.Items[i];
            bool selected = i == view.Selected;
            Role bg = selected ? Role.SelectionBg : Role.Background;
            int row = top + i - start;
            if (selected)
            {
                frame.Fill(0, row, state.Width, 1, new Style(Role.Text, bg));
                frame.Put(1, row, symbols.Selected, new Style(Role.Text, bg, Bold: true));
            }

            frame.Put(idX, row, note.Id.ShortId, new Style(Role.Share, bg));
            frame.Put(ageX, row, Rendering.Text.Fit(Rendering.Text.Ago(note.CreatedUtc, state.Now), 14, symbols.Ellipsis), new Style(Role.Muted, bg));
            if (withAuthor)
            {
                frame.Put(authorX, row, Rendering.Text.Fit(note.Author, 20, symbols.Ellipsis), new Style(Role.Text, bg));
            }

            frame.Put(textX, row, Rendering.Text.Fit(note.FirstLine.Replace('\t', ' '), state.Width - textX - 1, symbols.Ellipsis), new Style(Role.Text, bg, Bold: selected));
        }

        Rule(frame, state, detailTop);
        if (view.Current is { } current)
        {
            string when = current.CreatedUtc.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
            string header = string.Create(CultureInfo.InvariantCulture, $"{current.Id.ShortId} {symbols.Dot} {current.Author} {symbols.Dot} {when} {symbols.Dot} share revision {current.Revision.Value}");

            IReadOnlyList<string> lines = NoteLayout.Lines(current.Text, NoteLayout.TextWidth(state.Width));
            int textRows = NoteLayout.TextRows(state.Height);
            int scroll = Math.Clamp(view.TextScroll, 0, Math.Max(0, lines.Count - textRows));
            for (int i = 0; i < textRows && scroll + i < lines.Count; i++)
            {
                frame.Put(2, detailTop + 2 + i, lines[scroll + i], new Style(Role.Text));
            }

            int headerRoom = state.Width - 4;
            if (lines.Count > textRows)
            {
                string dash = state.Options.Ascii ? "-" : "–";
                string more = string.Create(CultureInfo.InvariantCulture, $"lines {scroll + 1}{dash}{Math.Min(lines.Count, scroll + textRows)} of {lines.Count}");
                RightAligned(frame, detailTop + 1, more, new Style(Role.Muted));
                headerRoom -= Rendering.Text.Width(more) + 2;
            }

            frame.Put(2, detailTop + 1, Rendering.Text.Fit(header, headerRoom, symbols.Ellipsis), new Style(Role.Muted));
        }

        KeyBar(frame, state, [("a", "Add"), ("d", "Delete"), ("r", "Reload"), ("PgUp PgDn", "Scroll"), ("Esc", "Back")]);
    }

    private static List<DialogLine> NoteDialogLines(TuiState state, NoteDialog dialog)
    {
        string share = state.Status?.ShareLabel ?? "this share";
        List<DialogLine> lines =
        [
            new(new DialogPart("Add a note", Bold: true)),
            DialogLine.Blank,
        ];
        lines.AddRange(Wrap($"Everyone with {share} can read it. One line, at most {NoteDialog.MaxLength} characters; for a longer note use mysync notes add (pipe it in, or --file).", DialogWidth - 6)
            .Select(text => new DialogLine(new DialogPart(text, Role.Muted))));
        lines.Add(DialogLine.Blank);

        // The field shows the end of what was typed, so the cursor is always in view.
        int room = DialogWidth - 6;
        string shown = Rendering.Text.FitLeft(dialog.Text, room, state.Options.Symbols.Ellipsis);
        lines.Add(new DialogLine(new DialogPart(" "), new DialogPart(shown, Role.Text, Bold: true, Role.FieldBg, room, Cursor: true)));
        lines.Add(dialog.Error is { } error
            ? new DialogLine(new DialogPart(error, Role.Conflict))
            : new DialogLine(new DialogPart(string.Create(CultureInfo.InvariantCulture, $"{dialog.Text.Length} / {NoteDialog.MaxLength}"), Role.Muted)));
        lines.Add(DialogLine.Blank);
        lines.Add(Keys(("Enter", "Add"), ("Esc", "Cancel")));
        return lines;
    }
}
