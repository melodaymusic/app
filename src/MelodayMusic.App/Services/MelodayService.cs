using System.Collections.Concurrent;
using System.Text.Json;
using MelodayMusic.Core;
using MelodayMusic.Core.Meloday;
using MelodayMusic.Core.Mixes;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Security;
using MelodayMusic.Core.Services;
using MelodayMusic.Core.Settings;
using MelodayMusic.Core.Taste;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Services;

public sealed record MelodayMix(string Title, string Description, MelodayPeriod Period, DateTime PeriodStart, DateTime MadeAt,
    IReadOnlyList<Track> Tracks, string? CoverPath);

public sealed class MelodayService
{
    public static Station Station { get; } = new()
    {
        RatingKey = "meloday",
        Title = "Meloday",
        StationKind = StationKind.Meloday,
        Colour = "Persimmon",
        Summary = "A mix for this part of your day, made from what you play at this time.",
    };

    private const int UsedHardDays = 2;
    private const int UsedSoftDays = 14;
    private const int FamiliarLookup = 400;
    private const int ArtistPicks = 6;
    private const int UsedKeepDays = 30;
    private const int SonicLimit = 10;
    private const double SonicDistance = 1.0;
    private const int LibrarySample = 1000;
    private static readonly TimeSpan TasteWait = TimeSpan.FromSeconds(45);
    private const string InvisiblePrefix = "ㅤ";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly PlexSession _session;
    private readonly MusicIntelligence _intelligence;
    private readonly Dislikes _dislikes;
    private readonly SettingsStore _settings;
    private readonly DupeStore _dupes;
    private readonly ISecretStore _aiKey;
    private readonly OpenAiClient _openAi;
    private readonly ILogger _log;
    private readonly ConcurrentDictionary<string, AlbumTags> _albums = new(StringComparer.Ordinal);
    private readonly SonicCache _sonic;
    private Timer? _timer;
    private int _preparing;
    public void CatchUp() => Schedule(TimeSpan.FromSeconds(2));

    /// <summary>Moves the parts of the day, or puts them back with null. A mix for the new part waits a little, in case more hours are about to change.</summary>
    public void SetDayParts(IReadOnlyList<int>? starts)
    {
        _settings.Current.MelodayDayParts = starts?.ToList();
        _settings.Save();
        MelodayPeriods.Use(starts);
        Schedule(TimeSpan.FromSeconds(10));
    }

