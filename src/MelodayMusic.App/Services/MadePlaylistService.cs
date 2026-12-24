using System.Text.Json;
using MelodayMusic.Core;
using MelodayMusic.Core.Meloday;
using MelodayMusic.Core.Mixes;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Playlists;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using MelodayMusic.Core.Taste;
using MelodayMusic.Core.Trends;
using MelodayMusic.Core.Weather;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Services;

public sealed class MadePlaylistService : IDisposable
{
    private const int Minimum = 300;
    private const int RecipesVersion = 5;
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(30);

    private sealed class State
    {
        public Dictionary<string, Edition> Editions { get; set; } = [];
        public Dictionary<string, string> PlexKeys { get; set; } = [];
        public HashSet<string> KeepOnPlex { get; set; } = [];
        public Dictionary<string, List<Rotation>> Rotations { get; set; } = [];
        public Dictionary<string, BirthdayEdition> Birthday { get; set; } = [];
        public Dictionary<string, WeatherEdition> Weather { get; set; } = [];
    }

    // The weather playlist. Only the kind of weather ("rain") and the songs are kept; the place never is.
    private sealed class WeatherEdition
    {
        public string Mood { get; set; } = string.Empty;
        public DateTimeOffset BuiltAt { get; set; }
        public List<string> Tracks { get; set; } = [];
    }

    // The birthday playlists for one week. Only song keys under neutral ids are kept here; the birthday and the titles it gives
    // ("Scorpio", "Class of 2010") never are. Season is the zodiac season it was made in, which is the same for everyone.
    private sealed class BirthdayEdition
    {
        public string Week { get; set; } = string.Empty;
        public string Season { get; set; } = string.Empty;
        public int Recipes { get; set; }
        public DateTimeOffset BuiltAt { get; set; }
        public Dictionary<string, List<string>> Tracks { get; set; } = [];
        public HashSet<string> Widened { get; set; } = [];
    }

    // One week of My Obsessions, My Echo Chamber and My Discoveries. Past weeks are kept for the rules that look back
    // (fresh plays since the last refresh, cooldowns), up to half a year and a bit.
    private sealed class Rotation
    {
        public string Week { get; set; } = string.Empty;
        public DateTimeOffset BuiltAt { get; set; }
        public Dictionary<string, List<string>> Lists { get; set; } = [];
        public Dictionary<string, List<string>> Relaxed { get; set; } = [];
    }

    private const int RotationWeeksKept = 40;

    private sealed class Edition
    {
        public string Week { get; set; } = string.Empty;
        public int Recipes { get; set; }
        public DateTimeOffset BuiltAt { get; set; }
        public Dictionary<string, List<string>> Tracks { get; set; } = [];
    }

    private readonly PlexSession _session;
    private readonly MelodayEngine _engine;
    private readonly TasteService _taste;
    private readonly Dislikes _dislikes;
    private readonly BackgroundAudioAnalysis _analysis;
    private readonly ListeningLog _listening;
    private readonly BirthdayStore _birthday;
    private int _birthdayVersion, _birthdayBuilt;
    private readonly LocationStore _location;
    private readonly WeatherService _weather;
    private int _locationVersion, _locationBuilt;
    private readonly ILogger<MadePlaylistService> _log;
    private readonly string _path = Path.Combine(AppPaths.Root, "made", "playlists.json");
    private readonly SemaphoreSlim _building = new(1, 1);
    private readonly SemaphoreSlim _syncing = new(1, 1);
    private readonly Timer _timer;
    private readonly Dictionary<string, IReadOnlyList<Track>> _resolved = new(StringComparer.Ordinal);
    private State _state;
    private IReadOnlyList<Playlist> _playlists = [];
    private string? _shownScope;

    public MadePlaylistService(PlexSession session, MelodayEngine engine, TasteService taste, Dislikes dislikes, BackgroundAudioAnalysis analysis,
        ListeningLog listening, BirthdayStore birthday, LocationStore location, WeatherService weather, ILogger<MadePlaylistService> log)
    {
        _location = location;
        _weather = weather;
        _listening = listening;
        _birthday = birthday;
        _analysis = analysis;
        _session = session;
        _engine = engine;
        _taste = taste;
        _dislikes = dislikes;
        _log = log;
        _state = Load();
        LoadGenres();
        _session.StateChanged += (_, _) => _ = EnsureAsync();
        var known = analysis.InventoryKnown;
        analysis.Changed += (_, _) =>
        {
            if (known || !analysis.InventoryKnown) return;
            known = true;
            _ = EnsureAsync();
        };
        _birthday.Changed += (_, _) => Rebuild(ref _birthdayVersion);
        _location.Changed += (_, _) => Rebuild(ref _locationVersion);
        _timer = new Timer(_ => _ = EnsureAsync(), null, TimeSpan.FromMinutes(1), CheckEvery);
        _ = EnsureAsync();
    }

