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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Services;

public sealed class MadePlaylistService : IDisposable
{
    private const int Minimum = 300;
    private const int RecipesVersion = 4;
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(30);

    private sealed class State
    {
        public Dictionary<string, Edition> Editions { get; set; } = [];
        public Dictionary<string, string> PlexKeys { get; set; } = [];
        public HashSet<string> KeepOnPlex { get; set; } = [];
        public Dictionary<string, List<Rotation>> Rotations { get; set; } = [];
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
    private readonly ILogger<MadePlaylistService> _log;
    private readonly string _path = Path.Combine(AppPaths.Root, "made", "playlists.json");
    private readonly SemaphoreSlim _building = new(1, 1);
    private readonly SemaphoreSlim _syncing = new(1, 1);
    private readonly Timer _timer;
    private readonly Dictionary<string, IReadOnlyList<Track>> _resolved = new(StringComparer.Ordinal);
    private State _state;
    private IReadOnlyList<Playlist> _playlists = [];

    public MadePlaylistService(PlexSession session, MelodayEngine engine, TasteService taste, Dislikes dislikes, BackgroundAudioAnalysis analysis,
        ListeningLog listening, ILogger<MadePlaylistService> log)
    {
        _listening = listening;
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
        lock (_state) return MadePlaylists.RecipeOf(playlist.RatingKey) is { } r && _state.KeepOnPlex.Contains(r.Id);
    }

    public async Task SetKeepOnPlexAsync(Playlist playlist, bool on)
    {
        if (MadePlaylists.RecipeOf(playlist.RatingKey) is not { } recipe) return;
        lock (_state)
        {
            if (on) _state.KeepOnPlex.Add(recipe.Id);
            else _state.KeepOnPlex.Remove(recipe.Id);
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
            Edition? edition;
            lock (_state) _state.Editions.TryGetValue(scope, out edition);
            var rotated = await EnsureRotationsAsync(client, now, force).ConfigureAwait(false);
            if (force || edition is null || edition.Week != week || edition.Tracks.Count == 0 || edition.Recipes != RecipesVersion)
            {
                var made = await BuildAsync(client, now).ConfigureAwait(false);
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
                lock (_state) kept = [.. _state.KeepOnPlex];
                foreach (var id in kept)
                    if (MadePlaylists.RecipeOf(MadePlaylists.KeyPrefix + id) is { } recipe) await SyncAsync(recipe).ConfigureAwait(false);
                return;
            }
            if (_playlists.Count == 0 || rotated) await ShowAsync(edition).ConfigureAwait(false);
            if (rotated)
            {
                List<string> kept;
                lock (_state) kept = _state.KeepOnPlex.Where(Rotations.IsRotation).ToList();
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
        var library = await Task.Run(() =>
        {
            var vectors = snapshot.Values.ToDictionary(p => p.Track.RatingKey, p => p.Vector, StringComparer.Ordinal);
            return MelodayText.Dedupe(snapshot.Values.Select(p => p.Track).Where(disliked.Eligible))
                .Select(t => new PlaylistCandidate<Track>(t, t.RatingKey, t.ArtistTitle ?? t.DisplayArtist, vectors[t.RatingKey]))
                .ToList();
        }).ConfigureAwait(false);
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
        if (edition.Tracks.Count == 0)
        {
            Status = _analysis.Learning
                ? "The Meloday Engine hasn't found enough songs for any moment yet. It keeps learning in the background."
                : "The Meloday Engine hasn't found enough songs for any moment yet, and learning is turned off under Settings > Audio Analysis.";
            return null;
        }
        return edition;
    }

    private async Task AddGenresAsync(PlexServerClient client, Edition edition, Func<Track, bool> eligible, DateTimeOffset now)
    {
        if (GenreEssentials.Catalogue.Count == 0 || _session.Section is not { } section) return;
        try
        {
            var tags = await client.GetTagsAsync(section.Key, TagKind.Genre, PlexTypes.Track).ConfigureAwait(false);
            var matched = GenreEssentials.Match(GenreEssentials.Catalogue, tags);
            if (matched.Count == 0) return;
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
        }
        catch (Exception ex) when (ex is PlexException or HttpRequestException or TaskCanceledException)
        {
            _log.LogInformation("Genre Essentials: not made this time ({Message})", ex.Message);
        }
    }

    private async Task<string?> CoverAsync(PlaylistRecipe recipe, IReadOnlyList<string> keys, HashSet<string> shown)
    {
        if (GenreEssentials.CoverOf(recipe.Id) is { } genre) return await GenreCoverArt.RenderAsync(genre, _log).ConfigureAwait(false);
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
        if (edition is null)
        {
            if (playlists.Count == 0) return;
            _playlists = playlists;
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }
        var recipes = MadePlaylists.Recipes.Concat(edition.Tracks.Keys.Select(GenreEssentials.RecipeOf).OfType<PlaylistRecipe>());
        foreach (var recipe in recipes)
        {
            if (!edition.Tracks.TryGetValue(recipe.Id, out var keys) || keys.Count == 0) continue;
            var cover = await CoverAsync(recipe, keys, shown).ConfigureAwait(false);
            playlists.Add(Describe(recipe, keys.Count, cover, edition.BuiltAt));
        }
        _playlists = playlists;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static Playlist Describe(PlaylistRecipe recipe, int count, string? cover, DateTimeOffset builtAt) => new()
    {
        RatingKey = MadePlaylists.KeyFor(recipe),
        Title = recipe.Title,
        Summary = recipe.Shelf == PlaylistShelf.Genre
            ? $"{recipe.Description} Most popular first, two songs per artist at most. New every Monday."
            : $"{recipe.Description} Made by Meloday from how your music sounds and what you love. New every Monday.",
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
        lock (_state) kept = [.. _state.KeepOnPlex];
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
        await _syncing.WaitAsync().ConfigureAwait(false);
        try
        {
            var playlist = _playlists.FirstOrDefault(p => p.RatingKey == MadePlaylists.KeyFor(recipe));
            if (playlist is null) return;
            var tracks = await TracksAsync(playlist).ConfigureAwait(false);
            if (tracks.Count == 0) return;
            var plexKey = Scope + "|" + recipe.Id;
            string? saved;
            lock (_state) _state.PlexKeys.TryGetValue(plexKey, out saved);
            var key = await PlexPlaylistSync.SyncAsync(client, saved, recipe.Title, playlist.Summary ?? recipe.Description, tracks,
                playlist.Thumb ?? await CoverAsync(recipe, tracks.Select(t => t.RatingKey).ToList(), []).ConfigureAwait(false)).ConfigureAwait(false);
            if (key is not null && key != saved)
            {
                lock (_state) _state.PlexKeys[plexKey] = key;
                Save();
            }
        }
        catch (Exception ex) when (ex is PlexException or IOException or HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning(ex, "Made by Meloday: {Playlist} couldn't be updated on Plex", recipe.Title);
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
            return new State();
        }
    }

    private void Save()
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
