namespace MelodayMusic.Core.Playlists;

/// <summary>A play of a song. Deliberate plays are the ones you chose (your library, your own playlists, other Plex apps),
/// not Meloday, mixes, radio or a Made by Meloday playlist playing it for you.</summary>
public sealed record RotationPlay(string Key, string? Artist, DateTimeOffset At, bool Deliberate);

/// <summary>A song that could go on a list. Recording is the same for every copy of one recording, so copies never sit side by side.
/// Fit, Close and Saved only matter to My Discoveries: how well it suits you, whether it is in the genres and sounds you play,
/// and whether you've saved it (rated it).</summary>
public sealed record RotationSong(string Key, string Artist, string Recording, double Fit = 0, bool Close = true, bool Saved = false);

/// <summary>One week's three lists, kept so the next weeks know what was on them.</summary>
public sealed record RotationEdition(DateOnly Week, DateTimeOffset BuiltAt, IReadOnlyDictionary<string, IReadOnlyList<string>> Lists);

/// <summary>A list as made: its songs in order, and a line for every rule that had to give to fill it.</summary>
public sealed record RotationList(string Id, IReadOnlyList<string> Keys, IReadOnlyList<string> Relaxed);

/// <summary>
/// My Obsessions, My Echo Chamber and My Discoveries: three lists of 30, new every week, that balance rotation with songs that
/// have earned another week. Each list has its main rules, then fallbacks applied in order until it reaches 30. The three never
/// share a song or a recording.
/// </summary>
public static class Rotations
{
    public const string Obsessions = "obsessions";
    public const string EchoChamber = "echo-chamber";
    public const string Discoveries = "discoveries";
    public const int Length = 30;

    public static IReadOnlyList<PlaylistRecipe> Recipes { get; } =
    [
        new(Obsessions, "My Obsessions",
            "The songs you can't stop playing right now, most played first. Plays from this playlist don't count toward keeping a song here.",
            [], [], null, PlaylistShelf.Rotation),
        new(EchoChamber, "My Echo Chamber",
            "Old favourites you haven't played in a while: songs you loved across months, years ago. Each one rests for eight weeks before it can come back.",
            [], [], null, PlaylistShelf.Rotation),
        new(Discoveries, "My Discoveries",
            "Songs from your library you've never played, mostly by artists you haven't heard yet. Thirty new ones every week.",
            [], [], null, PlaylistShelf.Rotation),
    ];

    public static bool IsRotation(string id) => id is Obsessions or EchoChamber or Discoveries;

    /// <summary>Everything the lists need to know about your listening, read once from every play.</summary>
    public sealed class Listening
    {
        private readonly Dictionary<string, List<DateTimeOffset>> _all = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<DateTimeOffset>> _chosen = new(StringComparer.Ordinal);
        private readonly HashSet<string> _artists = new(StringComparer.OrdinalIgnoreCase);

        public Listening(IEnumerable<RotationPlay> plays)
        {
            foreach (var play in plays)
            {
                Add(_all, play.Key, play.At);
                if (play.Deliberate) Add(_chosen, play.Key, play.At);
                if (!string.IsNullOrWhiteSpace(play.Artist)) _artists.Add(play.Artist.Trim());
            }
            foreach (var list in _all.Values) list.Sort();
            foreach (var list in _chosen.Values) list.Sort();
        }

        private static void Add(Dictionary<string, List<DateTimeOffset>> map, string key, DateTimeOffset at)
        {
            if (!map.TryGetValue(key, out var list)) map[key] = list = [];
            list.Add(at);
        }

        public bool Played(string key) => _all.ContainsKey(key);
        public bool ArtistPlayed(string? artist) => !string.IsNullOrWhiteSpace(artist) && _artists.Contains(artist.Trim());
        public IReadOnlyList<DateTimeOffset> All(string key) => _all.TryGetValue(key, out var list) ? list : [];
        public IReadOnlyList<DateTimeOffset> Chosen(string key) => _chosen.TryGetValue(key, out var list) ? list : [];
        public IEnumerable<string> PlayedKeys => _all.Keys;
        public IEnumerable<string> ChosenKeys => _chosen.Keys;