    private void ResetEngine()
    {
        lock (_gate)
        {
            _scopeLifetime.Cancel(); _scopeLifetime = new();
            _currentScope = Scope; Current = null; _making = null;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        CatchUp();
    }
    private readonly object _gate = new();
    private readonly SemaphoreSlim _plexSyncGate = new(1, 1);
    private Task<MelodayMix?>? _making;
    private string? _currentScope;
    private readonly AsyncLocal<string?> _storageScope = new();
    private CancellationTokenSource _scopeLifetime = new();
    private string AccountLibraryScope => $"{_session.Account?.Id ?? _session.Account?.Username}|{_session.Server?.MachineIdentifier}|{_session.Section?.Key}";
    private string Scope => $"{AccountLibraryScope}|{_intelligence.Kind}";
    private readonly Core.Mutes.MuteStore _mutes;
    private Dictionary<string, string[]>? _moodMap;
    private Dictionary<string, string[]>? _eraMap;

    private readonly TasteService _taste;

    public MelodayService(PlexSession session, MusicIntelligence intelligence, Dislikes dislikes, SettingsStore settings, DupeStore dupes, Core.Mutes.MuteStore mutes, ISecretStore aiKey,
        TasteService taste, ILogger<MelodayService> log)
    {
        _taste = taste;
        _dupes = dupes;
        _mutes = mutes;
        _session = session;
        _intelligence = intelligence;
        intelligence.Changed += (_, _) => ResetEngine();
        _dislikes = dislikes;
        _settings = settings;
        _aiKey = aiKey;
        _log = log;
        _openAi = new OpenAiClient(new HttpClient { Timeout = TimeSpan.FromSeconds(20) });
        _sonic = new SonicCache(Path.Combine(AppPaths.Meloday, "sonic.json"), log);
        _session.StateChanged += (_, _) =>
        {
            lock (_gate)
            {
                if (_session.State == SessionState.SignedOut || _session.IsReady && _currentScope != Scope)
                {
                    _scopeLifetime.Cancel(); _scopeLifetime = new();
                    _currentScope = _session.IsReady ? Scope : null;
                    Current = null; _making = null; _albums.Clear();
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
            Schedule(StartDelay);
        };
        Schedule(StartDelay);
    }

    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(2);

    private void Schedule(TimeSpan delay)
    {
        _timer?.Dispose();
        _timer = null;
        if (!_session.IsReady) return;
        _timer = new Timer(_ => Prepare(), null, delay, Timeout.InfiniteTimeSpan);
    }

    private async void Prepare()
    {
        if (Interlocked.Exchange(ref _preparing, 1) != 0) { Schedule(TimeSpan.FromMinutes(1)); return; }
        var retry = false;
        try
        {
            var made = await GetAsync().ConfigureAwait(false);
            retry = made is null || !IsCurrent(made.PeriodStart, DateTime.Now);
            var state = LoadState();
            if (_settings.Current.MelodayPlexPlaylist && Current is { } current && _session.Client is { } client)
            {
                var due = state.PlexSyncedFor != current.PeriodStart || state.PlexCoverVersion != PlexCoverVersion || _plexError is not null;
                var gone = !due && await PlexPlaylistSync.GoneAsync(client, state.PlexPlaylistKey).ConfigureAwait(false);
                if (gone) _log.LogInformation("Meloday: the Plex playlist was deleted on Plex, so it's being made again");
                if (due || gone) await KeepOnPlexAsync(client, current, default).ConfigureAwait(false);
            }
            else if (_settings.Current.MelodayPlexPlaylist)
                _log.LogInformation("Meloday: Plex check skipped (mix ready: {Mix}, connected: {Client})", Current is not null, _session.Client is not null);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Meloday: couldn't prepare the mix ahead of time");
        }
        var now = DateTime.Now;
        var delay = MelodayPeriods.At(now).NextChange(now) - now + TimeSpan.FromMinutes(1);
        Interlocked.Exchange(ref _preparing, 0);
        retry |= Current is null || !IsCurrent(Current.PeriodStart, now);
        var cap = retry || _plexError is not null ? TimeSpan.FromMinutes(5) : KeepOnPlex ? PlexCheckEvery : delay;
        Schedule(delay > cap ? cap : delay);
    }

    // How often a kept Meloday checks that its Plex playlist is still there, so one deleted in another Plex app comes back.
    private static readonly TimeSpan PlexCheckEvery = TimeSpan.FromMinutes(10);


    public event EventHandler? Changed;

    public event EventHandler? PlexSyncChanged;

    private bool _plexSyncing;
    private string? _plexError;

    public bool KeepOnPlex => _settings.Current.MelodayPlexPlaylist;

    public bool HasPlexCopy => KeepOnPlex || PlexCopyKey is not null;

    // The Plex copy of the Meloday mix, matched by its saved key or by the title marker every copy carries.
    public bool IsPlexCopy(Playlist playlist) =>
        playlist.Title.StartsWith(InvisiblePrefix, StringComparison.Ordinal) || (PlexCopyKey is { } key && playlist.RatingKey == key);

    private string? PlexCopyKey
    {
        get
        {
            var path = SharedSyncPath;
            lock (_plexCopyGate)
            {
                var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                if (path != _plexCopyPath || stamp != _plexCopyStamp)
                {
                    _plexCopyPath = path;
                    _plexCopyStamp = stamp;
                    _plexCopyKey = stamp == DateTime.MinValue ? null : Read<string>(path);
                }
                return _plexCopyKey;
            }
        }
    }

    private readonly object _plexCopyGate = new();
    private string? _plexCopyPath;
    private DateTime _plexCopyStamp;
    private string? _plexCopyKey;

    public async Task SetKeepOnPlexAsync(bool on)
    {
        if (_settings.Current.MelodayPlexPlaylist == on) return;
        _settings.Current.MelodayPlexPlaylist = on;
        _settings.Save();
        PlexSyncChanged?.Invoke(this, EventArgs.Empty);
        if (on) await KeepCurrentOnPlexAsync().ConfigureAwait(false);
    }

    public string PlexStatus
    {
        get
        {
            if (!KeepOnPlex) return string.Empty;
            if (_plexSyncing) return "Updating your Plex playlist…";
            if (_plexError is { } error) return $"Couldn't update your Plex playlist ({error}). It tries again with the next Meloday.";
            var state = LoadState();
            return state.PlexSyncedAt is { } at
                ? $"Kept on Plex as one playlist, with its cover and description · updated {at:t}. It updates itself with each new Meloday while Meloday Music is open."
                : "Kept on Plex as one playlist, with its cover and description. It updates itself with each new Meloday while Meloday Music is open.";
        }
    }

    public MelodayMix? Current { get; private set; }

    public bool IsMaking => _making is { IsCompleted: false };

    public bool HasAiKey => _aiKey.HasSecret;

    public Task<MelodayMix?> GetAsync(bool fresh = false)
    {
        lock (_gate)
        {
            if (!_session.IsReady) return Task.FromResult<MelodayMix?>(null);
            if (_making is { IsCompleted: false } making) return making;
            var now = DateTime.Now;
            if (!fresh && Current is { } current && IsCurrent(current.PeriodStart, now)) return Task.FromResult<MelodayMix?>(current);
            var scope = Scope;
            var ct = _scopeLifetime.Token;
            _making = Task.Run(async () =>
            {
                _storageScope.Value = scope;
                try { return fresh ? await MakeAsync(ct).ConfigureAwait(false) : await LoadOrMakeAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return null; }
            });
            return _making;
        }
    }

    private bool IsCurrent(DateTime periodStart, DateTime now) => MelodayPeriods.At(now).StartOf(now) == periodStart;

    private async Task<MelodayMix?> LoadOrMakeAsync(CancellationToken ct)
    {
        var state = LoadState();
        if (state.Mix is { } saved && _session.Server?.MachineIdentifier == saved.Server && _session.Section?.Key == saved.Section
            && IsCurrent(saved.PeriodStart, DateTime.Now) && MelodayPeriods.Named(saved.Period) is { } period && _session.Client is { } client)
        {
            try
            {
                var tracks = (await TracksAsync(client, saved.Keys, ct).ConfigureAwait(false))
                    .Where(t => !_mutes.IsMuted(saved.Server, t.RatingKey, t.ArtistRatingKey)).ToList();
                if (tracks.Count > 0)
                {
                    var cover = saved.Cover is { } path && Path.GetFileName(path).StartsWith(MelodayCover.FilePrefix, StringComparison.Ordinal) && File.Exists(path) ? path : await MelodayCover.RenderAsync(period, saved.Title, saved.MadeAt, _log).ConfigureAwait(false);
                    if (saved.Cover != cover) { saved.Cover = cover; SaveState(state); }
                    var mix = new MelodayMix(saved.Title, saved.Description, period, saved.PeriodStart, saved.MadeAt, tracks, cover);
                    ct.ThrowIfCancellationRequested();
                    if (_storageScope.Value != Scope) return null;
                    return Publish(mix);
                }
            }
            catch (PlexException ex)
            {
                _log.LogInformation("Saved Meloday unavailable: {Message}", ex.Message);
            }
        }
        return await MakeAsync(ct).ConfigureAwait(false);
    }

    private async Task<List<Track>> ApplyDupesAsync(PlexServerClient client, List<Track> tracks, CancellationToken ct)
    {
        var map = _dupes.Map(client.Server.MachineIdentifier);
        if (map.Count == 0 || !tracks.Any(t => map.ContainsKey(t.RatingKey))) return tracks;
        var keys = Dupes.Collapse(tracks.Select(t => t.RatingKey), map);
        var have = tracks.ToDictionary(t => t.RatingKey, StringComparer.Ordinal);
        var missing = keys.Where(k => !have.ContainsKey(k)).ToList();
        if (missing.Count > 0)
            foreach (var t in (await client.GetItemsAsync(missing, ct).ConfigureAwait(false)).OfType<Track>()) have[t.RatingKey] = t;
        return keys.Where(have.ContainsKey).Select(k => have[k]).ToList();
    }

    public async Task ApplyDupesToCurrentAsync()
    {
        if (Current is not { } mix || _session.Client is not { } client) return;
        var tracks = await ApplyDupesAsync(client, mix.Tracks.ToList(), default).ConfigureAwait(false);
        Current = mix with { Tracks = tracks };
        var state = LoadState();
        if (state.Mix is { } saved && saved.PeriodStart == mix.PeriodStart)
        {
            saved.Keys = tracks.Select(t => t.RatingKey).ToList();
            SaveState(state);
        }
    }

    public int PruneMuted()
    {
        if (Current is not { } mix || _session.Server?.MachineIdentifier is not { } server) return 0;
        var kept = mix.Tracks.Where(t => !_mutes.IsMuted(server, t.RatingKey, t.ArtistRatingKey)).ToList();
        if (kept.Count == mix.Tracks.Count || kept.Count == 0) return 0;
        Current = mix with { Tracks = kept };
        var state = LoadState();
        if (state.Mix is { } saved && saved.PeriodStart == mix.PeriodStart)
        {
            saved.Keys = kept.Select(t => t.RatingKey).ToList();
            SaveState(state);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return mix.Tracks.Count - kept.Count;
    }

    private MelodayMix? Publish(MelodayMix? mix)
    {
        if (mix is not null) Current = mix;
        Changed?.Invoke(this, EventArgs.Empty);
        return mix;
    }

    private async Task<MelodayMix?> MakeAsync(CancellationToken ct)
    {
        if (_session.Client is not { } client || _session.Section is not { } section) return Publish(null);
        try
        {
            var mix = await BuildAsync(client, section, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (_storageScope.Value != Scope) return null;
            return Publish(mix);
        }
        catch (Exception ex) when (ex is PlexException or IOException or JsonException or HttpRequestException)
        {
            _log.LogWarning(ex, "Meloday couldn't make a mix");
            return Publish(null);
        }
    }

    private sealed class Run
    {
        public required PlexServerClient Client { get; init; }
        public required string Section { get; init; }
        public required string Server { get; init; }
        public required DislikedSet Disliked { get; init; }
        public required IReadOnlyCollection<string> Skipped { get; init; }
        public required IReadOnlyDictionary<string, DateTime> Used { get; init; }
        public required TasteEngine Taste { get; init; }
        public required MelodayMoment Moment { get; init; }
        public required DateTimeOffset Now { get; init; }
        public HashSet<string> Near { get; } = new(StringComparer.Ordinal);
        public ConcurrentDictionary<string, IReadOnlyList<string>> Similar { get; } = new(StringComparer.Ordinal);
        public ConcurrentDictionary<string, Track> Known { get; } = new(StringComparer.Ordinal);
    }

    // A Meloday works like a daylist: part songs the listener keeps coming back to at this time of day and on this
    // kind of day (familiar), part songs they haven't been playing that fit the same moment by artist, genre, mood
    // and sound (discovery). The Adventure setting moves the balance. Both are drawn at random weighted by score,
    // so the same part of the day next week brings a different mix.
    private async Task<MelodayMix?> BuildAsync(PlexServerClient client, MusicSection section, CancellationToken ct)
    {
        var now = DateTime.Now;
        var at = new DateTimeOffset(now);
        var period = MelodayPeriods.At(now);
        var random = Random.Shared;
        _log.LogInformation("Meloday: making the {Period} mix", period.Name);

        var taste = await _taste.ReadyAsync(TasteWait, ct).ConfigureAwait(false);
        var moment = await Task.Run(() => MelodayMoment.Build(taste.Profile, period, at), ct).ConfigureAwait(false);
        var run = new Run
        {
            Client = client,
            Section = section.Key,
            Server = client.Server.MachineIdentifier,
            Disliked = await _dislikes.GetAsync().ConfigureAwait(false),
            Skipped = _settings.Current.MelodaySkipGenres.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).ToList(),
            Used = LoadUsed(now).GroupBy(e => e.RatingKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Max(e => e.Date), StringComparer.Ordinal),
            Taste = taste,
            Moment = moment,
            Now = at,
        };
        _log.LogInformation("Meloday: {Plays} plays in the taste profile, {Songs} songs fit now, leaning {Genre} and {Mood}",
            taste.Profile.Plays, moment.Songs.Count, moment.DominantGenre, moment.DominantMood);

        var familiarPool = await FamiliarAsync(run, ct).ConfigureAwait(false);
        var familiarScores = familiarPool.ToDictionary(t => t.RatingKey, t => FamiliarScore(run, t), StringComparer.Ordinal);
        double Familiar(Track t) => familiarScores.GetValueOrDefault(t.RatingKey);
        var familiarTarget = (int)Math.Round(MelodayCurator.MaxTracks * Math.Clamp(0.75 - 0.5 * taste.Adventure, 0.2, 0.8));

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var familiar = Choose(MelodayCurator.Draw(familiarPool.Where(t => !Resting(run, t)), Familiar, random), familiarTarget, counts, taken);

        var discoveryPool = (await DiscoveryAsync(run, familiar, ct).ConfigureAwait(false))
            .Where(t => !familiarScores.ContainsKey(t.RatingKey)).ToList();
        var discoveryScores = discoveryPool.ToDictionary(t => t.RatingKey, t => DiscoveryScore(run, t), StringComparer.Ordinal);
        double Discovery(Track t) => discoveryScores.GetValueOrDefault(t.RatingKey);
        var discovery = Choose(MelodayCurator.Draw(discoveryPool.Where(t => !Resting(run, t)), Discovery, random),
            MelodayCurator.MaxTracks - familiar.Count, counts, taken);

        var chosen = familiar.Concat(discovery).ToList();
        if (chosen.Count < MelodayCurator.MaxTracks)
        {
            // Not enough fresh songs for the split: fill from whichever side has songs left, then from songs resting.
            var fresh = MelodayCurator.Draw(familiarPool.Where(t => !Resting(run, t)), Familiar, random)
                .Concat(MelodayCurator.Draw(discoveryPool.Where(t => !Resting(run, t)), Discovery, random));
            chosen.AddRange(Choose(fresh, MelodayCurator.MaxTracks - chosen.Count, counts, taken));
            var resting = familiarPool.Concat(discoveryPool).Where(t => Resting(run, t))
                .OrderBy(t => LastPlayed(run, t) ?? DateTimeOffset.MinValue).ThenByDescending(t => Math.Max(Familiar(t), Discovery(t)));
            chosen.AddRange(Choose(resting, MelodayCurator.MaxTracks - chosen.Count, counts, taken));
        }
        chosen = MelodayText.Dedupe(chosen);
        if (chosen.Count == 0) return null;

        // Open on the song that most belongs to now, then let each song lead to the one that sounds closest.
        var opener = chosen.MaxBy(t => familiarScores.TryGetValue(t.RatingKey, out var s) ? s + 1 : Discovery(t))!;
        chosen.Remove(opener);
        chosen.Insert(0, opener);
        var ordered = await PathfindAsync(run, chosen, ct).ConfigureAwait(false);
        ordered = MelodayCurator.SpreadArtists(ordered);
        ordered = await ApplyDupesAsync(client, ordered, ct).ConfigureAwait(false);
        ordered = ordered.Where(run.Disliked.Allows).ToList();
        if (ordered.Count == 0) return null;
        var familiarCount = ordered.Count(t => familiarScores.ContainsKey(t.RatingKey));
        _log.LogInformation("Meloday: {Familiar} familiar and {New} discovery songs", familiarCount, ordered.Count - familiarCount);

        var recentTitles = RecentTitles(now);
        var avoid = AvoidWords();
        var name = MelodayNaming.Name(period, ordered, Album, MoodMap(), EraMap(), random, now, ListenerName(), recentTitles, avoid);
        var title = await AiTitleAsync(name, period, now, recentTitles, avoid, ct).ConfigureAwait(false) ?? name.Title;

        var cover = await MelodayCover.RenderAsync(period, title, now, _log).ConfigureAwait(false);
        var mix = new MelodayMix(title, name.Description, period, period.StartOf(now), now, ordered, cover);
        ct.ThrowIfCancellationRequested();
        if (_storageScope.Value != Scope || _session.Client != client) return null;
        SaveUsed(LoadUsed(now), mix, now);
        _taste.Shown(ordered);
        _sonic.Save();
        var state = LoadState();
        state.Mix = new SavedMix
        {
            Server = client.Server.MachineIdentifier,
            Section = section.Key,
            Period = period.Name,
            PeriodStart = mix.PeriodStart,
            MadeAt = now,
            Title = title,
            Description = name.Description,
            Keys = ordered.Select(t => t.RatingKey).ToList(),
            Cover = cover,
        };
        SaveState(state);
        _log.LogInformation("Meloday: \"{Title}\" with {Count} tracks", title, ordered.Count);

        if (_settings.Current.MelodayPlexPlaylist) await KeepOnPlexAsync(client, mix, ct).ConfigureAwait(false);
        return mix;
    }

    // Takes songs in order until there are enough, skipping songs already in the mix and artists at their limit.
    private static List<Track> Choose(IEnumerable<Track> ordered, int count, Dictionary<string, int> artists, HashSet<string> taken)
    {
        var chosen = new List<Track>();
        if (count <= 0) return chosen;
        foreach (var t in ordered)
        {
            var artist = MelodayCurator.ArtistOf(t);
            if (taken.Contains(t.RatingKey) || artists.GetValueOrDefault(artist) >= MelodayCurator.ArtistLimit) continue;
            chosen.Add(t);
            taken.Add(t.RatingKey);
            artists[artist] = artists.GetValueOrDefault(artist) + 1;
            if (chosen.Count >= count) break;
        }
        return chosen;
    }

    private static DateTimeOffset? LastPlayed(Run run, Track t)
    {
        var plex = t.LastViewedAt;
        var profile = run.Taste.Profile.LastPlayed(t.RatingKey);
        return plex is { } a && profile is { } b ? (a > b ? a : b) : plex ?? profile;
    }

    // Played in the last few days, or in a Meloday in the last couple: held back unless the mix can't fill without it.
    private static bool Resting(Run run, Track t) =>
        LastPlayed(run, t) is { } played && run.Now - played < Freshness.Rest
        || run.Used.TryGetValue(t.RatingKey, out var used) && run.Now.LocalDateTime - used < TimeSpan.FromDays(UsedHardDays);

    // Songs that were in recent Melodays count down for two weeks, so the same favourites don't open every mix.
    private static double UsedPenalty(Run run, Track t)
    {
        if (!run.Used.TryGetValue(t.RatingKey, out var used)) return 0;
        var days = (run.Now.LocalDateTime - used).TotalDays;
        return days >= UsedSoftDays ? 0 : 0.8 * (1 - days / UsedSoftDays);
    }

    private (double Artist, double Tag, double Sound, double Era) Fit(Run run, Track t)
    {
        var tags = Tags(t);
        return (run.Moment.Artist(t.ArtistTitle ?? t.TrackArtist), run.Moment.Tags(tags.Genres, tags.Moods),
            run.Taste.Sound.Fit(t.RatingKey, run.Now.Hour), run.Moment.Era(tags.Year ?? t.Year));
    }

    private double FamiliarScore(Run run, Track t)
    {
        var (artist, tag, sound, _) = Fit(run, t);
        var fit = 0.55 * run.Moment.Track(t.RatingKey) + 0.2 * artist + 0.1 * tag + 0.15 * sound;
        return 2.2 * fit + 0.6 * run.Taste.Like(t) - 0.5 * Freshness.Penalty(LastPlayed(run, t), run.Now) - UsedPenalty(run, t);
    }

    private double DiscoveryScore(Run run, Track t)
    {
        var (artist, tag, sound, era) = Fit(run, t);
        var fit = 0.35 * artist + 0.25 * tag + 0.25 * sound + 0.05 * era + (run.Near.Contains(t.RatingKey) ? 0.1 : 0);
        return 2.0 * fit + 0.5 * run.Taste.Like(t) + 1.2 * run.Taste.Adventure * TasteEngine.Novelty(t, run.Now)
            - 0.6 * Freshness.Penalty(LastPlayed(run, t), run.Now) - UsedPenalty(run, t);
    }

    // The songs the listener plays at this time, best first.
    private async Task<List<Track>> FamiliarAsync(Run run, CancellationToken ct)
    {
        var keys = run.Moment.Songs.Take(FamiliarLookup).ToList();
        if (keys.Count == 0) return [];
        var tracks = await TracksAsync(run.Client, keys, ct).ConfigureAwait(false);
        foreach (var t in tracks) run.Known[t.RatingKey] = t;
        await LoadAlbumsAsync(run.Client, tracks.Select(t => t.AlbumRatingKey), ct).ConfigureAwait(false);
        return MelodayText.Dedupe(tracks.Where(t => Allowed(run, t)));
    }

    // Songs that could fit now without being habits yet: sonic neighbours of the familiar picks, popular songs by
    // the artists that belong to now, and a sample of the library.
    private async Task<List<Track>> DiscoveryAsync(Run run, IReadOnlyList<Track> familiar, CancellationToken ct)
    {
        var pool = new Dictionary<string, Track>(StringComparer.Ordinal);
        void Add(IEnumerable<Track> tracks) { foreach (var t in tracks) pool.TryAdd(t.RatingKey, t); }

        var near = await SimilarAsync(run, familiar, ct).ConfigureAwait(false);
        foreach (var t in near) run.Near.Add(t.RatingKey);
        Add(near);

        var artists = run.Moment.TopArtists(ArtistPicks).Select(a => run.Taste.Profile.ArtistKey(a)).OfType<string>().ToList();
        var popular = new ConcurrentBag<Track>();
        await Parallel.ForEachAsync(artists, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (key, token) =>
        {
            try { foreach (var t in await run.Client.GetPopularTracksAsync(run.Section, key, 15, token).ConfigureAwait(false)) popular.Add(t); }
            catch (PlexException ex) { _log.LogDebug("Meloday: popular songs unavailable ({Message})", ex.Message); }
        }).ConfigureAwait(false);
        Add(popular);

        foreach (var (sort, size) in new[] { ("addedAt:desc", LibrarySample / 3), ("random", LibrarySample - LibrarySample / 3) })
            Add((await run.Client.GetTracksAsync(run.Section, 0, size, sort, ct).ConfigureAwait(false)).Items);

        var tracks = pool.Values.ToList();
        await LoadAlbumsAsync(run.Client, tracks.Select(t => t.AlbumRatingKey), ct).ConfigureAwait(false);
        return MelodayText.Dedupe(tracks.Where(t => Allowed(run, t)));
    }

    private async Task<List<Track>> SimilarAsync(Run run, IReadOnlyList<Track> references, CancellationToken ct)
    {
        if (!_intelligence.IsAvailable || references.Count == 0) return [];
        await NearestAsync(run, references, ct).ConfigureAwait(false);
        var seen = references.Select(t => t.RatingKey).ToHashSet(StringComparer.Ordinal);
        var keys = new List<string>();
        foreach (var reference in references)
            foreach (var key in run.Similar.GetValueOrDefault(reference.RatingKey) ?? [])
                if (seen.Add(key)) keys.Add(key);

        var missing = keys.Where(k => !run.Known.ContainsKey(k)).ToList();
        if (missing.Count > 0)
            foreach (var t in await TracksAsync(run.Client, missing, ct).ConfigureAwait(false)) run.Known[t.RatingKey] = t;
        return keys.Select(k => run.Known.GetValueOrDefault(k)).OfType<Track>().ToList();
    }

    private async Task NearestAsync(Run run, IEnumerable<Track> tracks, CancellationToken ct)
    {
        var kind = _intelligence.Kind;
        var server = run.Client.Server.MachineIdentifier;
        var missing = new List<string>();
        foreach (var key in tracks.Select(t => t.RatingKey).Distinct().Where(k => !run.Similar.ContainsKey(k)))
        {
            if (kind == Core.Audio.MusicEngineKind.Plex && _sonic.TryGet(server, key) is { } cached) run.Similar[key] = cached;
            else missing.Add(key);
        }
        await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (key, token) =>
        {
            try
            {
                var near = await _intelligence.SimilarAsync<Track>(key, SonicLimit, SonicDistance, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (kind != _intelligence.Kind) return;
                foreach (var t in near) run.Known[t.RatingKey] = t;
                var keys = near.Select(t => t.RatingKey).ToList();
                run.Similar[key] = keys;
                if (kind == Core.Audio.MusicEngineKind.Plex) _sonic.Set(server, key, keys);
            }
            catch (PlexException)
            {
                run.Similar[key] = [];
            }
        }).ConfigureAwait(false);
    }

    private async Task<List<Track>> PathfindAsync(Run run, List<Track> tracks, CancellationToken ct)
    {
        if (!_intelligence.IsAvailable || tracks.Count < 2) return tracks;
        await NearestAsync(run, tracks, ct).ConfigureAwait(false);
        var similar = tracks.DistinctBy(t => t.RatingKey).ToDictionary(t => t.RatingKey,
            t => run.Similar.GetValueOrDefault(t.RatingKey) ?? [], StringComparer.Ordinal);
        return MelodayCurator.Pathfind(tracks, similar);
    }

    private bool Allowed(Run run, Track t) =>
        run.Disliked.Allows(t) && !_mutes.IsMuted(run.Server, t.RatingKey, t.ArtistRatingKey)
        && !MelodayCurator.IsSkipped(t.Genres.Concat(Album(t)?.Genres ?? (IEnumerable<string>)[]), run.Skipped);

    private AlbumTags? Album(Track t) => t.AlbumRatingKey is { } key ? Album(key) : null;

    private AlbumTags? Album(string key) => _albums.GetValueOrDefault(key);

    private AlbumTags Tags(Track t) => Album(t) ?? new AlbumTags(t.Genres.ToHashSet(), t.Moods.ToHashSet(), t.Year);

    private async Task LoadAlbumsAsync(PlexServerClient client, IEnumerable<string?> keys, CancellationToken ct)
    {
        var missing = keys.OfType<string>().Distinct().Where(k => !_albums.ContainsKey(k)).ToList();
        await Parallel.ForEachAsync(missing.Chunk(100), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (chunk, token) =>
        {
            try
            {
                foreach (var album in (await client.GetItemsAsync(chunk, token).ConfigureAwait(false)).OfType<Album>())
                    _albums[album.RatingKey] = new AlbumTags(album.Genres.ToHashSet(StringComparer.Ordinal), album.Moods.ToHashSet(StringComparer.Ordinal), album.Year);
            }
            catch (PlexException ex)
            {
                _log.LogDebug("Album tags unavailable: {Message}", ex.Message);
            }
            foreach (var key in chunk) _albums.TryAdd(key, AlbumTags.Empty);
        }).ConfigureAwait(false);
    }

    private static async Task<List<Track>> TracksAsync(PlexServerClient client, IReadOnlyList<string> keys, CancellationToken ct)
    {
        var found = new ConcurrentDictionary<string, Track>(StringComparer.Ordinal);
        await Parallel.ForEachAsync(keys.Distinct().Chunk(100), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (chunk, token) =>
        {
            foreach (var t in (await client.GetItemsAsync(chunk, token).ConfigureAwait(false)).OfType<Track>()) found[t.RatingKey] = t;
        }).ConfigureAwait(false);
        return keys.Distinct().Where(found.ContainsKey).Select(k => found[k]).ToList();
    }

    private string ListenerName()
    {
        var account = _session.Account;
        var name = !string.IsNullOrWhiteSpace(account?.DisplayName) ? account!.DisplayName! : account?.Username;
        return string.IsNullOrWhiteSpace(name) ? "you" : name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
    }

    private List<string> AvoidWords() =>
        _settings.Current.MelodayAvoidWords.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim()).ToList();

    // The names of the last two weeks of mixes, newest first, so a new name doesn't echo one the listener just saw.
    private List<string> RecentTitles(DateTime now)
    {
        var titles = LoadUsed(now).Where(u => u.Date > now.AddDays(-14)).OrderByDescending(u => u.Date).Select(u => u.Playlist);
        if (LoadState().Mix?.Title is { Length: > 0 } last) titles = titles.Prepend(last);
        return titles.Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).Take(40).ToList();
    }

    private async Task<string?> AiTitleAsync(MelodayName name, MelodayPeriod period, DateTime now,
        IReadOnlyCollection<string> recentTitles, IReadOnlyCollection<string> avoid, CancellationToken ct)
    {
        if (!_settings.Current.MelodayAiTitles || _aiKey.Load() is not { Length: > 0 } key) return null;
        var (result, text) = await _openAi.AnswerAsync(key, MelodayNaming.AiPrompt(name, period, now, avoid, recentTitles), ct).ConfigureAwait(false);
        if (result != OpenAiResult.Ok)
        {
            _log.LogWarning("Meloday: the AI title wasn't available ({Result}); using Meloday's own", result);
            return null;
        }
        return MelodayNaming.FromAi(text, period, now, avoid, recentTitles);
    }

    public async Task<OpenAiResult> SaveAiKeyAsync(string key)
    {
        key = key.Trim();
        var result = await _openAi.CheckKeyAsync(key).ConfigureAwait(false);
        if (result == OpenAiResult.Ok) _aiKey.Save(key);
        return result;
    }

    public void RemoveAiKey() => _aiKey.Clear();

    private async Task KeepOnPlexAsync(PlexServerClient client, MelodayMix mix, CancellationToken ct)
    {
        var syncScope = StorageScope;
        var sharedSyncPath = SharedSyncPath;
        // The response cache would keep answering with a playlist deleted on Plex, so the sync asks Plex itself.
        using var uncached = PlexServerClient.Uncached();
        await _plexSyncGate.WaitAsync(ct).ConfigureAwait(false);
        _log.LogInformation("Meloday: updating the Plex playlist for {Title}", mix.Title);
        _plexSyncing = true;
        _plexError = null;
        PlexSyncChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            if (_session.Client != client || syncScope != Scope) return;
            var state = LoadState();
            var title = InvisiblePrefix + mix.Title;
            var keys = mix.Tracks.Select(t => t.RatingKey).ToList();
            Playlist? playlist = null;
            if (state.PlexPlaylistKey is { } saved)
            {
                // Deleted on Plex since the last update: make a new one while Keep on Plex is on.
                try { playlist = await client.GetPlaylistAsync(saved, ct).ConfigureAwait(false); }
                catch (PlexApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { }
                if (playlist is null) _log.LogInformation("Meloday: the Plex playlist is gone, so a new one is being made");
            }
            if (playlist is null)
            {
                playlist = await client.CreatePlaylistAsync(title, keys, ct).ConfigureAwait(false);
                if (playlist is null) return;
            }
            else
            {
                var current = new List<Track>();
                for (var start = 0; ; start += 200)
                {
                    var page = await client.GetPlaylistItemsAsync(playlist.RatingKey, start, 200, ct).ConfigureAwait(false);
                    current.AddRange(page.Items);
                    if (page.Items.Count < 200) break;
                }
                var have = current.Select(t => t.RatingKey).ToHashSet(StringComparer.Ordinal);
                var wanted = keys.ToHashSet(StringComparer.Ordinal);
                var add = keys.Where(k => !have.Contains(k)).ToList();
                if (add.Count > 0) await client.AddToPlaylistAsync(playlist.RatingKey, add, ct).ConfigureAwait(false);
                foreach (var t in current.Where(t => !wanted.Contains(t.RatingKey) && t.PlaylistItemId is not null))
                    await client.RemovePlaylistItemAsync(playlist.RatingKey, t.PlaylistItemId!, ct).ConfigureAwait(false);
            }
            state.PlexPlaylistKey = playlist.RatingKey;
            Write(sharedSyncPath, playlist.RatingKey);
            SaveState(state);
            await client.EditPlaylistAsync(playlist.RatingKey, title, mix.Description, ct).ConfigureAwait(false);
            var cover = mix.CoverPath;
            if (cover is null || !File.Exists(cover))
                cover = await MelodayCover.RenderAsync(mix.Period, mix.Title, mix.MadeAt, _log).ConfigureAwait(false);
            await SetCoverAsync(client, playlist.RatingKey, cover, ct).ConfigureAwait(false);
            if (syncScope != Scope) return;
            state = LoadState();
            state.PlexSyncedFor = mix.PeriodStart;
            state.PlexSyncedAt = DateTime.Now;
            state.PlexCoverVersion = PlexCoverVersion;
            SaveState(state);
        }
        catch (Exception ex) when (ex is PlexException or IOException)
        {
            _log.LogWarning("Meloday: the Plex playlist wasn't updated: {Message}", ex.Message);
            _plexError = ex is PlexException ? "Plex couldn't be reached or refused it" : ex.Message;
        }
        finally
        {
            _plexSyncing = false;
            _plexSyncGate.Release();
            PlexSyncChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task SetCoverAsync(PlexServerClient client, string playlistKey, string? cover, CancellationToken ct)
    {
        if (cover is null || !File.Exists(cover))
        {
            throw new IOException("The Meloday cover is unavailable; Plex sync will retry.");
        }
        await client.SetPlaylistCoverAsync(playlistKey, await File.ReadAllBytesAsync(cover, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        _log.LogInformation("Meloday: the Plex playlist has its cover");
    }

    public async Task KeepCurrentOnPlexAsync()
    {
        var mix = await GetAsync().ConfigureAwait(false);
        if (mix is null || _session.Client is not { } client || !_settings.Current.MelodayPlexPlaylist) return;
        await KeepOnPlexAsync(client, mix, default).ConfigureAwait(false);
    }

    private sealed class SavedMix
    {
        public string Server { get; set; } = string.Empty;
        public string Section { get; set; } = string.Empty;
        public string Period { get; set; } = string.Empty;
        public DateTime PeriodStart { get; set; }
        public DateTime MadeAt { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public List<string> Keys { get; set; } = [];
        public string? Cover { get; set; }
    }

    private sealed class SavedState
    {
        public string? Scope { get; set; }
        public SavedMix? Mix { get; set; }
        public string? PlexPlaylistKey { get; set; }
        public DateTime? PlexSyncedFor { get; set; }
        public DateTime? PlexSyncedAt { get; set; }
        public int PlexCoverVersion { get; set; }
    }

    private sealed class UsedTrack
    {
        public DateTime Date { get; set; }
        public string Playlist { get; set; } = string.Empty;
        public string RatingKey { get; set; } = string.Empty;
        public string? Title { get; set; }
        public string? Artist { get; set; }
    }

    private sealed class SonicCache(string path, ILogger log)
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
        private readonly object _gate = new();
        private Dictionary<string, Entry>? _entries;
        private bool _dirty;

        public sealed class Entry
        {
            public DateTime At { get; set; }
            public List<string> Keys { get; set; } = [];
        }

        private Dictionary<string, Entry> Entries()
        {
            if (_entries is not null) return _entries;
            try
            {
                _entries = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path)) : null;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                log.LogInformation("Meloday: sonic cache unreadable, starting afresh: {Message}", ex.Message);
            }
            _entries ??= new Dictionary<string, Entry>(StringComparer.Ordinal);
            return _entries;
        }

        public IReadOnlyList<string>? TryGet(string server, string key)
        {
            lock (_gate)
                return Entries().TryGetValue($"{server}|{key}", out var e) && DateTime.Now - e.At < Lifetime ? e.Keys : null;
        }

        public void Set(string server, string key, List<string> keys)
        {
            lock (_gate)
            {
                Entries()[$"{server}|{key}"] = new Entry { At = DateTime.Now, Keys = keys };
                _dirty = true;
            }
        }

        public void Save()
        {
            lock (_gate)
            {
                if (!_dirty || _entries is null) return;
                foreach (var old in _entries.Where(e => DateTime.Now - e.Value.At >= Lifetime).Select(e => e.Key).ToList()) _entries.Remove(old);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var temp = path + ".tmp";
                    File.WriteAllText(temp, JsonSerializer.Serialize(_entries));
                    File.Move(temp, path, overwrite: true);
                    _dirty = false;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.LogInformation("Meloday: sonic cache not saved: {Message}", ex.Message);
                }
            }
        }
    }

    private const int PlexCoverVersion = 12;

    private string StorageScope => _storageScope.Value ?? Scope;
    private string ScopedPath(string name) => Path.Combine(AppPaths.Meloday, name + "-" +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(StorageScope)))[..16] + ".json");
    private string StatePath => ScopedPath("state");
    private string UsedPath => ScopedPath("used");
    private string SharedSyncPath => Path.Combine(AppPaths.Meloday, "plex-sync-" +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AccountLibraryScope)))[..16] + ".json");

    private SavedState LoadState()
    {
        var saved = Read<SavedState>(StatePath);
        if (saved is not null)
        {
            saved.PlexPlaylistKey = Read<string>(SharedSyncPath) ?? saved.PlexPlaylistKey;
            return saved;
        }
        var legacyPath = Path.Combine(AppPaths.Meloday, "state.json");
        var legacy = Read<SavedState>(legacyPath);
        if (!_intelligence.IsMeloday && legacy is not null && (legacy.Scope is null || legacy.Scope == StorageScope)
            && legacy.Mix?.Server == _session.Server?.MachineIdentifier && legacy.Mix?.Section == _session.Section?.Key)
        {
            legacy.Scope = StorageScope;
            Write(legacyPath, legacy);
            Write(StatePath, legacy);
            var used = Read<List<UsedTrack>>(Path.Combine(AppPaths.Meloday, "used.json"));
            if (used is not null && !File.Exists(UsedPath)) Write(UsedPath, used);
            return legacy;
        }
        var shared = Read<string>(SharedSyncPath);
        if (shared is null)
        {
            var oldPath = Path.Combine(AppPaths.Meloday, "state-" + Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AccountLibraryScope)))[..16] + ".json");
            var old = Read<SavedState>(oldPath);
            if (old?.Scope == AccountLibraryScope) shared = old.PlexPlaylistKey;
        }
        return new SavedState { Scope = StorageScope, PlexPlaylistKey = shared };
    }

    private void SaveState(SavedState state)
    {
        if (state.Scope is not null && state.Scope != StorageScope) return;
        state.Scope = StorageScope;
        Write(StatePath, state);
    }

    private List<UsedTrack> LoadUsed(DateTime now) =>
        (Read<List<UsedTrack>>(UsedPath) ?? []).Where(e => e.Date > now.AddDays(-UsedKeepDays)).ToList();

    private void SaveUsed(List<UsedTrack> log, MelodayMix mix, DateTime now)
    {
        log.AddRange(mix.Tracks.Select(t => new UsedTrack { Date = now, Playlist = mix.Title, RatingKey = t.RatingKey, Title = t.Title, Artist = t.ArtistTitle }));
        Write(UsedPath, log);
    }

    private T? Read<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _log.LogWarning("Meloday: {File} unreadable, starting afresh: {Message}", Path.GetFileName(path), ex.Message);
            return null;
        }
    }

    private void Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("Meloday: couldn't save {File}: {Message}", Path.GetFileName(path), ex.Message);
        }
    }

    private Dictionary<string, string[]> MoodMap() => _moodMap ??= Map("moodmap.json");

    private Dictionary<string, string[]> EraMap() => _eraMap ??= Map("eramap.json");

    private Dictionary<string, string[]> Map(string file)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Meloday", file);
            var map = new Dictionary<string, string[]>(
                JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(path)) ?? [], StringComparer.OrdinalIgnoreCase);
            _log.LogInformation("Meloday: {File} loaded ({Count} entries)", file, map.Count);
            return map;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _log.LogWarning("Meloday: {File} unavailable: {Message}", file, ex.Message);
            return [];
        }
    }
}
