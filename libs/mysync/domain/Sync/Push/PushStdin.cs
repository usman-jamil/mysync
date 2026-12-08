using MySync.Domain.Paths;
using MySync.Domain.State;
using SharedKernel;

namespace MySync.Domain.Sync.Push;

/// <summary>
/// <c>mysync push --stdin &lt;name&gt;</c> (CLAUDE.md §10b): standard input pushed as one file,
/// <c>&lt;name&gt;</c> in this push's folder. The rules for the name and for what it may not meet.
/// </summary>
public static class PushStdin
{
    public const string Option = "--stdin";

    /// <summary>How the push record lists it among the sources: never a full path, so never taken for a file that was on disk.</summary>
    public const string SourceLabel = "standard input";

    /// <summary>
    /// The name as a path inside the push folder: a valid <see cref="SharePath"/> (forward slashes,
    /// sub-folders allowed, no <c>..</c>, nothing absolute), not the push record's name, and no
    /// segment mysync leaves out of every push (its own artifacts, OS clutter).
    /// </summary>
    public static Result<SharePath> ParseName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure<SharePath>(PushErrors.InvalidStdinName(name ?? string.Empty, "it is empty"));
        }

        Result<SharePath> path = SharePath.Create(name);
        if (path.IsFailure)
        {
            return Result.Failure<SharePath>(PushErrors.InvalidStdinName(name, path.Error.Description));
        }

        if (path.Value.Value == PushRecord.FileName)
        {
            return Result.Failure<SharePath>(PushErrors.InvalidStdinName(name, $"{PushRecord.FileName} is the push record's name"));
        }

        foreach (string segment in path.Value.Value.Split('/'))
        {
            if (StateFileNames.AlwaysIgnored.Contains(segment, StringComparer.Ordinal)
                || StateFileNames.IsOsClutter(segment)
                || segment.StartsWith(StateFileNames.State, StringComparison.Ordinal))
            {
                return Result.Failure<SharePath>(PushErrors.InvalidStdinName(name, $"'{PathErrors.Display(segment)}' is a name mysync never pushes"));
            }
        }

        return path.Value;
    }

    /// <summary>
    /// The standard-input file and the files and folders pushed beside it must not meet: the same
    /// path, or one inside the other (<c>--stdin out/run.log</c> with a pushed file <c>out</c>).
    /// </summary>
    /// <returns>Success, or <c>Push.StdinCollision</c> naming the first pushed path in the way.</returns>
    public static Result CheckCollision(SharePath stdin, IEnumerable<SharePath> pushed)
    {
        ArgumentNullException.ThrowIfNull(stdin);
        ArgumentNullException.ThrowIfNull(pushed);

        foreach (SharePath path in pushed.Order(SharePath.OrdinalComparer))
        {
            if (path == stdin || path.IsUnder(stdin) || stdin.IsUnder(path))
            {
                return Result.Failure(PushErrors.StdinCollision(stdin.Value, path.Value));
            }
        }

        return Result.Success();
    }

    /// <summary>The warning for an empty standard input: pushed all the same (a command that printed nothing is a result too).</summary>
    public static string EmptyWarning(SharePath name) =>
        $"Standard input was empty: pushed an empty {PathErrors.Display(name.Value)}.";
}
