using System.Globalization;

namespace MySync.Cli.Rendering;

/// <summary>How long ago, for lists: <c>just now</c>, <c>5 minutes ago</c>, <c>3 days ago</c>, else the date.</summary>
internal static class Age
{
    public static string Of(DateTimeOffset when, DateTimeOffset now)
    {
        TimeSpan age = now - when;
        if (age < TimeSpan.FromMinutes(1))
        {
            return "just now"; // also a writer whose clock is ahead
        }

        if (age < TimeSpan.FromHours(1))
        {
            return Plural((int)age.TotalMinutes, "minute");
        }

        if (age < TimeSpan.FromDays(1))
        {
            return Plural((int)age.TotalHours, "hour");
        }

        return age < TimeSpan.FromDays(30)
            ? Plural((int)age.TotalDays, "day")
            : when.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static string Plural(int count, string unit) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {unit}{(count == 1 ? string.Empty : "s")} ago");
}
