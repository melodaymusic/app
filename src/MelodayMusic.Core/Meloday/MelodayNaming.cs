using System.Globalization;
using MelodayMusic.Core.Models;

namespace MelodayMusic.Core.Meloday;

public sealed record MelodayName(
    string Title,
    string Description,
    string DominantMood,
    string Descriptor,
    string DominantGenre,
    string? EraLabel,
    string NextUpdate,
    IReadOnlyList<(string Genre, double Share)> TopGenres,
    IReadOnlyList<(string Mood, double Share)> TopMoods);

public static class MelodayNaming
{
    public const string Prefix = "Meloday for ";

    public static MelodayName Name(MelodayPeriod period, IReadOnlyList<Track> tracks, Func<Track, AlbumTags?> album,
        IReadOnlyDictionary<string, string[]> moodMap, IReadOnlyDictionary<string, string[]> eraMap,
        Random random, DateTime now, string listener,
        IReadOnlyCollection<string>? recentTitles = null, IReadOnlyCollection<string>? avoidWords = null)
    {
        var genreWeight = new Dictionary<string, double>(StringComparer.Ordinal);
        var moodWeight = new Dictionary<string, double>(StringComparer.Ordinal);
        var yearWeight = new Dictionary<int, double>();
        var total = 0.0;
        foreach (var t in tracks)
        {
            var score = Math.Min(t.DurationMs, 360_000) / 60_000.0;
            var tags = album(t);
            foreach (var g in tags?.Genres ?? (IEnumerable<string>)t.Genres) Add(genreWeight, g, score);
            foreach (var m in tags?.Moods ?? (IEnumerable<string>)t.Moods) Add(moodWeight, m, score);
            if ((tags?.Year ?? t.Year) is int year && year > 1900 && year <= now.Year) yearWeight[year] = yearWeight.GetValueOrDefault(year) + score;
            total += score;
        }

        List<string> Above(Dictionary<string, double> weights) =>
            weights.Where(w => w.Value >= 0.03 * total).OrderByDescending(w => w.Value).Select(w => w.Key).ToList();
        var topGenres = Above(genreWeight);
        var topMoods = Above(moodWeight);

        var dominantGenre = Lead(genreWeight, total) ?? topGenres.FirstOrDefault() ?? "Eclectic";
        var dominantMood = topMoods.FirstOrDefault() ?? "Vibes";
        var secondMood = topMoods.Count > 1 ? topMoods[1] : null;

        // Words from the last few names are skipped while fresh ones remain, so back-to-back names don't repeat.
        var recentPhrases = new HashSet<string>((recentTitles ?? []).Select(Phrase).Where(p => p.Length > 0), StringComparer.OrdinalIgnoreCase);
        var recentWords = new HashSet<string>(recentPhrases.SelectMany(Tokens), StringComparer.Ordinal);
        var banned = new HashSet<string>((avoidWords ?? []).SelectMany(Tokens), StringComparer.Ordinal);
        bool Fits(string word, params string?[] others) =>
            !string.IsNullOrWhiteSpace(word)
            && !Tokens(word).Any(banned.Contains)
            && !Clashes(word, dominantGenre)
            && others.All(o => o is null || !Clashes(word, o))
            && TimeFits(word, period);
        string? Pick(IEnumerable<string> pool, params string?[] others)
        {
            var usable = pool.Where(w => Fits(w, others)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var fresh = usable.Where(w => !Tokens(w).Any(recentWords.Contains)).ToList();
            var from = fresh.Count > 0 ? fresh : usable;
            return from.Count > 0 ? from[random.Next(from.Count)] : null;
        }
        string[] Pool(string? mood) => mood is not null && moodMap.TryGetValue(mood, out var words) ? words : [];

        // Mostly the leading mood speaks; now and then the runner-up does, so a steady listener still gets new names.
        var leadPool = secondMood is not null && random.NextDouble() < 0.3 ? Pool(secondMood) : Pool(dominantMood);
        var descriptor = Pick(leadPool) ?? Pick(Pool(dominantMood)) ?? Pick(Pool(secondMood)) ?? Pick(Fallback) ?? "Vibrant";
        var descriptor2 = Pick(Pool(secondMood).Concat(Pool(dominantMood)), descriptor);

        var eraWeight = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (year, w) in yearWeight) Add(eraWeight, $"{year / 10 * 10}s", w);
        var era = Top(eraWeight);
        var eraOptions = era is null ? [] : eraMap.TryGetValue(era, out var nicknames) && nicknames.Length > 0 ? nicknames : [era];
        var eraLabel = Pick(eraOptions, descriptor) ?? Pick(eraOptions);
        var eraRatio = era is not null && total > 0 ? eraWeight[era] / total : 0;
        var includeEra = eraLabel is not null && eraRatio >= EraShare && Fits(eraLabel, descriptor);

        var candidates = new List<string>();
        if (includeEra)
        {
            candidates.Add($"{eraLabel} {dominantGenre}");
            candidates.Add($"{descriptor} {eraLabel} {dominantGenre}");
        }
        else
        {
            candidates.Add($"{descriptor} {dominantGenre}");
            if (descriptor2 is not null) candidates.Add($"{descriptor}, {descriptor2} {dominantGenre}");
        }
        var short6 = candidates.Where(c => c.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 6).ToList();
        var unused = short6.Where(c => !recentPhrases.Contains(c)).ToList();
        var phrase = unused.Count > 0 ? unused[random.Next(unused.Count)]
            : short6.Count > 0 ? short6[0]
            : dominantGenre;

        var day = now.ToString("dddd", CultureInfo.InvariantCulture);
        var title = $"{Prefix}{phrase} {day} {period.Name}";

        var descWords = new List<string> { descriptor };
        if (descriptor2 is not null) descWords.Add(descriptor2);
        var descPhrase = string.Join(", ", descWords.Select(w => w.ToLowerInvariant()));

        var second = topGenres.FirstOrDefault(g => !g.Equals(dominantGenre, StringComparison.OrdinalIgnoreCase)
            && !(TagFamilies.FamilyOf(g, TagKind.Genre) is { } f && Short(f).Equals(dominantGenre, StringComparison.OrdinalIgnoreCase))
            && genreWeight[g] >= SecondShare * total);
        var genrePair = second is null ? new List<string> { dominantGenre } : [dominantGenre, second];
        var genrePhrase = genrePair.Count >= 2 ? $"{genrePair[0]} and {genrePair[1]}" : genrePair[0];
        var article = descPhrase.Length > 0 && "aeiou".Contains(descPhrase[0]) ? "An" : "A";
        var description = $"{article} {descPhrase} mix of {genrePhrase} for your {period.Name.ToLowerInvariant()}.";

        var highlight = topGenres.Skip(2).Concat(topMoods)
            .Where(s => s != dominantGenre && s != dominantMood && !genrePair.Contains(s))
            .Distinct()
            .Take(3)
            .ToList();
        if (highlight.Count > 1) description += $" Here's some {string.Join(", ", highlight.Take(highlight.Count - 1))}, and {highlight[^1]} tracks as well.";
        else if (highlight.Count == 1) description += $" Here's some {highlight[0]} tracks as well.";

        var nextUpdate = period.NextChange(now).ToString("h:mm tt", CultureInfo.InvariantCulture);
        description += $"\n\nMade for {listener} • Next update at {nextUpdate}.";

        IReadOnlyList<(string, double)> Shares(Dictionary<string, double> weights) =>
            weights.OrderByDescending(w => w.Value).Take(5).Select(w => (w.Key, total > 0 ? w.Value / total : 0)).ToList();
        return new MelodayName(title, description, dominantMood, descriptor, dominantGenre, eraLabel, nextUpdate,
            Shares(genreWeight), Shares(moodWeight));
    }

