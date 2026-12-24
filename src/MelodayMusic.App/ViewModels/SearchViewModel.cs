using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Search;
using MelodayMusic.Core.Services;
using MelodayMusic.Services;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.ViewModels;

public sealed partial class SearchViewModel : ViewModelBase
{
    private CancellationTokenSource? _cts;
    private int _searchVersion;
    private readonly MelodayEngine _engine;
    private readonly StationService _stations;
    private readonly MixService _mixes;
    private readonly MadePlaylistService _made;

    public SearchViewModel(PlexSession session, MelodayEngine engine, StationService stations, MixService mixes, MadePlaylistService made,
        ILogger<SearchViewModel> log) : base(session, log)
    { _engine = engine; _stations = stations; _mixes = mixes; _made = made; }

    public ObservableCollection<Artist> Artists { get; } = [];
    public ObservableCollection<Album> Albums { get; } = [];
    public ObservableCollection<Track> Tracks { get; } = [];
    public ObservableCollection<Playlist> Playlists { get; } = [];
    public ObservableCollection<MusicCollection> Collections { get; } = [];
    public ObservableCollection<TagItem> Tags { get; } = [];
    public ObservableCollection<Station> Stations { get; } = [];
    public ObservableCollection<MediaItem> Mixes { get; } = [];
    public ObservableCollection<Track> SoundsLike { get; } = [];
    public ObservableCollection<RelatedSound> RelatedSounds { get; } = [];

    private const int PlaylistLength = 50;
    private const int RelatedCount = 2;
    private Core.Audio.SoundQuery? _sound;

