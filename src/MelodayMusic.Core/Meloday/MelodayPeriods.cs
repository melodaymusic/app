namespace MelodayMusic.Core.Meloday;

public sealed record MelodayPeriod(string Name, IReadOnlyList<int> Hours, string Phrase)
{
    public DateTime StartOf(DateTime now)
    {
        var first = Hours[0];
        var start = now.Date.AddHours(first);
        return start > now ? start.AddDays(-1) : start;
    }

    public DateTime NextChange(DateTime now)
    {
        var next = now.Date.AddHours((Hours[^1] + 1) % 24);
        while (next <= now) next = next.AddDays(1);
        return next;
    }
}

/// <summary>The seven parts of the day. Each runs from its start hour to the next one's, and the listener can move the starts.</summary>
public static class MelodayPeriods
{
    private static readonly (string Name, string Phrase)[] Parts =
    [
        ("Dawn", "at dawn"),
        ("Early Morning", "in the early morning"),
        ("Morning", "in the morning"),
        ("Afternoon", "during the afternoon"),
        ("Evening", "in the evening"),
        ("Night", "at night"),
        ("Late Night", "late at night"),
    ];

    public static IReadOnlyList<int> DefaultStarts { get; } = [3, 6, 9, 13, 17, 20, 23];

    public static IReadOnlyList<MelodayPeriod> All { get; private set; } = From(DefaultStarts);

    /// <summary>Uses the listener's start hours everywhere, or the usual ones when there are none or they don't make a whole day.</summary>
    public static void Use(IReadOnlyList<int>? starts) => All = From(IsDay(starts) ? starts! : DefaultStarts);

    public static IReadOnlyList<MelodayPeriod> From(IReadOnlyList<int> starts) =>
        Parts.Select((part, i) => new MelodayPeriod(part.Name,
            Enumerable.Range(starts[i], Length(starts, i)).Select(h => h % 24).ToList(), part.Phrase)).ToList();

    /// <summary>Whether the hours go once around the clock in order, with at least an hour for every part.</summary>
    public static bool IsDay(IReadOnlyList<int>? starts) =>
        starts is not null && starts.Count == Parts.Length && starts.All(h => h is >= 0 and < 24)
        && Enumerable.Range(0, starts.Count).All(i => Length(starts, i) > 0)
        && Enumerable.Range(0, starts.Count).Sum(i => Length(starts, i)) == 24;

    /// <summary>Moves one part's start. The others stay put unless it runs into them, and then they move along to keep an hour each.</summary>
    public static IReadOnlyList<int> Move(IReadOnlyList<int> starts, int part, int hour)
    {
        var count = starts.Count;
        var shift = (hour - starts[part] + 36) % 24 - 12;
        var moved = new int[count];
        moved[part] = hour;
        for (var step = 1; step < count; step++)
        {
            var i = (part + step) % count;
            var after = (starts[i] - starts[part] + 24) % 24 - shift;
            moved[i] = (hour + Math.Clamp(after, step, 24 - count + step)) % 24;
        }
        return moved;
    }

    private static int Length(IReadOnlyList<int> starts, int i) => (starts[(i + 1) % starts.Count] - starts[i] + 24) % 24;

    public static MelodayPeriod At(DateTime now) => All.First(p => p.Hours.Contains(now.Hour));

    public static MelodayPeriod? Named(string? name) =>
        All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
}