        public int ChosenSince(string key, DateTimeOffset since) => Chosen(key).Count(t => t > since);
    }

    /// <summary>
    /// Plays from the app's own log, which knows where each play came from, joined with Plex's history, which also has plays from
    /// other Plex apps. A Plex play that matches one in the log (same song, close in time) is the same play; the rest are deliberate.
    /// </summary>
    public static IReadOnlyList<RotationPlay> Combine(IEnumerable<RotationPlay> logged, IEnumerable<(string Key, string? Artist, DateTimeOffset At, long? DurationMs)> plex)
    {
        var result = logged.ToList();
        var byKey = result.GroupBy(p => p.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(p => p.At).OrderBy(t => t).ToList(), StringComparer.Ordinal);
        foreach (var play in plex)
        {
            if (byKey.TryGetValue(play.Key, out var times))
            {
                // Plex stamps a play when it ends or stops, the log when it starts.
                var length = TimeSpan.FromMilliseconds(Math.Clamp(play.DurationMs ?? 0, 0, 3_600_000));
                var match = times.FindIndex(t => play.At >= t - TimeSpan.FromMinutes(5) && play.At <= t + length + TimeSpan.FromMinutes(20));
                if (match >= 0)
                {
                    times.RemoveAt(match);
                    continue;
                }
            }
            result.Add(new RotationPlay(play.Key, play.Artist, play.At, true));
        }
        return result;
    }

    private static int WeeksBetween(DateOnly earlier, DateOnly later) => (later.DayNumber - earlier.DayNumber) / 7;

    private static List<RotationEdition> Before(IEnumerable<RotationEdition> past, DateOnly week) =>
        past.Where(e => e.Week < week).OrderByDescending(e => e.Week).ToList();

    private static IReadOnlyList<string> On(RotationEdition edition, string id) =>
        edition.Lists.TryGetValue(id, out var keys) ? keys : [];

    /// <summary>How many weeks ago a song was last on this list, or null if it never was.</summary>
    private static int? LastOn(IReadOnlyList<RotationEdition> before, DateOnly week, string id, string key) =>
        before.FirstOrDefault(e => On(e, id).Contains(key)) is { } e ? WeeksBetween(e.Week, week) : null;

    private sealed class Filler(int length, int perArtist, ISet<string> usedKeys, ISet<string> usedRecordings)
    {
        private readonly Dictionary<string, int> _perArtist = new(StringComparer.OrdinalIgnoreCase);
        public List<RotationSong> Chosen { get; } = [];
        public bool Full => Chosen.Count >= length;
        public int PerArtist { get; set; } = perArtist;

        public bool Has(string key) => Chosen.Any(s => s.Key == key);

        public bool TryAdd(RotationSong song)
        {
            if (Full || usedKeys.Contains(song.Key) || usedRecordings.Contains(song.Recording)) return false;
            var artist = string.IsNullOrWhiteSpace(song.Artist) ? song.Key : song.Artist.Trim();
            if (_perArtist.GetValueOrDefault(artist) >= PerArtist) return false;
            _perArtist[artist] = _perArtist.GetValueOrDefault(artist) + 1;
            Chosen.Add(song);
            usedKeys.Add(song.Key);
            usedRecordings.Add(song.Recording);
            return true;
        }

        public int Fill(IEnumerable<RotationSong> ranked)
        {
            var added = 0;
            foreach (var song in ranked)
            {
                if (Full) break;
                if (TryAdd(song)) added++;
            }
            return added;
        }
    }

