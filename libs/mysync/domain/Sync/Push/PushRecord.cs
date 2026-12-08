namespace MySync.Domain.Sync.Push;

/// <summary>
/// <c>_mysync-push.json</c>: one small file in each push's target folder, so whoever opens it later
/// knows where the data came from (CLAUDE.md §10b). An ordinary file in the share. Never holds
/// secrets: no environment variables, no connection strings, no command line beyond the sources.
/// </summary>
/// <param name="Sources">The full path of each source (the current folder's, when no paths were given).</param>
/// <param name="Target">The target folder, e.g. <c>web01/20261121-051207Z</c>.</param>
/// <param name="Files">Pushed files, the record itself not counted.</param>
/// <param name="Filters">The filters given, so whoever opens the folder knows it holds part of the source; <c>null</c> (and left out of the file) when none was.</param>
/// <param name="FilteredOut">How many files the filters left out; written only with <paramref name="Filters"/>.</param>
/// <param name="Stdin">The file pushed from standard input (<c>--stdin</c>), whose source is listed as <see cref="PushStdin.SourceLabel"/>; <c>null</c> (and left out of the file) otherwise.</param>
public sealed record PushRecord(
    string Host,
    string User,
    string OperatingSystem,
    string MysyncVersion,
    DateTimeOffset StartedUtc,
    DateTimeOffset FinishedUtc,
    IReadOnlyList<string> Sources,
    string Target,
    int Files,
    long Bytes,
    IReadOnlyList<PushRecordSkip> Skipped,
    PushFilterSettings? Filters = null,
    PushFilteredOut? FilteredOut = null,
    PushRecordStdin? Stdin = null)
{
    public const int FormatVersion = 1;

    /// <summary>The record's name at the target folder's root.</summary>
    public const string FileName = "_mysync-push.json";
}

/// <param name="Name">Where it is in the push folder.</param>
/// <param name="Bytes">How many bytes arrived.</param>
public sealed record PushRecordStdin(string Name, long Bytes);

/// <param name="Cause">Kebab-case, as in <c>--json</c> output (<c>unreadable</c>, <c>unstable</c>, …).</param>
public sealed record PushRecordSkip(string Path, string Cause, string Detail);
