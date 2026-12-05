namespace MelodayMusic.Core.Radio;

public enum PulseFormat { Rotation, NewMusic, Chart, Genre, Throwbacks, WeeklyPicks, ReleaseCountdown, LastFmChart }

/// <summary>A Pulse program. <paramref name="Order"/> is the listener's choice of in order or shuffled; chart programs always keep chart order.</summary>
public sealed record PulseProgramme(string Title, PulseFormat Format, string? Genre = null, PulseScheduleOrder? Order = null)
{
    /// <summary>Programs built on a chart, which always play in chart order.</summary>
    public static bool KeepsChartOrder(PulseFormat format) => format is PulseFormat.Chart or PulseFormat.ReleaseCountdown or PulseFormat.LastFmChart;

    /// <summary>Whether the listener can choose between in order and shuffled.</summary>
    public static bool HasOrderChoice(PulseFormat format) => !KeepsChartOrder(format);

    /// <summary>How the program plays: chart programs in chart order, the rest shuffled unless the listener chose otherwise.</summary>
    public PulseScheduleOrder PlayOrder => KeepsChartOrder(Format) ? PulseScheduleOrder.InOrder : Order ?? PulseScheduleOrder.Shuffle;

    /// <summary>The built-in lineup's program at a time; a saved lineup goes through <see cref="PulseLineup"/>.</summary>
    public static PulseProgramme At(DateTimeOffset time) => PulseLineup.At(PulseLineup.Defaults, time);

    public static PulseProgramme For(PulseFormat format, string? genre = null) => format switch
    {
        PulseFormat.NewMusic => new("New Music", format),
        PulseFormat.Chart => new("Chart Pulse", format),
        PulseFormat.Genre => new(string.IsNullOrWhiteSpace(genre) ? "Genre Focus" : $"{char.ToUpperInvariant(genre.Trim()[0])}{genre.Trim()[1..]} Focus", format, genre?.Trim()),
        PulseFormat.Throwbacks => new("Then & Now", format),
        PulseFormat.WeeklyPicks => new("Weekly Picks", format),
        PulseFormat.ReleaseCountdown => new("New Release Countdown", format),
        PulseFormat.LastFmChart => new("Last.fm Chart", format),
        _ => new("Continuous Pulse", PulseFormat.Rotation),
    };

    public string Description => Format switch
    {
        PulseFormat.Rotation when Title == "Morning Pulse" => "Easy favourites to start the day",
        PulseFormat.Rotation => "Your whole library on rotation",
        PulseFormat.NewMusic => "Fresh releases and recent additions",
        PulseFormat.Chart => "What's trending in your library",
        PulseFormat.Throwbacks => "Older favourites mixed with new ones",
        PulseFormat.WeeklyPicks => "The week's strongest new songs",
        PulseFormat.ReleaseCountdown => "The top new songs, counted down",
        PulseFormat.LastFmChart => "Last.fm's top songs that you own, straight down the chart",
        PulseFormat.Genre when Genre == "rap" => "Hip-hop and R&B from your library",
        PulseFormat.Genre when !string.IsNullOrWhiteSpace(Genre) => $"{char.ToUpperInvariant(Genre[0])}{Genre[1..]} from your library",
        _ => "One genre from your library",
    };

    public HeadlinerPools Select(HeadlinerPools pools, DateTimeOffset time)
    {
        var all = pools.Played.Concat(pools.Fresh).Concat(pools.Trending).DistinctBy(t => t.RatingKey).ToList();
        var selected = Format switch
        {
            PulseFormat.NewMusic => pools.Fresh.Concat(pools.Trending).DistinctBy(t => t.RatingKey).ToList(),
            PulseFormat.Chart => pools.Trending.ToList(),
            PulseFormat.Genre => all.Where(t => t.Genres.Any(g => g.Contains(Genre!, StringComparison.OrdinalIgnoreCase)
                || Genre == "rap" && (g.Contains("hip", StringComparison.OrdinalIgnoreCase) || g.Contains("r&b", StringComparison.OrdinalIgnoreCase)))).ToList(),
            PulseFormat.Throwbacks => all.Where(t => t.Year <= time.Year - 10).Take(40).Concat(pools.Fresh.Take(40)).ToList(),
            PulseFormat.WeeklyPicks => pools.Fresh.OrderByDescending(t => ArtistBlocks.HitScore(t)).Take(40).ToList(),
            PulseFormat.ReleaseCountdown => pools.Fresh.OrderByDescending(t => ArtistBlocks.HitScore(t)).Take(20).Reverse().ToList(),
            PulseFormat.LastFmChart => (pools.LastFm ?? []).ToList(),
            _ => all,
        };
        if (selected.Select(LiveRotation.ArtistOf).Distinct().Count() < 8) return pools;
        var keys = selected.Select(t => t.RatingKey).ToHashSet();
        return new(selected, pools.Fresh.Where(t => keys.Contains(t.RatingKey)).ToList(), pools.Trending.Where(t => keys.Contains(t.RatingKey)).ToList(),
            pools.LastFm?.Where(t => keys.Contains(t.RatingKey)).ToList());
    }

    /// <summary>
    /// The songs in the order they air when the program plays in order, or null when it's shuffled into artist blocks
    /// (or there's too little to choose from). Pass the pools <see cref="Select"/> returned.
    /// </summary>
    public IReadOnlyList<BlockPick>? OrderedPicks(HeadlinerPools pools)
    {
        if (PlayOrder != PulseScheduleOrder.InOrder) return null;
        var all = pools.Played.Concat(pools.Fresh).Concat(pools.Trending).DistinctBy(t => t.RatingKey);
        var tracks = Format switch
        {
            PulseFormat.Chart => pools.Trending.Reverse().ToList(),
            PulseFormat.ReleaseCountdown => pools.Fresh.OrderByDescending(t => ArtistBlocks.HitScore(t)).Take(20).Reverse().ToList(),
            // Straight down the chart: the rotation keeps one artist from playing twice running and works down it batch by batch.
            PulseFormat.LastFmChart => (pools.LastFm ?? []).Take(40).ToList(),
            // Newest releases first, each album front to back.
            PulseFormat.NewMusic => pools.Fresh.Concat(pools.Trending).DistinctBy(t => t.RatingKey)
                .OrderByDescending(t => t.Year ?? 0).ThenBy(t => t.AlbumRatingKey).ThenBy(t => t.DiscNumber ?? 1).ThenBy(t => t.TrackNumber ?? 0).ToList(),
            // Oldest to newest, a trip through the years.
            PulseFormat.Throwbacks => all.OrderBy(t => t.Year ?? int.MaxValue).ThenBy(t => t.AlbumRatingKey).ThenBy(t => t.TrackNumber ?? 0).ToList(),
            PulseFormat.WeeklyPicks => all.OrderByDescending(t => ArtistBlocks.HitScore(t)).ToList(),
            // Your most-played songs first.
            _ => all.OrderByDescending(t => t.ViewCount).ThenByDescending(t => t.LastViewedAt ?? DateTimeOffset.MinValue).ToList(),
        };
        if (tracks.Select(LiveRotation.ArtistOf).Distinct().Count() < 8) return null;
        var picks = Format is PulseFormat.LastFmChart ? tracks : tracks.DistinctBy(LiveRotation.ArtistOf).Take(20).ToList();
        return picks.Select(t => new BlockPick(t, 0)).ToList();
    }

    public static DateTimeOffset NextBoundary(DateTimeOffset at) => PulseLineup.NextBoundary(PulseLineup.Defaults, at);
}