    /// <summary>The songs My Obsessions could take this week, most likely first, so only these need looking up.</summary>
    public static IReadOnlyList<string> ObsessionCandidates(Listening listening, DateTimeOffset now, int max = 600) =>
        listening.ChosenKeys
            .Select(k => (Key: k, Recent: listening.ChosenSince(k, now.AddDays(-90)), Ever: listening.Chosen(k).Count))
            .OrderByDescending(c => c.Recent).ThenByDescending(c => c.Ever).ThenBy(c => c.Key, StringComparer.Ordinal)
            .Take(max).Select(c => c.Key).ToList();

    /// <summary>
    /// My Obsessions: at least 3 deliberate plays in the past 30 days, ranked by plays with the past week's counted twice, 3 songs per
    /// artist at most. A song back from last week needs 3 fresh plays since then, or 5 once it has been on 3 weeks running; one that
    /// drops off rests for 2 weeks.
    /// </summary>
    public static RotationList PickObsessions(Listening listening, IEnumerable<RotationEdition> past, DateTimeOffset now, DateOnly week,
        Func<string, RotationSong?> song, ISet<string> usedKeys, ISet<string> usedRecordings)
    {
        var before = Before(past, week);
        var last = before.FirstOrDefault(e => WeeksBetween(e.Week, week) == 1);
        int Streak(string key)
        {
            var streak = 0;
            foreach (var e in before)
            {
                if (WeeksBetween(e.Week, week) != streak + 1 || !On(e, Obsessions).Contains(key)) break;
                streak++;
            }
            return streak;
        }
        int Plays(string key, int days) => listening.ChosenSince(key, now.AddDays(-days));
        int Recently(string key) => before.Count(e => WeeksBetween(e.Week, week) <= 4 && On(e, Obsessions).Contains(key));

        // null: may not be on this week. Songs that were on last week either earned their place or start their break.
        bool? Returning(string key)
        {
            switch (LastOn(before, week, Obsessions, key))
            {
                case 1:
                    var fresh = listening.ChosenSince(key, last!.BuiltAt);
                    return fresh >= (Streak(key) >= 3 ? 5 : 3) ? true : null;
                case 2:
                    return null;
                default:
                    return false;
            }
        }

        var candidates = ObsessionCandidates(listening, now, int.MaxValue)
            .Select(k => (Key: k, Status: Returning(k), Song: song(k)))
            .Where(c => c.Status is not null && c.Song is not null)
            .Select(c => (c.Key, Returning: c.Status == true, Song: c.Song!, Score: Plays(c.Key, 30) + Plays(c.Key, 7)))
            .ToList();
        IEnumerable<RotationSong> Ranked(Func<(string Key, bool Returning, RotationSong Song, int Score), bool> rule) =>
            candidates.Where(rule).OrderByDescending(c => c.Score).ThenByDescending(c => listening.Chosen(c.Key).LastOrDefault())
                .ThenBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Song);