    private static void Add(Dictionary<string, double> weights, string key, double amount) =>
        weights[key] = weights.GetValueOrDefault(key) + amount;

    private static string? Top(Dictionary<string, double> weights) =>
        weights.Count == 0 ? null : weights.MaxBy(w => w.Value).Key;

    /// <summary>An era names the mix only when this much of it comes from one decade.</summary>
    public const double EraShare = 0.65;

    private static readonly string[] Fallback = ["Vibrant", "Golden", "Easy", "Bright", "Warm"];

    // The day and period close every name, so a word that names another time of day would contradict it.
    private static readonly HashSet<string> AnyTimeOfDay = new(StringComparer.OrdinalIgnoreCase)
        { "Midnight", "Late-night", "Nighttime", "Nightly", "After-dark", "Twilight", "Morning", "Daybreak" };
    private static readonly HashSet<string> NightLight = new(StringComparer.OrdinalIgnoreCase)
        { "Moonlit", "Moonless", "Starlit", "Starless", "Lunar", "Nocturnal", "Dusky", "Lamplit", "Candlelit", "Neon-lit", "Low-lit", "Unlit", "Dimly-lit", "Pitch-black" };
    private static readonly HashSet<string> DayLight = new(StringComparer.OrdinalIgnoreCase)
        { "Sunlit", "Sun-drenched", "Sun-kissed", "Sun-soaked", "Sun-baked", "Sun-bleached", "Sun-faded", "Cloudless", "Light-filled", "Sunny", "Sunless" };
    private static readonly HashSet<string> DayPeriods = new(StringComparer.Ordinal) { "Early Morning", "Morning", "Afternoon" };

    internal static bool TimeFits(string word, MelodayPeriod period) =>
        !AnyTimeOfDay.Contains(word)
        && (!NightLight.Contains(word) || !DayPeriods.Contains(period.Name))
        && (!DayLight.Contains(word) || DayPeriods.Contains(period.Name));

    private static readonly HashSet<string> Minor = new(StringComparer.Ordinal) { "and", "of", "the", "n", "s" };

    private static IEnumerable<string> Tokens(string text) =>
        System.Text.RegularExpressions.Regex.Split(text.ToLowerInvariant(), "[^a-z0-9]+")
            .Where(t => t.Length > 0 && !Minor.Contains(t));