    [ObservableProperty] public partial string Query { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasResults { get; private set; }
    [ObservableProperty] public partial bool ShowPrompt { get; private set; } = true;
    [ObservableProperty] public partial MediaItem? TopResult { get; private set; }
    [ObservableProperty] public partial string SoundsLikeTitle { get; private set; } = string.Empty;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private async Task CreateSoundPlaylistAsync()
    {
        if (_sound is not { IsEmpty: false } sound) return;
        var (_, tracks) = await _engine.SearchAsync(sound.Text, PlaylistLength);
        if (tracks.Count > 0) await Views.PlaylistDialogs.NewAsync(new Core.Meloday.SongSet().AddNew(tracks), SoundsLikeTitle);
    }

    public void SearchSound(string label) => Query = label;

    partial void OnQueryChanged(string value)
    {
        ++_searchVersion;
        _ = SearchDebouncedAsync(value);
    }

    private async Task SearchDebouncedAsync(string query)
    {
        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        query = query.Trim();
        ErrorMessage = null;
        IsEmpty = false;
        if (query.Length == 0)
        {
            Clear();
            ShowPrompt = true;
            IsEmpty = false;
            return;
        }
        try
        {
            await Task.Delay(280, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await SearchAsync(query, cts.Token);
    }

    public async Task SearchAsync(string query, CancellationToken ct = default)
    {
        var version = ++_searchVersion;
        ShowPrompt = false;
        await RunAsync(async () =>
        {
            var heardTask = SoundsLikeAsync(query, ct);
            var stationsTask = StationResultsAsync(query, ct);
            var mixesTask = MixResultsAsync(query, ct);
            var localMixes = SearchMatch.Rank(_mixes.KnownMixes, query);
            var localPlaylists = SearchMatch.Rank(_made.Playlists, query);
            var results = await Client.SearchAsync(query, SectionKey, 12, ct);
            var (sound, heard) = await heardTask;
            var stations = await stationsTask;
            // A search ME read partly with its text side is often a name ("Radiohead"); when the library has it, it's Plex's to answer.
            if (sound is { HasPhrase: true } && (NamesSomething(query, results)
                || Core.Audio.SoundVocabulary.Names(query, stations.Select(s => s.Title).Concat(localMixes.Select(m => m.Title)).Concat(localPlaylists.Select(p => p.Title)))))
                (sound, heard) = (null, []);
            if (ct.IsCancellationRequested || version != _searchVersion) return;
            Clear();
            if (heard.Count > 0 && sound is not null)
            {
                _sound = sound;
                SoundsLikeTitle = sound.Title;
                foreach (var term in _engine.Vocabulary?.Related(sound, RelatedCount) ?? []) RelatedSounds.Add(new RelatedSound(term.Label));
            }
            foreach (var a in results.Artists) Artists.Add(a);
            foreach (var a in results.Albums) Albums.Add(a);
            foreach (var t in results.Tracks) Tracks.Add(t);
            foreach (var p in localPlaylists.Concat(_made.WithoutCopies(results.Playlists)).DistinctBy(p => p.RatingKey)) Playlists.Add(p);
            foreach (var c in results.Collections) Collections.Add(c);
            foreach (var t in results.Tags) Tags.Add(t);
            foreach (var station in stations) Stations.Add(station);
            foreach (var mix in localMixes) Mixes.Add(mix);
            foreach (var t in heard) SoundsLike.Add(t);
            TopResult = PickTopResult(query, results, stations.Concat<MediaItem>(localMixes).Concat(localPlaylists).ToList());
            HasResults = !results.IsEmpty || heard.Count > 0 || Stations.Count > 0 || Mixes.Count > 0 || Playlists.Count > 0;
            IsEmpty = !HasResults;
            if (HasResults) _ = AddMixResultsAsync(mixesTask, version, ct);
            else await AddMixResultsAsync(mixesTask, version, ct);
        }, showSpinner: true, isCurrent: () => !ct.IsCancellationRequested && version == _searchVersion);
    }

    private async Task<IReadOnlyList<MediaItem>> MixResultsAsync(string query, CancellationToken ct)
    {
        try { return SearchMatch.Rank(await _mixes.GetMixesAsync().WaitAsync(ct), query); }
        catch (OperationCanceledException) { return []; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.LogWarning(ex, "Mix search failed: {Type}", ex.GetType().Name);
            return [];
        }
    }

    private async Task AddMixResultsAsync(Task<IReadOnlyList<MediaItem>> results, int version, CancellationToken ct)
    {
        var mixes = await results;
        if (ct.IsCancellationRequested || version != _searchVersion) return;
        Mixes.Clear();
        foreach (var mix in mixes) Mixes.Add(mix);
        TopResult ??= mixes.FirstOrDefault();
        HasResults = Artists.Count + Albums.Count + Tracks.Count + Playlists.Count + Collections.Count + Tags.Count
            + Stations.Count + Mixes.Count + SoundsLike.Count > 0;
        IsEmpty = !HasResults;
    }

    private async Task<IReadOnlyList<Station>> StationResultsAsync(string query, CancellationToken ct)
    {
        try { return await _stations.SearchAsync(query, ct); }
        catch (OperationCanceledException) { return []; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.LogWarning(ex, "Radio search failed: {Type}", ex.GetType().Name);
            return [];
        }
    }

    private async Task<(Core.Audio.SoundQuery? Query, IReadOnlyList<Track> Tracks)> SoundsLikeAsync(string query, CancellationToken ct)
    {
        try
        {
            var (words, tracks) = await _engine.SearchAsync(query, 12, ct);
            return (words, new Core.Meloday.SongSet().AddNew(tracks));
        }
        catch (OperationCanceledException)
        {
            return (null, []);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Sounds Like is extra: if it fails, the rest of the search still shows.
            Log.LogWarning(ex, "Sounds Like search failed: {Type}", ex.GetType().Name);
            return (null, []);
        }
    }

    private static bool NamesSomething(string query, SearchResults r) => Core.Audio.SoundVocabulary.Names(query,
        r.Artists.Select(a => a.Title).Concat(r.Albums.Select(a => a.Title)).Concat(r.Tracks.SelectMany(t => new[] { t.Title, t.DisplayArtist }))
            .Concat(r.Playlists.Select(p => p.Title)).Concat(r.Collections.Select(c => c.Title)));

    private static MediaItem? PickTopResult(string query, SearchResults r, IReadOnlyList<MediaItem> local)
    {
        bool Exact(MediaItem m) => string.Equals(m.Title, query, StringComparison.CurrentCultureIgnoreCase);
        return (MediaItem?)r.Artists.FirstOrDefault(Exact)
               ?? (MediaItem?)r.Albums.FirstOrDefault(Exact)
               ?? (MediaItem?)r.Tracks.FirstOrDefault(Exact)
               ?? (MediaItem?)r.Playlists.FirstOrDefault(Exact)
               ?? local.FirstOrDefault(Exact)
               ?? local.OfType<Station>().FirstOrDefault(s => s.Title.EndsWith(" Radio", StringComparison.OrdinalIgnoreCase)
                   && string.Equals(s.Title[..^6], query, StringComparison.CurrentCultureIgnoreCase))
               ?? (MediaItem?)r.Artists.FirstOrDefault()
               ?? (MediaItem?)r.Albums.FirstOrDefault()
               ?? (MediaItem?)r.Tracks.FirstOrDefault()
               ?? (MediaItem?)r.Playlists.FirstOrDefault()
               ?? local.FirstOrDefault();
    }

    private void Clear()
    {
        Artists.Clear();
        Albums.Clear();
        Tracks.Clear();
        Playlists.Clear();
        Collections.Clear();
        Tags.Clear();
        Stations.Clear();
        Mixes.Clear();
        SoundsLike.Clear();
        RelatedSounds.Clear();
        _sound = null;
        SoundsLikeTitle = string.Empty;
        TopResult = null;
        HasResults = false;
    }
}

public sealed record RelatedSound(string Label)
{
    public string Text => $"Sounds like {Label}";
}