        var filler = new Filler(Length, 3, usedKeys, usedRecordings);
        var relaxed = new List<string>();
        filler.Fill(Ranked(c => c.Returning || Plays(c.Key, 30) >= 3));
        if (!filler.Full && filler.Fill(Ranked(c => !c.Returning && Plays(c.Key, 30) >= 2 && Plays(c.Key, 7) >= 1)) > 0)
            relaxed.Add("Some songs have 2 plays this month rather than 3, one of them this week.");
        if (!filler.Full && filler.Fill(Ranked(c => !c.Returning && Plays(c.Key, 60) >= 3 && Plays(c.Key, 14) >= 1)) > 0)
            relaxed.Add("Some songs come from your last 60 days, with a play in the past fortnight.");
        if (!filler.Full && filler.Fill(candidates.Where(c => !c.Returning && Plays(c.Key, 90) >= 1)
                .OrderByDescending(c => Plays(c.Key, 90) + c.Score - 2 * Recently(c.Key)).ThenBy(c => c.Key, StringComparer.Ordinal)
                .Select(c => c.Song)) > 0)
            relaxed.Add("Some songs are your most played of the last 90 days.");
        if (!filler.Full && filler.Fill(candidates.Where(c => !c.Returning)
                .OrderByDescending(c => listening.Chosen(c.Key).Count - 2 * Recently(c.Key)).ThenBy(c => c.Key, StringComparer.Ordinal)
                .Select(c => c.Song)) > 0)
            relaxed.Add("There weren't enough recent plays to fill it, so some songs are older favourites.");
        return new RotationList(Obsessions, Spread(filler.Chosen).Select(s => s.Key).ToList(), relaxed);
    }

    /// <summary>The songs My Echo Chamber could take, strongest favourites first.</summary>
    public static IReadOnlyList<string> EchoCandidates(Listening listening, DateTimeOffset now, int max = 1500) =>
        listening.PlayedKeys
            .Select(k => (Key: k, Plays: listening.All(k)))
            .Where(c => c.Plays.Count >= 3 && c.Plays[0] <= now.AddDays(-180) && c.Plays[^1] <= now.AddDays(-14))
            .OrderByDescending(c => c.Plays.Count).ThenBy(c => c.Key, StringComparer.Ordinal)
            .Take(max).Select(c => c.Key).ToList();

    /// <summary>
    /// My Echo Chamber: first played 2+ years ago, 10+ plays over at least 3 separate months, none in the past 30 days, 2 songs per
    /// artist at most. Never two weeks running, and 8 weeks off after each turn. Strong favourites that have gone longest without
    /// being heard or featured come first.
    /// </summary>
    public static RotationList PickEchoChamber(Listening listening, IEnumerable<RotationEdition> past, DateTimeOffset now, DateOnly week,
        Func<string, RotationSong?> song, ISet<string> usedKeys, ISet<string> usedRecordings)
    {
        var before = Before(past, week);
        var candidates = EchoCandidates(listening, now, int.MaxValue)
            .Select(k =>
            {
                var plays = listening.All(k);
                var months = plays.Select(p => p.Year * 12 + p.Month).Distinct().Count();
                var featured = LastOn(before, week, EchoChamber, k);
                var lastHeard = plays[^1];
                var lastFeatured = featured is int w ? now.AddDays(-7 * w) : DateTimeOffset.MinValue;
                var absence = (now - (lastHeard > lastFeatured ? lastHeard : lastFeatured)).TotalDays;
                var strength = Math.Log(1 + plays.Count) + 0.3 * Math.Log(1 + months);
                return (Key: k, First: plays[0], Count: plays.Count, Months: months, Last: lastHeard, Featured: featured,
                    Score: strength * (1 + absence / 365), Song: song(k));
            })
            .Where(c => c.Song is not null && c.Last <= now.AddDays(-30) && c.Featured is not 1)
            .ToList();
        IEnumerable<RotationSong> Ranked(int years, int plays, int months, int cooldown, double minDays = 0) => candidates
            .Where(c => (years > 0 ? c.First <= now.AddYears(-years) : c.First <= now.AddDays(-minDays))
                && c.Count >= plays && c.Months >= months && (c.Featured is null || c.Featured >= cooldown))
            .OrderByDescending(c => c.Score).ThenBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Song!);

        var filler = new Filler(Length, 2, usedKeys, usedRecordings);
        var relaxed = new List<string>();
        filler.Fill(Ranked(2, 10, 3, 8));
        if (!filler.Full && filler.Fill(Ranked(2, 5, 3, 8)) > 0) relaxed.Add("Some songs have 5 or more plays rather than 10.");
        if (!filler.Full && filler.Fill(Ranked(1, 5, 3, 8)) > 0) relaxed.Add("Some songs were first played a year ago rather than two.");
        if (!filler.Full && filler.Fill(Ranked(1, 5, 3, 4)) > 0) relaxed.Add("Some songs were here 4 weeks ago rather than 8.");
        if (!filler.Full && filler.Fill(Ranked(1, 5, 3, 2)) > 0) relaxed.Add("Some songs were here 2 weeks ago.");
        if (!filler.Full && filler.Fill(Ranked(0, 3, 2, 2, minDays: 180)) > 0)
            relaxed.Add("Your history is still short, so some songs are favourites from six months ago with fewer plays.");
        return new RotationList(EchoChamber, Spread(filler.Chosen).Select(s => s.Key).ToList(), relaxed);
    }

    /// <summary>
    /// My Discoveries: songs with no plays that you haven't saved, any year, 2 per artist at most, aiming for 15 or more by artists
    /// you've never played. All 30 change every week; a song that was on and still hasn't been played rests for 26 weeks.
    /// </summary>
    public static RotationList PickDiscoveries(Listening listening, IEnumerable<RotationEdition> past, DateOnly week,
        IEnumerable<RotationSong> songs, ISet<string> usedKeys, ISet<string> usedRecordings)
    {
        const int NewArtists = 15;
        var before = Before(past, week);
        var candidates = songs.Where(s => !listening.Played(s.Key))
            .DistinctBy(s => s.Key)
            .Select(s => (Song: s, Featured: LastOn(before, week, Discoveries, s.Key), New: !listening.ArtistPlayed(s.Artist)))
            .Where(c => c.Featured is not 1)
            .OrderByDescending(c => c.Song.Fit).ThenBy(c => c.Song.Key, StringComparer.Ordinal)
            .ToList();
        var filler = new Filler(Length, 2, usedKeys, usedRecordings);
        var relaxed = new List<string>();

        IEnumerable<RotationSong> Ranked(bool far, bool saved, int cooldown) => candidates
            .Where(c => (far || c.Song.Close) && (saved || !c.Song.Saved) && (c.Featured is null || c.Featured >= cooldown))
            .Select(c => c.Song);

        // Artists you've never played go first, up to the target; then the best fits of the rest, new artists or not.
        foreach (var c in candidates.Where(c => c.New && c.Song.Close && !c.Song.Saved && c.Featured is null or >= 26))
        {
            if (filler.Chosen.Count >= NewArtists) break;
            filler.TryAdd(c.Song);
        }
        filler.Fill(Ranked(far: false, saved: false, 26));
        if (filler.Chosen.Count(s => !listening.ArtistPlayed(s.Artist)) < NewArtists)
            relaxed.Add($"Fewer than {NewArtists} songs are by artists new to you.");
        if (!filler.Full && filler.Fill(Ranked(far: true, saved: false, 26)) > 0)
            relaxed.Add("Some songs reach past the genres and sounds you usually play.");
        if (!filler.Full && filler.Fill(Ranked(far: true, saved: true, 26)) > 0)
            relaxed.Add("Some songs are ones you've rated but never played.");
        foreach (var weeks in new[] { 13, 4 })
        {
            if (filler.Full) break;
            var again = candidates.Where(c => c.Featured is int w && w >= weeks && w < 26)
                .OrderByDescending(c => c.Featured).ThenByDescending(c => c.Song.Fit).Select(c => c.Song);
            if (filler.Fill(again) > 0) relaxed.Add($"Some songs were here {weeks} or more weeks ago and are still waiting for a first play.");
        }
        return new RotationList(Discoveries, Spread(filler.Chosen).Select(s => s.Key).ToList(), relaxed);
    }

    /// <summary>Keeps the ranking but moves a song down when it would follow another by the same artist.</summary>
    public static IReadOnlyList<RotationSong> Spread(IReadOnlyList<RotationSong> songs)
    {
        var left = songs.ToList();
        var order = new List<RotationSong>();
        while (left.Count > 0)
        {
            var next = left.FirstOrDefault(s => order.Count == 0 || !string.Equals(s.Artist, order[^1].Artist, StringComparison.OrdinalIgnoreCase)) ?? left[0];
            order.Add(next);
            left.Remove(next);
        }
        return order;
    }
}