    private void LoadGenres()
    {
        if (GenreEssentials.Catalogue.Count > 0) return;
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, "Assets", "Genres", "genres.json");
            if (File.Exists(file)) GenreEssentials.Load(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _log.LogWarning(ex, "Genre Essentials: the genre covers couldn't be read");
        }
    }

    public event EventHandler? Changed;

    public IReadOnlyList<Playlist> Playlists => _playlists;

    public IReadOnlyList<Playlist> On(PlaylistShelf shelf) =>
        _playlists.Where(p => MadePlaylists.RecipeOf(p.RatingKey)?.Shelf == shelf).ToList();

    public string Status { get; private set; } = "Made by Meloday playlists appear once the Meloday Engine has analysed some of your library.";

    public bool Has(PlaylistRecipe recipe)
    {
        return KeysOf(recipe.Id) is { Count: > 0 };
    }

    private List<string>? KeysOf(string id)
    {
        lock (_state)
        {
            if (Rotations.IsRotation(id)) return CurrentRotation(Scope)?.Lists.GetValueOrDefault(id);
            if (BirthdayPlaylists.IsId(id)) return _state.Birthday.TryGetValue(Scope, out var birthday) ? birthday.Tracks.GetValueOrDefault(id) : null;
            if (WeatherPlaylists.IsId(id)) return _state.Weather.TryGetValue(Scope, out var weather) ? weather.Tracks : null;
            return _state.Editions.TryGetValue(Scope, out var edition) ? edition.Tracks.GetValueOrDefault(id) : null;
        }
    }

    // The newest week made, which is this week's once it has been made.
    private Rotation? CurrentRotation(string scope)
    {
        lock (_state) return _state.Rotations.TryGetValue(scope, out var weeks) && weeks.Count > 0 ? weeks[^1] : null;
    }

    public static bool IsMade(MediaItem? item) => item is Playlist p && MadePlaylists.IsKey(p.RatingKey);

    private string Scope => $"{_session.Server?.MachineIdentifier}|{_session.Section?.Key}";

    public IReadOnlySet<string> ManagedPlexKeys
    {
        get
        {
            lock (_state) return _state.PlexKeys.Where(k => k.Key.StartsWith(Scope + "|", StringComparison.Ordinal)).Select(k => k.Value).ToHashSet();
        }
    }

    public IReadOnlyList<Playlist> WithoutCopies(IEnumerable<Playlist> playlists)
    {
        var managed = ManagedPlexKeys;
        return managed.Count == 0 ? playlists.ToList() : playlists.Where(p => !managed.Contains(p.RatingKey)).ToList();
    }

    public bool KeepsOnPlex(Playlist playlist)
    {
        lock (_state) return MadePlaylists.RecipeOf(playlist.RatingKey) is { } r && _state.KeepOnPlex.Contains(Scope + "|" + r.Id);
    }

    public async Task SetKeepOnPlexAsync(Playlist playlist, bool on)
    {
        if (MadePlaylists.RecipeOf(playlist.RatingKey) is not { } recipe) return;
        lock (_state)
        {
            if (on) _state.KeepOnPlex.Add(Scope + "|" + recipe.Id);
            else _state.KeepOnPlex.Remove(Scope + "|" + recipe.Id);
        }
        Save();
        if (on) await SyncAsync(recipe).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<IReadOnlyList<Track>> TracksAsync(Playlist playlist, CancellationToken ct = default)
    {
        if (MadePlaylists.RecipeOf(playlist.RatingKey) is not { } recipe || _session.Client is not { } client) return [];
        if (KeysOf(recipe.Id) is not { Count: > 0 } keys) return [];
        var cacheKey = Scope + "|" + recipe.Id + "|" + string.Join(",", keys);
        lock (_resolved) if (_resolved.TryGetValue(cacheKey, out var known)) return known;
        var items = (await client.GetItemsAsync(keys, ct).ConfigureAwait(false)).OfType<Track>().ToDictionary(t => t.RatingKey, StringComparer.Ordinal);
        IReadOnlyList<Track> tracks = new SongSet().AddNew(keys.Select(k => items.GetValueOrDefault(k)).OfType<Track>());
        lock (_resolved) _resolved[cacheKey] = tracks;
        return tracks;
    }

    public async Task EnsureAsync(bool force = false)
    {
        if (!_session.IsReady || _session.Client is not { } client) return;
        if (!await _building.WaitAsync(0).ConfigureAwait(false)) return;
        try
        {
            var now = DateTimeOffset.Now;
            var week = MadePlaylists.WeekOf(now).ToString("yyyy-MM-dd");
            var scope = Scope;
            bool migrated;
            lock (_state) migrated = PlaylistKeeps.Migrate(_state.KeepOnPlex, _state.PlexKeys.Keys, scope);
            if (migrated) Save();
            Edition? edition;
            lock (_state) _state.Editions.TryGetValue(scope, out edition);
            var rotated = await EnsureRotationsAsync(client, now, force).ConfigureAwait(false);
            var birthdayMade = await EnsureBirthdayAsync(client, now, force).ConfigureAwait(false);
            var weatherMade = await EnsureWeatherAsync(client, now, force).ConfigureAwait(false);
            if (scope != Scope) return;
            if (force || edition is null || edition.Week != week || edition.Tracks.Count == 0 || edition.Recipes != RecipesVersion)
            {
                var made = await BuildAsync(client, now).ConfigureAwait(false);
                if (scope != Scope) return;
                if (made is null)
                {
                    await ShowAsync(edition).ConfigureAwait(false);
                    return;
                }
                edition = made;
                lock (_state) _state.Editions[scope] = edition;
                Save();
                lock (_resolved) _resolved.Clear();
                _log.LogInformation("Made by Meloday: {Count} playlists for the week of {Week}", edition.Tracks.Count, week);
                await ShowAsync(edition).ConfigureAwait(false);
                List<string> kept;
                lock (_state) kept = PlaylistKeeps.InScope(_state.KeepOnPlex, Scope);
                foreach (var id in kept)
                    if (MadePlaylists.RecipeOf(MadePlaylists.KeyPrefix + id) is { } recipe) await SyncAsync(recipe).ConfigureAwait(false);
                return;
            }
            if (_shownScope != Scope || _playlists.Count == 0 || rotated || birthdayMade || weatherMade) await ShowAsync(edition).ConfigureAwait(false);
            bool keepsWeather;
            lock (_state) keepsWeather = _state.KeepOnPlex.Contains(Scope + "|" + WeatherPlaylists.Id);
            if (weatherMade && keepsWeather && WeatherPlaylists.Current is { } forecast) await SyncAsync(forecast).ConfigureAwait(false);
            if (birthdayMade)
            {
                List<string> birthdays;
                lock (_state) birthdays = PlaylistKeeps.InScope(_state.KeepOnPlex, Scope).Where(BirthdayPlaylists.IsId).ToList();
                foreach (var id in birthdays)
                    if (MadePlaylists.RecipeOf(MadePlaylists.KeyPrefix + id) is { } recipe) await SyncAsync(recipe).ConfigureAwait(false);
            }
            if (rotated)
            {
                List<string> kept;
                lock (_state) kept = PlaylistKeeps.InScope(_state.KeepOnPlex, Scope).Where(Rotations.IsRotation).ToList();
                foreach (var id in kept)
                    if (MadePlaylists.RecipeOf(MadePlaylists.KeyPrefix + id) is { } recipe) await SyncAsync(recipe).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException or IOException)
        {
            _log.LogInformation("Made by Meloday: not made this time ({Message})", ex.Message);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Made by Meloday: not made this time; tried again later");
        }
        finally
        {
            _building.Release();
        }
    }

    public async Task RebuildGenresAsync()
    {
        if (!_session.IsReady || _session.Client is not { } client) return;
        await _building.WaitAsync().ConfigureAwait(false);
        try
        {
            var scope = Scope;
            Edition? edition;
            lock (_state) _state.Editions.TryGetValue(scope, out edition);
            if (edition is null)
            {
                _log.LogWarning("Genre Essentials rebuild: no saved edition is available");
                return;
            }
            var disliked = await _dislikes.GetAsync().ConfigureAwait(false);
            var genres = new Edition();
            if (!await AddGenresAsync(client, genres, disliked.Eligible, DateTimeOffset.Now).ConfigureAwait(false)) return;
            if (scope != Scope) return;
            lock (_state)
            {
                foreach (var id in edition.Tracks.Keys.Where(id => GenreEssentials.CoverOf(id) is not null).ToList())
                    edition.Tracks.Remove(id);
                foreach (var (id, tracks) in genres.Tracks) edition.Tracks[id] = tracks;
            }
            Save();
            lock (_resolved) _resolved.Clear();
            await ShowAsync(edition).ConfigureAwait(false);
            List<string> kept;
            lock (_state) kept = PlaylistKeeps.InScope(_state.KeepOnPlex, scope)
                .Where(id => GenreEssentials.CoverOf(id) is not null).ToList();
            foreach (var id in kept)
                if (GenreEssentials.RecipeOf(id) is { } recipe) await SyncAsync(recipe).ConfigureAwait(false);
            _log.LogInformation("Genre Essentials rebuild: {Count} playlists rebuilt with cover version {Version}",
                genres.Tracks.Count, GenreCoverArt.Version);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Genre Essentials rebuild failed");
        }
        finally
        {
            _building.Release();
        }
    }

    private async Task<Edition?> BuildAsync(PlexServerClient client, DateTimeOffset now)
    {
        if (_engine.Vocabulary is not { } vocabulary)
        {
            Status = "Made by Meloday playlists need the Meloday Engine's words, which couldn't be loaded.";
            return null;
        }
        if (!_analysis.InventoryKnown)
        {
            Status = "Made by Meloday playlists are being made once the Meloday Engine has read your library.";
            return null;
        }
        var snapshot = _engine.Snapshot();
        if (snapshot.Count < Minimum)
        {
            Status = _analysis.Learning
                ? $"Made by Meloday playlists appear once the Meloday Engine has analysed {Minimum:N0} of your songs ({snapshot.Count:N0} so far)."
                : $"Made by Meloday playlists need the Meloday Engine to know {Minimum:N0} of your songs ({snapshot.Count:N0} so far). Turn on learning under Settings > Audio Analysis.";
            return null;
        }
        var disliked = await _dislikes.GetAsync().ConfigureAwait(false);
        var calibration = await _engine.CalibrationAsync().ConfigureAwait(false);
        var taste = _taste.Engine;
        var library = await Task.Run(() => Candidates(snapshot, disliked.Eligible)).ConfigureAwait(false);
        var week = MadePlaylists.WeekOf(now);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var edition = new Edition { Week = week.ToString("yyyy-MM-dd"), BuiltAt = now, Recipes = RecipesVersion };
        foreach (var recipe in MadePlaylists.Recipes)
        {
            var pool = await Task.Run(() => MadePlaylists.Pool(recipe, library, vocabulary, calibration, used)).ConfigureAwait(false);
            if (pool.Count < MadePlaylists.Smallest) continue;
            var fresh = (await client.GetItemsAsync(pool.Select(p => p.Candidate.Key)).ConfigureAwait(false))
                .OfType<Track>().ToDictionary(t => t.RatingKey, StringComparer.Ordinal);
            var current = pool
                .Select(p => (Candidate: p.Candidate with { Item = fresh.GetValueOrDefault(p.Candidate.Key) ?? p.Candidate.Item }, p.Fit))
                .Where(p => fresh.ContainsKey(p.Candidate.Key) && disliked.Eligible(p.Candidate.Item))
                .ToList();
            Func<Track, double> score = recipe.Hour is int hour
                ? t => taste.Score(t, new DateTimeOffset(now.Date.AddHours(hour), now.Offset))
                : t => taste.Like(t) + 1.2 * taste.Adventure * TasteEngine.Novelty(t, now) - Freshness.Penalty(t.LastViewedAt, now);
            var picked = MadePlaylists.Pick(current, score, MadePlaylists.Seed(recipe, week));
            if (picked.Count == 0) continue;
            edition.Tracks[recipe.Id] = picked.Select(t => t.RatingKey).ToList();
            used.UnionWith(edition.Tracks[recipe.Id]);
            _taste.Shown(picked);
        }
        await AddGenresAsync(client, edition, disliked.Eligible, now).ConfigureAwait(false);
        await AddScenesAsync(client, edition, library, disliked.Eligible, week, now).ConfigureAwait(false);
        if (edition.Tracks.Count == 0)
        {
            Status = _analysis.Learning
                ? "The Meloday Engine hasn't found enough songs for any moment yet. It keeps learning in the background."
                : "The Meloday Engine hasn't found enough songs for any moment yet, and learning is turned off under Settings > Audio Analysis.";
            return null;
        }
        return edition;
    }

    private static List<PlaylistCandidate<Track>> Candidates(IReadOnlyDictionary<string, EngineProfile> snapshot, Func<Track, bool> eligible)
    {
        var vectors = snapshot.Values.ToDictionary(p => p.Track.RatingKey, p => p.Vector, StringComparer.Ordinal);
        return MelodayText.Dedupe(snapshot.Values.Select(p => p.Track).Where(eligible))
            .Select(t => new PlaylistCandidate<Track>(t, t.RatingKey, t.ArtistTitle ?? t.DisplayArtist, vectors[t.RatingKey]))
            .ToList();
    }

    private void Rebuild(ref int version)
    {
        Interlocked.Increment(ref version);
        _ = Task.Run(async () =>
        {
            // Waits out a build that's already running, so the change isn't missed until the next half-hourly check.
            await _building.WaitAsync().ConfigureAwait(false);
            _building.Release();
            await EnsureAsync().ConfigureAwait(false);
        });
    }

    /// <summary>Builds or clears birthday playlists and returns whether the display should change. Only selected track keys are sent to Plex.</summary>
    private async Task<bool> EnsureBirthdayAsync(PlexServerClient client, DateTimeOffset now, bool force)
    {
        var version = Volatile.Read(ref _birthdayVersion);
        var changed = version != _birthdayBuilt;
        if (changed)
            lock (_state) _state.Birthday.Clear();
        if (_birthday.Get() is not { } birthday)
        {
            bool had;
            lock (_state)
            {
                had = _state.Birthday.Count > 0;
                _state.Birthday.Clear();
            }
            _birthdayBuilt = version;
            if (!had && !changed) return false;
            Save();
            BirthdayPlaylists.Use([]);
            MadePlaylistCover.Forget(BirthdayPlaylists.Ids);
            if (_session.Server?.MachineIdentifier is { } server)
            {
                var recents = App.Services.GetRequiredService<Core.Home.RecentStore>();
                foreach (var id in BirthdayPlaylists.Ids) recents.Forget(server, Core.Pins.PinKind.Playlist, MadePlaylists.KeyPrefix + id);
            }
            lock (_resolved) _resolved.Clear();
            return true;
        }
        var scope = Scope;
        var week = MadePlaylists.WeekOf(now).ToString("yyyy-MM-dd");
        var season = Zodiac.Of(DateOnly.FromDateTime(now.DateTime)).Name;
        BirthdayEdition? edition;
        lock (_state) _state.Birthday.TryGetValue(scope, out edition);
        if (!force && edition is not null && edition.Week == week && edition.Season == season
            && edition.Recipes == RecipesVersion) return false;
        try
        {
            var made = await BuildBirthdayAsync(client, birthday, now).ConfigureAwait(false);
            if (made is null) return changed;
            if (scope != Scope || version != Volatile.Read(ref _birthdayVersion)) return true;
            lock (_state) _state.Birthday[scope] = made;
            _birthdayBuilt = version;
            Save();
            lock (_resolved) _resolved.Clear();
            _log.LogInformation("Made by Meloday: birthday playlists made for the week of {Week}", week);
            return true;
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException or IOException)
        {
            _log.LogInformation("Made by Meloday: birthday playlists not made this time ({Message})", ex.Message);
            return changed;
        }
    }

    private async Task<BirthdayEdition?> BuildBirthdayAsync(PlexServerClient client, DateOnly birthday, DateTimeOffset now)
    {
        if (_engine.Vocabulary is not { } vocabulary || !_analysis.InventoryKnown) return null;
        var snapshot = _engine.Snapshot();
        if (snapshot.Count < Minimum) return null;
        var disliked = await _dislikes.GetAsync().ConfigureAwait(false);
        var calibration = await _engine.CalibrationAsync().ConfigureAwait(false);
        var taste = _taste.Engine;
        var library = await Task.Run(() => Candidates(snapshot, disliked.Eligible)).ConfigureAwait(false);
        var today = DateOnly.FromDateTime(now.DateTime);
        var week = MadePlaylists.WeekOf(now);
        var edition = new BirthdayEdition { Week = week.ToString("yyyy-MM-dd"), Season = Zodiac.Of(today).Name, Recipes = RecipesVersion, BuiltAt = now };
        var used = new HashSet<string>(StringComparer.Ordinal);
        // Your taste leads: what you play, rate, skip and come back to, and what you usually play at this time of day. The sign or
        // the years only decide which songs are in the running, and for the year lists taste counts for even more than the year.
        double Score(Track t) => taste.Score(t, now);
        foreach (var plan in BirthdayPlaylists.Plan(birthday, today))
        {
            var seed = MadePlaylists.Seed(plan.Recipe, week);
            var (pool, widened) = await Task.Run(() =>
            {
                if (!plan.ByYear) return (MadePlaylists.Pool(plan.Recipe, library, vocabulary, calibration, used), false);
                var years = BirthdayPlaylists.YearPool(plan, library.Where(c => !used.Contains(c.Key)).ToList(), ReleaseYears.Of, out var wide);
                if (plan.BySound)
                    return (MadePlaylists.Pool(plan.Recipe, years.Select(p => p.Candidate).ToList(), vocabulary, calibration, strict: true), wide);
                // A span of years can hold thousands of songs; keep the few hundred that suit you best before asking Plex for them.
                var random = new Random(seed);
                var top = years.Select(p => (p, Rank: p.Fit + YearTaste * Score(p.Candidate.Item) + 0.3 * random.NextDouble()))
                    .OrderByDescending(p => p.Rank).Take(MadePlaylists.PoolSize).Select(p => p.p).ToList();
                return ((IReadOnlyList<(PlaylistCandidate<Track> Candidate, double Fit)>)top, wide);
            }).ConfigureAwait(false);
            if (pool.Count < MadePlaylists.Smallest) continue;
            var fresh = (await client.GetItemsAsync(pool.Select(p => p.Candidate.Key)).ConfigureAwait(false))
                .OfType<Track>().ToDictionary(t => t.RatingKey, StringComparer.Ordinal);
            var current = pool
                .Select(p => (Candidate: p.Candidate with { Item = fresh.GetValueOrDefault(p.Candidate.Key) ?? p.Candidate.Item }, p.Fit))
                .Where(p => fresh.ContainsKey(p.Candidate.Key) && disliked.Eligible(p.Candidate.Item))
                .ToList();
            var picked = MadePlaylists.Pick(current, Score, seed, tasteWeight: plan.ByYear && !plan.BySound ? YearTaste : MadePlaylists.TasteWeight);
            if (picked.Count == 0) continue;
            edition.Tracks[plan.Recipe.Id] = picked.Select(t => t.RatingKey).ToList();
            if (widened) edition.Widened.Add(plan.Recipe.Id);
            used.UnionWith(edition.Tracks[plan.Recipe.Id]);
            _taste.Shown(picked);
        }
        return edition;
    }

    private async Task AddBirthdayAsync(List<Playlist> playlists, HashSet<string> shown)
    {
        BirthdayEdition? edition;
        lock (_state) _state.Birthday.TryGetValue(Scope, out edition);
        if (_birthday.Get() is not { } birthday || edition is null || edition.Tracks.Count == 0)
        {
            BirthdayPlaylists.Use([]);
            return;
        }
        var plans = BirthdayPlaylists.Plan(birthday, DateOnly.FromDateTime(edition.BuiltAt.LocalDateTime), edition.Widened);
        BirthdayPlaylists.Use(plans.Select(p => p.Recipe).ToList());
        foreach (var recipe in plans.Select(p => p.Recipe))
        {
            if (!edition.Tracks.TryGetValue(recipe.Id, out var keys) || keys.Count == 0) continue;
            var cover = await CoverAsync(recipe, keys, shown).ConfigureAwait(false);
            playlists.Add(new Playlist
            {
                RatingKey = MadePlaylists.KeyFor(recipe),
                Title = recipe.Title,
                Summary = recipe.Id == BirthdayPlaylists.Birthday
                    ? $"{recipe.Description} Made from your birthday, which stays on this PC."
                    : $"{recipe.Description} Made from your birthday, which stays on this PC. New every Monday.",
                TrackCount = keys.Count,
                Thumb = cover,
                UpdatedAt = edition.BuiltAt,
                SubtitleOverride = "Made by Meloday",
            });
        }
    }

    private const double YearTaste = 1.4;

    /// <summary>
    /// Makes the weather playlist when the weather turns, or once a day if it doesn't, and clears it when the place is removed.
    /// True when what's shown should change. The place goes only to the weather service; Plex gets the song keys, as for any playlist.
    /// </summary>
    private async Task<bool> EnsureWeatherAsync(PlexServerClient client, DateTimeOffset now, bool force)
    {
        var scope = Scope;
        var version = Volatile.Read(ref _locationVersion);
        var changed = version != _locationBuilt;
        if (changed)
            lock (_state) _state.Weather.Remove(Scope);
        var weather = _location.Get() is null ? null : await _weather.NowAsync().ConfigureAwait(false);
        if (_location.Get() is null)
        {
            bool had;
            lock (_state)
            {
                had = _state.Weather.Count > 0;
                _state.Weather.Clear();
            }
            _locationBuilt = version;
            if (!had && !changed) return false;
            Save();
            WeatherPlaylists.Use(null);
            MadePlaylistCover.Forget([WeatherPlaylists.Id]);
            if (_session.Server?.MachineIdentifier is { } server)
                App.Services.GetRequiredService<Core.Home.RecentStore>().Forget(server, Core.Pins.PinKind.Playlist, MadePlaylists.KeyPrefix + WeatherPlaylists.Id);
            lock (_resolved) _resolved.Clear();
            return true;
        }
        if (scope != Scope || version != Volatile.Read(ref _locationVersion)) return true;
        if (weather is null) return changed;
        var recipe = WeatherPlaylists.For(weather);
        var mood = WeatherPlaylists.MoodOf(weather);
        WeatherEdition? edition;
        lock (_state) _state.Weather.TryGetValue(Scope, out edition);
        if (!force && edition is not null && edition.Mood == mood && now - edition.BuiltAt < TimeSpan.FromDays(1)) return false;
        try
        {
            var made = await BuildWeatherAsync(client, recipe, mood, now).ConfigureAwait(false);
            if (made is null) return changed;
            if (scope != Scope || version != Volatile.Read(ref _locationVersion)) return true;
            lock (_state) _state.Weather[scope] = made;
            _locationBuilt = version;
            Save();
            lock (_resolved) _resolved.Clear();
            _log.LogInformation("Made by Meloday: weather playlist made for {Weather}", mood);
            return true;
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException or IOException)
        {
            _log.LogInformation("Made by Meloday: weather playlist not made this time ({Message})", ex.Message);
            return changed;
        }
    }

    private async Task<WeatherEdition?> BuildWeatherAsync(PlexServerClient client, PlaylistRecipe recipe, string mood, DateTimeOffset now)
    {
        if (_engine.Vocabulary is not { } vocabulary || !_analysis.InventoryKnown) return null;
        var snapshot = _engine.Snapshot();
        if (snapshot.Count < Minimum) return null;
        var disliked = await _dislikes.GetAsync().ConfigureAwait(false);
        var calibration = await _engine.CalibrationAsync().ConfigureAwait(false);
        var taste = _taste.Engine;
        var library = await Task.Run(() => Candidates(snapshot, disliked.Eligible)).ConfigureAwait(false);
        var pool = await Task.Run(() => MadePlaylists.Pool(recipe, library, vocabulary, calibration)).ConfigureAwait(false);
        if (pool.Count < MadePlaylists.Smallest) return null;
        var fresh = (await client.GetItemsAsync(pool.Select(p => p.Candidate.Key)).ConfigureAwait(false))
            .OfType<Track>().ToDictionary(t => t.RatingKey, StringComparer.Ordinal);
        var current = pool
            .Select(p => (Candidate: p.Candidate with { Item = fresh.GetValueOrDefault(p.Candidate.Key) ?? p.Candidate.Item }, p.Fit))
            .Where(p => fresh.ContainsKey(p.Candidate.Key) && disliked.Eligible(p.Candidate.Item))
            .ToList();
        var picked = MadePlaylists.Pick(current, t => taste.Score(t, now), MadePlaylists.Stable($"{WeatherPlaylists.Id}|{mood}|{now:yyyy-MM-dd-HH}"));
        if (picked.Count == 0) return null;
        _taste.Shown(picked);
        return new WeatherEdition { Mood = mood, BuiltAt = now, Tracks = picked.Select(t => t.RatingKey).ToList() };
    }

    private async Task AddWeatherAsync(List<Playlist> playlists, HashSet<string> shown)
    {
        WeatherEdition? edition;
        lock (_state) _state.Weather.TryGetValue(Scope, out edition);
        if (_location.Get() is null || edition is null || edition.Tracks.Count == 0 || WeatherPlaylists.ForMood(edition.Mood) is not { } recipe)
        {
            WeatherPlaylists.Use(null);
            return;
        }
        WeatherPlaylists.Use(recipe);
        playlists.Add(new Playlist
        {
            RatingKey = MadePlaylists.KeyFor(recipe),
            Title = recipe.Title,
            Summary = $"{recipe.Description} Picked from songs you love for the weather where you are, and it changes when the weather does.",
            TrackCount = edition.Tracks.Count,
            Thumb = await CoverAsync(recipe, edition.Tracks, shown).ConfigureAwait(false),
            UpdatedAt = edition.BuiltAt,
            SubtitleOverride = "Made by Meloday",
        });
    }

    private async Task<bool> AddGenresAsync(PlexServerClient client, Edition edition, Func<Track, bool> eligible, DateTimeOffset now)
    {
        if (GenreEssentials.Catalogue.Count == 0 || _session.Section is not { } section) return false;
        try
        {
            var tags = await client.GetTagsAsync(section.Key, TagKind.Genre, PlexTypes.Track).ConfigureAwait(false);
            var matched = GenreEssentials.Match(GenreEssentials.Catalogue, tags);
            if (matched.Count == 0) return false;
            var recent = (await client.GetTracksAsync(section.Key, 0, 500, "lastViewedAt:desc", default,
                new KeyValuePair<string, string?>("viewCount>>", "0")).ConfigureAwait(false)).Items;
            var played = ListeningProfile.Genres(recent, now).GroupBy(t => GenreEssentials.Normalize(t.Tag))
                .ToDictionary(g => g.Key, g => g.Sum(t => t.Weight));
            var order = matched.OrderByDescending(m => played.GetValueOrDefault(GenreEssentials.Normalize(m.Tag.Title)))
                .ThenByDescending(m => m.Tag.Count ?? 0).ThenBy(m => m.Cover.Genre, StringComparer.Ordinal).ToList();
            var made = 0;
            foreach (var (cover, tag) in order)
            {
                if (made >= GenreEssentials.Count) break;
                var ranked = await client.GetTracksAsync(section.Key, 0, 100, "ratingCount:desc", default,
                    new KeyValuePair<string, string?>("genre", tag.FilterValue), new KeyValuePair<string, string?>("ratingCount>>", "0")).ConfigureAwait(false);
                var picked = GenreEssentials.Pick(ranked.Items.Where(eligible));
                if (picked.Count == 0) continue;
                edition.Tracks[GenreEssentials.IdPrefix + cover.Slug] = picked.Select(t => t.RatingKey).ToList();
                made++;
            }
            _log.LogInformation("Genre Essentials: {Made} of {Matched} genres with covers", made, matched.Count);
            return made > 0;
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
        {
            _log.LogInformation("Genre Essentials: not made this time ({Message})", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Makes the scenes you play most (<see cref="Scenes"/>). Genres and styles come from the albums, where Plex keeps the detailed ones.
    /// </summary>
    private async Task AddScenesAsync(PlexServerClient client, Edition edition, IReadOnlyList<PlaylistCandidate<Track>> library,
        Func<Track, bool> eligible, DateOnly week, DateTimeOffset now)
    {
        try
        {
            var taste = await _taste.ReadyAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            var known = library.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
            var plays = taste.Profile.TimedPlays.Where(p => known.Contains(p.Key)).ToList();
            if (plays.Count < Scenes.FewestPlays) return;

            var albums = (await client.GetItemsAsync(library.Select(c => c.Item.AlbumRatingKey).OfType<string>()).ConfigureAwait(false)).OfType<Album>()
                .ToDictionary(a => a.RatingKey, a => a.Genres.Concat(a.Styles).Select(GenreEssentials.Normalize).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
            var tags = library.ToDictionary(c => c.Key, c => (IReadOnlySet<string>)c.Item.Genres.Select(GenreEssentials.Normalize)
                .Concat(albums.GetValueOrDefault(c.Item.AlbumRatingKey ?? string.Empty) ?? []).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

            var yours = await Task.Run(() => Scenes.All
                .Select(s => (s.Recipe, Songs: Scenes.Songs(s, library, t => tags[t.RatingKey], ReleaseYears.Of)))
                .Where(s => s.Songs.Count >= MadePlaylists.Length)
                .Select(s => (s.Recipe, s.Songs, Affinity: Scenes.Affinity(s.Songs.Select(c => c.Key).ToHashSet(StringComparer.Ordinal), library.Count, plays)))
                .Where(s => s.Affinity is not null)
                .OrderByDescending(s => s.Affinity)
                .ToList()).ConfigureAwait(false);

            var used = new HashSet<string>(StringComparer.Ordinal);
            var made = 0;
            foreach (var (recipe, songs, _) in yours)
            {
                if (made >= Scenes.Most) break;
                var best = songs.Where(c => !used.Contains(c.Key)).OrderByDescending(c => taste.Score(c.Item, now)).Take(MadePlaylists.PoolSize).ToList();
                var fresh = (await client.GetItemsAsync(best.Select(c => c.Key)).ConfigureAwait(false))
                    .OfType<Track>().ToDictionary(t => t.RatingKey, StringComparer.Ordinal);
                var pool = best.Where(c => fresh.TryGetValue(c.Key, out var track) && eligible(track))
                    .Select(c => (Candidate: c with { Item = fresh[c.Key] }, Fit: 1.0)).ToList();
                var picked = MadePlaylists.Pick(pool, t => taste.Score(t, now), MadePlaylists.Seed(recipe, week));
                if (picked.Count == 0) continue;
                edition.Tracks[recipe.Id] = picked.Select(t => t.RatingKey).ToList();
                used.UnionWith(edition.Tracks[recipe.Id]);
                made++;
            }
            _log.LogInformation("Scenes: {Made} of {Count} fit this listener", made, Scenes.All.Count);
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
        {
            _log.LogInformation("Scenes: not made this time ({Message})", ex.Message);
        }
    }

    private async Task<string?> CoverAsync(PlaylistRecipe recipe, IReadOnlyList<string> keys, HashSet<string> shown)
    {
        if (GenreEssentials.CoverOf(recipe.Id) is { } genre) return await GenreCoverArt.RenderAsync(genre, _log).ConfigureAwait(false);
        if (BirthdayPlaylists.SignOf(recipe) is { } sign && await MadePlaylistCover.RenderZodiacAsync(recipe, sign, _log).ConfigureAwait(false) is { } zodiac)
            return zodiac;
        return await MadePlaylistCover.RenderAsync(recipe, await ArtistPhotoAsync(keys, shown).ConfigureAwait(false), _log).ConfigureAwait(false);
    }

    /// <summary>
    /// The photo for a playlist's cover: the first artist in it, in playlist order, who has a photo and isn't already on another
    /// playlist's cover this week (several playlists often start with the same favourite); the first with a photo if every one is.
    /// </summary>
    private async Task<CoverPhoto?> ArtistPhotoAsync(IReadOnlyList<string> keys, HashSet<string> shown)
    {
        if (_session.Client is not { } client || keys.Count == 0) return null;
        try
        {
            var first = keys.Take(30).ToList();
            var tracks = (await client.GetItemsAsync(first).ConfigureAwait(false)).OfType<Track>().ToDictionary(t => t.RatingKey, StringComparer.Ordinal);
            var ordered = first.Select(k => tracks.GetValueOrDefault(k)).OfType<Track>()
                .Where(t => t.ArtistThumb is { Length: > 0 } && !string.Equals(t.ArtistTitle, "Various Artists", StringComparison.OrdinalIgnoreCase))
                .DistinctBy(t => t.ArtistRatingKey ?? t.ArtistThumb)
                .ToList();
            var artwork = App.Services.GetRequiredService<ArtworkService>();
            foreach (var track in ordered.Where(t => !shown.Contains(t.ArtistRatingKey ?? t.ArtistThumb!)).Concat(ordered))
            {
                if (await artwork.GetLocalPathAsync(track.ArtistThumb, 1000).ConfigureAwait(false) is not { } path) continue;
                var artist = track.ArtistRatingKey ?? track.ArtistThumb!;
                shown.Add(artist);
                return new CoverPhoto(artist, path);
            }
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException or IOException)
        {
            _log.LogInformation("Made by Meloday: no artist photo for a cover this time ({Message})", ex.Message);
        }
        return null;
    }

    private async Task ShowAsync(Edition? edition)
    {
        var scope = Scope;
        var birthdayVersion = Volatile.Read(ref _birthdayVersion);
        var locationVersion = Volatile.Read(ref _locationVersion);
        var playlists = new List<Playlist>();
        var shown = new HashSet<string>(StringComparer.Ordinal);
        if (CurrentRotation(Scope) is { } rotation)
            foreach (var recipe in Rotations.Recipes)
            {
                if (!rotation.Lists.TryGetValue(recipe.Id, out var keys) || keys.Count == 0) continue;
                var (photo, artist) = await FirstArtistPhotoAsync(keys).ConfigureAwait(false);
                if (photo is not null) shown.Add(photo.Artist);
                var cover = await MadePlaylistCover.RenderAsync(recipe, photo, _log).ConfigureAwait(false);
                playlists.Add(DescribeRotation(recipe, keys.Count, cover, artist, rotation.BuiltAt, rotation.Relaxed.GetValueOrDefault(recipe.Id) ?? []));
            }
        if (edition is not null)
        {
            var recipes = MadePlaylists.Recipes.Concat(edition.Tracks.Keys.Select(id => GenreEssentials.RecipeOf(id) ?? Scenes.RecipeOf(id)).OfType<PlaylistRecipe>());
            foreach (var recipe in recipes)
            {
                if (!edition.Tracks.TryGetValue(recipe.Id, out var keys) || keys.Count == 0) continue;
                var cover = await CoverAsync(recipe, keys, shown).ConfigureAwait(false);
                playlists.Add(Describe(recipe, keys.Count, cover, edition.BuiltAt));
            }
        }
        await AddBirthdayAsync(playlists, shown).ConfigureAwait(false);
        await AddWeatherAsync(playlists, shown).ConfigureAwait(false);
        if (edition is null && playlists.Count == 0 && !_playlists.Any(p => BirthdayPlaylists.IsKey(p.RatingKey) || WeatherPlaylists.IsKey(p.RatingKey))) return;
        if (scope != Scope || birthdayVersion != Volatile.Read(ref _birthdayVersion) || locationVersion != Volatile.Read(ref _locationVersion)) return;
        _shownScope = scope;
        _playlists = playlists;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static Playlist Describe(PlaylistRecipe recipe, int count, string? cover, DateTimeOffset builtAt) => new()
    {
        RatingKey = MadePlaylists.KeyFor(recipe),
        Title = recipe.Title,
        Summary = recipe.Shelf switch
        {
            PlaylistShelf.Genre => $"{recipe.Description} Most popular first, two songs per artist at most. New every Monday.",
            PlaylistShelf.Scene => $"{recipe.Description} It's here because you play a lot of it. New every Monday.",
            _ => $"{recipe.Description} Made by Meloday from how your music sounds and what you love. New every Monday.",
        },
        TrackCount = count,
        Thumb = cover,
        UpdatedAt = builtAt,
        SubtitleOverride = recipe.Shelf == PlaylistShelf.Genre ? "Genre Essentials" : "Made by Meloday",
    };

    private static Playlist DescribeRotation(PlaylistRecipe recipe, int count, string? cover, string? artist, DateTimeOffset builtAt,
        IReadOnlyList<string> relaxed)
    {
        var summary = new List<string> { recipe.Description };
        if (count < Rotations.Length) summary.Add($"There's only enough in your listening for {count} this week.");
        summary.AddRange(relaxed);
        if (artist is not null) summary.Add($"On the cover: {artist}.");
        summary.Add($"Made {builtAt.ToLocalTime():d MMMM yyyy}.");
        return new Playlist
        {
            RatingKey = MadePlaylists.KeyFor(recipe),
            Title = recipe.Title,
            Summary = string.Join(" ", summary),
            TrackCount = count,
            Thumb = cover,
            UpdatedAt = builtAt,
            SubtitleOverride = "Made by Meloday",
        };
    }

    /// <summary>The first artist on a list who has a photo, for its cover, and their name for the description.</summary>
    private async Task<(CoverPhoto? Photo, string? Artist)> FirstArtistPhotoAsync(IReadOnlyList<string> keys)
    {
        if (_session.Client is not { } client || keys.Count == 0) return (null, null);
        try
        {
            var first = keys.Take(30).ToList();
            var tracks = (await client.GetItemsAsync(first).ConfigureAwait(false)).OfType<Track>().ToDictionary(t => t.RatingKey, StringComparer.Ordinal);
            var artwork = App.Services.GetRequiredService<ArtworkService>();
            foreach (var track in first.Select(k => tracks.GetValueOrDefault(k)).OfType<Track>())
            {
                if (track.ArtistThumb is not { Length: > 0 } thumb || string.Equals(track.ArtistTitle, "Various Artists", StringComparison.OrdinalIgnoreCase)) continue;
                if (await artwork.GetLocalPathAsync(thumb, 1000).ConfigureAwait(false) is not { } path) continue;
                return (new CoverPhoto(track.ArtistRatingKey ?? thumb, path), track.ArtistTitle ?? track.DisplayArtist);
            }
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException or IOException)
        {
            _log.LogInformation("Made by Meloday: no artist photo for a cover this time ({Message})", ex.Message);
        }
        return (null, null);
    }

    /// <summary>Makes this week's My Obsessions, My Echo Chamber and My Discoveries if they aren't made yet. True when they were.</summary>
    private async Task<bool> EnsureRotationsAsync(PlexServerClient client, DateTimeOffset now, bool force)
    {
        var scope = Scope;
        var week = MadePlaylists.WeekOf(now);
        if (!force && CurrentRotation(scope)?.Week == week.ToString("yyyy-MM-dd")) return false;
        if (_session.Section is not { } section) return false;
        try
        {
            var account = _session.Server?.Owned == true ? "1" : null;
            var plex = await client.GetHistoryAsync(section.Key, DateTimeOffset.FromUnixTimeSeconds(1), account, 100_000).ConfigureAwait(false);
            // Meloday, mixes, radio and Made by Meloday playlists (these three too) play songs for you, so their plays don't count as chosen.
            static bool Chosen(LoggedPlay p) => p.Source == ListenSource.Library || (p.Source == ListenSource.Playlist && !MadePlaylists.IsKey(p.From));
            var plays = Rotations.Combine(
                _listening.Plays().Select(p => new RotationPlay(p.Track, p.Artist, p.At, Chosen(p))),
                plex.Select(h => (h.RatingKey, h.Artist, h.ViewedAt, h.DurationMs)));
            var listening = new Rotations.Listening(plays);
            List<RotationEdition> past;
            lock (_state)
                past = (_state.Rotations.GetValueOrDefault(scope) ?? []).Select(r => new RotationEdition(DateOnly.Parse(r.Week), r.BuiltAt,
                    r.Lists.ToDictionary(l => l.Key, l => (IReadOnlyList<string>)l.Value))).ToList();
            var disliked = await _dislikes.GetAsync().ConfigureAwait(false);
            var taste = _taste.Engine;

            var wanted = Rotations.ObsessionCandidates(listening, now).Concat(Rotations.EchoCandidates(listening, now)).Distinct().ToList();
            var known = (await client.GetItemsAsync(wanted).ConfigureAwait(false)).OfType<Track>().Where(disliked.Eligible)
                .ToDictionary(t => t.RatingKey, StringComparer.Ordinal);
            static RotationSong Song(Track t, double fit = 0, bool close = true) =>
                new(t.RatingKey, t.ArtistTitle ?? t.DisplayArtist, MelodayText.Fingerprint(t), fit, close, t.UserRating is > 0);
            RotationSong? Played(string key) => known.TryGetValue(key, out var t) ? Song(t) : null;

            var unplayed = (await client.GetTracksAsync(section.Key, 0, 2500, "random", default,
                new KeyValuePair<string, string?>("viewCount<<", "1")).ConfigureAwait(false)).Items
                .Where(t => disliked.Eligible(t) && !listening.Played(t.RatingKey)).ToList();
            var random = new Random(MadePlaylists.Stable(scope + "|" + week.ToString("yyyy-MM-dd")));
            var fresh = unplayed.Select(t =>
            {
                var like = taste.Like(t);
                return Song(t, like + 0.25 * random.NextDouble(), like > 0 || taste.SoundFit(t) > 0);
            }).ToList();

            var usedKeys = new HashSet<string>(StringComparer.Ordinal);
            var usedRecordings = new HashSet<string>(StringComparer.Ordinal);
            var lists = new[]
            {
                Rotations.PickObsessions(listening, past, now, week, Played, usedKeys, usedRecordings),
                Rotations.PickEchoChamber(listening, past, now, week, Played, usedKeys, usedRecordings),
                Rotations.PickDiscoveries(listening, past, week, fresh, usedKeys, usedRecordings),
            };
            var made = new Rotation
            {
                Week = week.ToString("yyyy-MM-dd"),
                BuiltAt = now,
                Lists = lists.Where(l => l.Keys.Count > 0).ToDictionary(l => l.Id, l => l.Keys.ToList()),
                Relaxed = lists.Where(l => l.Relaxed.Count > 0).ToDictionary(l => l.Id, l => l.Relaxed.ToList()),
            };
            if (scope != Scope) return false;
            lock (_state)
            {
                if (!_state.Rotations.TryGetValue(scope, out var weeks)) _state.Rotations[scope] = weeks = [];
                weeks.RemoveAll(r => r.Week == made.Week);
                weeks.Add(made);
                weeks.Sort((a, b) => string.CompareOrdinal(a.Week, b.Week));
                if (weeks.Count > RotationWeeksKept) weeks.RemoveRange(0, weeks.Count - RotationWeeksKept);
            }
            Save();
            lock (_resolved) _resolved.Clear();
            _log.LogInformation("Made by Meloday: weekly lists made from {Plays} plays: {Lists}", plays.Count,
                string.Join(", ", lists.Select(l => $"{l.Id} {l.Keys.Count}" + (l.Relaxed.Count > 0 ? $" ({l.Relaxed.Count} rules relaxed)" : ""))));
            return true;
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException or IOException)
        {
            _log.LogInformation("Made by Meloday: weekly lists not made this time ({Message})", ex.Message);
            return false;
        }
    }

    /// <summary>Pushes every Made by Meloday playlist kept on Plex again, as it is this week.</summary>
    public async Task<int> SyncKeptAsync()
    {
        if (_playlists.Count == 0) await EnsureAsync().ConfigureAwait(false);
        List<string> kept;
        lock (_state) kept = PlaylistKeeps.InScope(_state.KeepOnPlex, Scope);
        var synced = 0;
        foreach (var id in kept)
            if (MadePlaylists.RecipeOf(MadePlaylists.KeyPrefix + id) is { } recipe)
            {
                await SyncAsync(recipe).ConfigureAwait(false);
                synced++;
            }
        return synced;
    }

    private async Task SyncAsync(PlaylistRecipe recipe)
    {
        if (_session.Client is not { } client) return;
        var scope = Scope;
        await _syncing.WaitAsync().ConfigureAwait(false);
        try
        {
            if (scope != Scope || _shownScope != scope) return;
            var playlist = _playlists.FirstOrDefault(p => p.RatingKey == MadePlaylists.KeyFor(recipe));
            if (playlist is null) return;
            var tracks = await TracksAsync(playlist).ConfigureAwait(false);
            if (tracks.Count == 0 || scope != Scope) return;
            var plexKey = scope + "|" + recipe.Id;
            string? saved;
            lock (_state) _state.PlexKeys.TryGetValue(plexKey, out saved);
            var key = await PlexPlaylistSync.SyncAsync(client, saved, recipe.Title, playlist.Summary ?? recipe.Description, tracks,
                playlist.Thumb ?? await CoverAsync(recipe, tracks.Select(t => t.RatingKey).ToList(), []).ConfigureAwait(false), created: key =>
                {
                    lock (_state) _state.PlexKeys[plexKey] = key;
                    Save();
                }).ConfigureAwait(false);
            if (key is not null && key != saved)
            {
                lock (_state) _state.PlexKeys[plexKey] = key;
                Save();
            }
        }
        catch (Exception ex) when (ex is PlexException or IOException or HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning(ex, "Made by Meloday: {Playlist} couldn't be updated on Plex", BirthdayPlaylists.LogName(recipe));
        }
        finally
        {
            _syncing.Release();
        }
    }

    private State Load()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(_path)) ?? new State() : new State();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            FileRecovery.Preserve(_path);
            return new State();
        }
    }

    private readonly object _saveGate = new();

    private void Save()
    {
        lock (_saveGate) SaveLocked();
    }

    private void SaveLocked()
    {
        string json;
        lock (_state) json = JsonSerializer.Serialize(_state);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Made by Meloday: couldn't save the playlists");
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        _building.Dispose();
        _syncing.Dispose();
    }
}