    /// <summary>
    /// True when two labels share a root ("Funky" and "Funk", "Grungy" and "Grunge", "Alt" and "Alternative"), which reads as a stutter in a title.
    /// </summary>
    internal static bool Clashes(string a, string b) =>
        Tokens(a).Any(x => Tokens(b).Any(y =>
        {
            var n = Math.Min(4, Math.Min(x.Length, y.Length));
            return n >= 3 ? x[..n] == y[..n] : x == y;
        }));

    /// <summary>The words a title chose, without "Meloday for" and its closing day and period.</summary>
    public static string Phrase(string? title)
    {
        var text = title?.Trim() ?? string.Empty;
        if (text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) text = text[Prefix.Length..];
        foreach (var p in MelodayPeriods.All.OrderByDescending(p => p.Name.Length))
            if (text.EndsWith(" " + p.Name, StringComparison.OrdinalIgnoreCase)) { text = text[..^(p.Name.Length + 1)]; break; }
        var lastSpace = text.LastIndexOf(' ');
        if (lastSpace > 0 && Enum.TryParse<DayOfWeek>(text[(lastSpace + 1)..], true, out _) && !int.TryParse(text[(lastSpace + 1)..], out _))
            text = text[..lastSpace];
        return text.Trim();
    }

    /// <summary>A genre leads the name only when it's this much of the mix; otherwise its family does.</summary>
    public const double LeadShare = 0.25;

    /// <summary>A second genre is mentioned in the description only when it's this much of the mix.</summary>
    public const double SecondShare = 0.12;

    /// <summary>
    /// The mix's leading genre. Tags are summed by family first, so related tags (R&amp;B, Alternative R&amp;B…) count together.
    /// </summary>
    internal static string? Lead(IReadOnlyDictionary<string, double> genreWeight, double total)
    {
        if (genreWeight.Count == 0 || total <= 0) return null;
        var families = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (genre, weight) in genreWeight)
            Add(families, TagFamilies.FamilyOf(genre, TagKind.Genre) ?? genre, weight);
        var family = families.MaxBy(f => f.Value).Key;
        var members = genreWeight.Where(g => (TagFamilies.FamilyOf(g.Key, TagKind.Genre) ?? g.Key) == family).OrderByDescending(g => g.Value).ToList();
        var best = members.First();
        return best.Value >= LeadShare * total || members.Count == 1 ? best.Key : Short(family);
    }

    /// <summary>A family's name as it reads in a title.</summary>
    private static string Short(string family) => family switch
    {
        "R&B & Soul" => "R&B",
        "Gospel & Christian" => "Gospel",
        "Comedy & Spoken" => "Spoken Word",
        "Kids & Family" => "Family",
        _ => family,
    };

    public static string AiPrompt(MelodayName name, MelodayPeriod period, DateTime now, IReadOnlyCollection<string> avoidWords,
        IReadOnlyCollection<string>? recentTitles = null)
    {
        var banned = avoidWords.Count > 0 ? $"Never use any of these words: {string.Join(", ", avoidWords)}." : string.Empty;
        var recent = (recentTitles ?? []).Select(Phrase).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();
        var fresh = recent.Count > 0 ? $"Recent titles were: {string.Join("; ", recent)}. Don't repeat them or their main words." : string.Empty;
        return $"""
            You are naming a playlist in the style of Spotify Daylist.
            Titles are playful, layered, and inspired by subcultures, aesthetics, music styles, and timestamps.

            Mood: {name.DominantMood}
            Genre: {name.DominantGenre}
            Descriptor: {name.Descriptor}
            Era: {name.EraLabel ?? "modern"}
            Day: {now.ToString("dddd", CultureInfo.InvariantCulture)}
            Period: {period.Name}

            Listening trends centre on {name.DominantGenre} and {name.DominantMood}. The playlist reflects recent plays and adjacent sonic exploration.

            Rules:
            Start with exactly: Meloday for
            Use no more than 6 words total after "Meloday for"
            Do NOT include days of the week or time words like morning, afternoon, evening, night
            Avoid basic genre words and the word music
            Title should make grammatical sense
            Keep it warm and witty, never mean, crude, or try-hard
            {banned}
            {fresh}
            Return a single title only
            """;
    }

    public static string? FromAi(string? answer, MelodayPeriod period, DateTime now, IReadOnlyCollection<string> avoidWords,
        IReadOnlyCollection<string>? recentTitles = null)
    {
        var text = answer?.Trim().Trim('"', '“', '”').Trim();
        if (string.IsNullOrEmpty(text) || !text.StartsWith("Meloday for", StringComparison.OrdinalIgnoreCase) || text.Contains('\n')) return null;
        var words = text[11..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > 6) return null;
        if (avoidWords.Any(w => words.Any(x => x.Trim(',', '.', '!', '?').Equals(w, StringComparison.OrdinalIgnoreCase)))) return null;
        if ((recentTitles ?? []).Any(t => Phrase(t).Equals(string.Join(' ', words), StringComparison.OrdinalIgnoreCase))) return null;
        return $"{Prefix}{string.Join(' ', words)} {now.ToString("dddd", CultureInfo.InvariantCulture)} {period.Name}";
    }
}
