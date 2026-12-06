using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;

namespace MySync.Domain.Notes;

/// <summary>
/// A note's name: <c>&lt;yyyyMMdd-HHmmssfff&gt;Z-&lt;8 lowercase hex&gt;</c>, e.g.
/// <c>20261206-052901123Z-a1b2c3d4</c>. The time is the writer's UTC clock (to the millisecond); the
/// hex part is random and is the note's <see cref="ShortId"/>. Ordinal order of IDs (<see cref="Order"/>) is time order.
/// </summary>
public sealed record NoteId
{
    public const int Length = 28;
    public const int ShortIdLength = 8;
    private const string TimeFormat = "yyyyMMdd'-'HHmmssfff";
    private const int TimeLength = 18;

    private NoteId(string value, DateTimeOffset createdUtc)
    {
        Value = value;
        CreatedUtc = createdUtc;
    }

    public string Value { get; }

    /// <summary>The time in the ID: the writer's clock when the note was made, to the millisecond.</summary>
    public DateTimeOffset CreatedUtc { get; }

    /// <summary>The random part, 8 lowercase hex digits: what people type.</summary>
    public string ShortId => Value[^ShortIdLength..];

    /// <summary>A new ID for a note made at <paramref name="utcNow"/>, with 32 random bits.</summary>
    public static NoteId New(DateTimeOffset utcNow) => Create(utcNow, RandomNumberGenerator.GetBytes(4));

    /// <summary>The ID for this time (cut to the millisecond) and these four bytes. For <see cref="New"/> and tests.</summary>
    public static NoteId Create(DateTimeOffset time, ReadOnlySpan<byte> random)
    {
        if (random.Length != 4)
        {
            throw new ArgumentException("Four bytes are needed.", nameof(random));
        }

        DateTime utc = time.UtcDateTime;
        utc = new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        string value = utc.ToString(TimeFormat, CultureInfo.InvariantCulture) + "Z-" + Convert.ToHexStringLower(random);
        return new NoteId(value, new DateTimeOffset(utc));
    }

    /// <summary>Exactly the form <see cref="Create"/> writes: a real UTC time, then <c>Z-</c> and 8 lowercase hex digits.</summary>
    public static bool TryParse([NotNullWhen(true)] string? value, [NotNullWhen(true)] out NoteId? id)
    {
        id = null;
        if (value is null
            || value.Length != Length
            || value[TimeLength] != 'Z'
            || value[TimeLength + 1] != '-'
            || !value.AsSpan(TimeLength + 2).ToString().All(char.IsAsciiHexDigitLower)
            || !IsTimeShape(value.AsSpan(0, TimeLength)))
        {
            return false;
        }

        if (!DateTime.TryParseExact(value.AsSpan(0, TimeLength), TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime time))
        {
            return false;
        }

        id = new NoteId(value, new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc)));
        return true;
    }

    /// <summary>Oldest first: ordinal order of the IDs.</summary>
    public static IOrderedEnumerable<NoteId> Order(IEnumerable<NoteId> ids) => ids.OrderBy(id => id.Value, StringComparer.Ordinal);

    public override string ToString() => Value;

    // yyyyMMdd-HHmmssfff: ASCII digits only, so ParseExact can't accept anything looser (signs, spaces, other digits).
    private static bool IsTimeShape(ReadOnlySpan<char> time)
    {
        for (int i = 0; i < time.Length; i++)
        {
            bool ok = i == 8 ? time[i] == '-' : char.IsAsciiDigit(time[i]);
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }
}
