using System.Buffers;
using MySync.Domain.Shares;

namespace MySync.Domain.Sync.Push;

/// <summary>
/// The commands a push prints for the person who fetches its files (CLAUDE.md §10b): the one place
/// they are built, for the CLI, <c>--json</c> and the TUI alike.
/// <list type="bullet">
/// <item>A push into a share that already existed: <c>mysync pull &lt;share&gt; &lt;host&gt;/&lt;timestamp&gt;</c>, that push's folder.</item>
/// <item>A push that created the share: <c>mysync pull &lt;share&gt;</c> (it holds only this push) and
/// <c>mysync delete &lt;share&gt; --yes</c> for afterwards. Never a delete for a share this push didn't create.</item>
/// </list>
/// The commands are pasted on another machine, which may run another OS, so they are written for
/// bash, PowerShell and cmd at once (not with <c>ShellQuote</c>, which quotes for this machine):
/// a folder with anything outside <c>A-Z a-z 0-9 . _ / -</c> is wrapped in double quotes, and one
/// holding a character no quoting keeps literal in all three gets no command at all
/// (<see cref="PullCommand"/> is <c>null</c>).
/// </summary>
/// <param name="PullCommand">What fetches the pushed files; <c>null</c> when the folder can't be written safely for every shell.</param>
/// <param name="DeleteCommand">What removes the share afterwards; only for a share this push created.</param>
public sealed record PushHandOff(string? PullCommand, string? DeleteCommand)
{
    /// <summary>
    /// Characters that stay special inside double quotes somewhere: <c>$</c> and the backtick (bash,
    /// PowerShell), <c>"</c> and PowerShell's curly double quotes (the string would end), <c>%</c> (cmd)
    /// and <c>!</c> (history expansion in an interactive bash or zsh).
    /// </summary>
    private static readonly SearchValues<char> Unquotable = SearchValues.Create("\"$`%!“”„");

    /// <param name="share">The share as it was named (a name, or its ID): neither ever needs quoting.</param>
    /// <param name="target">The push folder, a share path such as <c>web01/20261121-051207Z</c>.</param>
    /// <param name="created">This push created the share (<c>--create</c> made it, or would in a dry run).</param>
    public static PushHandOff For(ShareReference share, string target, bool created)
    {
        ArgumentNullException.ThrowIfNull(share);
        ArgumentNullException.ThrowIfNull(target);

        if (created)
        {
            return new PushHandOff($"mysync pull {share}", $"mysync delete {share} --yes");
        }

        return new PushHandOff(Argument(target) is { } folder ? $"mysync pull {share} {folder}" : null, null);
    }

    /// <summary>The folder as one argument every shell reads the same way, or <c>null</c> when there is none.</summary>
    private static string? Argument(string target)
    {
        if (target.AsSpan().ContainsAny(Unquotable))
        {
            return null;
        }

        // An argument starting with '-' would be read as an option; pull drops a leading "./".
        string path = target.StartsWith('-') ? "./" + target : target;
        return path.All(IsPlain) ? path : $"\"{path}\"";
    }

    private static bool IsPlain(char c) => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '/' or '-';
}
