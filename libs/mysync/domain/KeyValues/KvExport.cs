using System.Buffers;
using System.Text;
using System.Text.Json;

namespace MySync.Domain.KeyValues;

/// <summary>How <c>mysync kv export</c> writes the pairs.</summary>
public enum KvExportFormat
{
    /// <summary><c>KEY="value"</c>, escaped for double quotes.</summary>
    Dotenv,

    /// <summary><c>export KEY='value'</c>, for <c>eval</c> in a POSIX shell.</summary>
    Shell,

    /// <summary><c>$env:KEY = 'value'</c>, one line per pair, for <c>Invoke-Expression</c>.</summary>
    PowerShell,

    /// <summary>One JSON object, key → value; every key.</summary>
    Json,
}

/// <summary>The exported text and the keys left out of it (not environment names).</summary>
public sealed record KvExportOutput(string Text, IReadOnlyList<KvKey> LeftOut);

/// <summary>
/// The pairs as text (CLAUDE.md §10f). The output is fed to <c>eval</c> and <c>Invoke-Expression</c>
/// and the values are written by other people, so the quoting is exact and nothing in a value can end
/// its quotes. Keys are written in ordinal order, so the output is stable. Keys with <c>.</c> or
/// <c>-</c> aren't environment names: every format but JSON leaves them out and reports them.
/// </summary>
public static class KvExport
{
    // PowerShell takes these as single quotes too; inside a single-quoted string each is escaped by doubling it.
    private static readonly SearchValues<char> PowerShellQuotes = SearchValues.Create("'‘’‚‛");

    public static KvExportOutput Write(IEnumerable<KeyValuePair<KvKey, string>> pairs, KvExportFormat format)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        List<KeyValuePair<KvKey, string>> ordered = [.. pairs.OrderBy(pair => pair.Key.Value, StringComparer.Ordinal)];

        if (format == KvExportFormat.Json)
        {
            return new KvExportOutput(Json(ordered), []);
        }

        List<KvKey> leftOut = [];
        StringBuilder text = new();
        foreach ((KvKey key, string value) in ordered)
        {
            if (!key.IsEnvironmentName)
            {
                leftOut.Add(key);
                continue;
            }

            text.Append(format switch
            {
                KvExportFormat.Dotenv => $"{key.Value}=\"{DotenvEscape(value)}\"",
                KvExportFormat.Shell => $"export {key.Value}={ShellQuote(value)}",
                KvExportFormat.PowerShell => $"$env:{key.Value} = {PowerShellQuote(value)}",
                _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
            }).Append('\n');
        }

        return new KvExportOutput(text.ToString(), leftOut);
    }

    /// <summary>
    /// Inside double quotes: <c>\\</c>, <c>\"</c>, <c>\$</c>, <c>\`</c>, <c>\n</c>, <c>\r</c>, <c>\t</c>.
    /// The backtick too, so a POSIX shell sourcing the file never runs a command from a value.
    /// </summary>
    public static string DotenvEscape(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        StringBuilder escaped = new(value.Length + 8);
        foreach (char c in value)
        {
            escaped.Append(c switch
            {
                '\\' => "\\\\",
                '"' => "\\\"",
                '$' => "\\$",
                '`' => "\\`",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ => c.ToString(),
            });
        }

        return escaped.ToString();
    }

    /// <summary>POSIX single quotes: nothing inside is special; a <c>'</c> is written <c>'\''</c>. Newlines stay literal.</summary>
    public static string ShellQuote(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
    }

    /// <summary>
    /// PowerShell single quotes, each quote character doubled (<c>'</c> and the curly ones PowerShell
    /// also takes). Always <b>one line</b>: a value with line breaks is its lines, each quoted, joined
    /// with <c>"`n"</c> / <c>"`r"</c>, because <c>… | Invoke-Expression</c> runs each line on its own
    /// (a here-string would be cut apart).
    /// </summary>
    public static string PowerShellQuote(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        List<string> parts = [];
        int start = 0;
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] is '\n' or '\r')
            {
                if (i > start)
                {
                    parts.Add("'" + DoubleQuotes(value[start..i]) + "'");
                }

                parts.Add(value[i] == '\n' ? "\"`n\"" : "\"`r\"");
                start = i + 1;
            }
        }

        if (start < value.Length || parts.Count == 0)
        {
            parts.Add("'" + DoubleQuotes(value[start..]) + "'");
        }

        return string.Join(" + ", parts);
    }

    private static string DoubleQuotes(string segment)
    {
        if (segment.AsSpan().IndexOfAny(PowerShellQuotes) < 0)
        {
            return segment;
        }

        StringBuilder doubled = new(segment.Length + 4);
        foreach (char c in segment)
        {
            doubled.Append(c);
            if (PowerShellQuotes.Contains(c))
            {
                doubled.Append(c);
            }
        }

        return doubled.ToString();
    }

    private static string Json(List<KeyValuePair<KvKey, string>> ordered)
    {
        ArrayBufferWriter<byte> buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            writer.WriteStartObject();
            foreach ((KvKey key, string value) in ordered)
            {
                writer.WriteString(key.Value, value);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan) + "\n";
    }
}
