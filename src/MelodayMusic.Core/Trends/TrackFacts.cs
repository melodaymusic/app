using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MelodayMusic.Core.Models;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Core.Trends;

[Flags]
public enum TrackFlags
{
    None = 0,
    Live = 1,
    Remix = 2,
    Acoustic = 4,
    Instrumental = 8,
}

// What the badges need to know about a song beyond the play itself, read once from Plex.
public sealed record TrackFacts(
    [property: JsonPropertyName("d")] int? Disc,
    [property: JsonPropertyName("n")] int? Number,
    [property: JsonPropertyName("y")] int? Year,
    [property: JsonPropertyName("r")] DateOnly? Released,
    [property: JsonPropertyName("c")] int? AlbumTracks,
    [property: JsonPropertyName("g")] IReadOnlyList<string> Genres,
    [property: JsonPropertyName("o")] IReadOnlyList<string> Countries,
    [property: JsonPropertyName("f")] TrackFlags Flags)
{
    private static readonly Regex LiveTitle = new(@"[\(\[][^\)\]]*\blive\b|\s-\s*live\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Album titles also name the gig ("Live at Leeds"); song titles that start "Live in..." are usually just songs.
    private static readonly Regex LiveAlbum = new(@"^live$|\blive (at|in|from)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RemixTitle = new(@"\b(re-?mix|rmx|remixed|dub mix|club mix|extended mix|radio mix|vip mix)\b|[\(\[][^\)\]]*\bmix[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AcousticTitle = new(@"\b(acoustic|unplugged)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex InstrumentalTitle = new(@"\binstrumental\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static TrackFacts From(Track track, Album? album, Artist? artist)
    {
        var flags = TrackFlags.None;
        var tags = (album?.Genres ?? []).Concat(album?.Styles ?? []).Concat(track.Genres).Concat(track.Moods).ToList();
        var subformats = album?.Subformats ?? [];
        bool Has(IEnumerable<string> list, string word) => list.Any(t => t.Contains(word, StringComparison.OrdinalIgnoreCase));
        bool Titled(Regex pattern) => pattern.IsMatch(track.Title) || (album?.Title is { } a && pattern.IsMatch(a));

        if (Titled(LiveTitle) || (album?.Title is { } albumTitle && LiveAlbum.IsMatch(albumTitle)) || Has(subformats, "live")) flags |= TrackFlags.Live;
        if (RemixTitle.IsMatch(track.Title) || Has(subformats, "remix")) flags |= TrackFlags.Remix;
        if (Titled(AcousticTitle) || Has(tags, "acoustic") || Has(tags, "unplugged")) flags |= TrackFlags.Acoustic;
        if (Titled(InstrumentalTitle) || Has(tags, "instrumental")) flags |= TrackFlags.Instrumental;

        var genres = album?.Genres is { Count: > 0 } g ? g : track.Genres.Count > 0 ? track.Genres : artist?.Genres ?? [];
        return new TrackFacts(track.DiscNumber, track.TrackNumber, album?.Year ?? track.Year,
            album?.ReleaseDate is { } released ? DateOnly.FromDateTime(released.Date) : null,
            album?.TrackCount, genres.ToList(), (artist?.Countries ?? []).ToList(), flags);
    }
}

// Song details by rating key, kept on disk. A key mapped to null is one Plex no longer has, so it isn't asked for again.
public sealed class TrackFactsStore
{
    private static readonly JsonSerializerOptions Options = new();
    private readonly string? _path;
    private readonly ILogger? _log;
    private readonly object _gate = new();
    private Dictionary<string, TrackFacts?> _facts = new(StringComparer.Ordinal);

    public TrackFactsStore(string? path = null, ILogger<TrackFactsStore>? log = null)
    {
        _path = path;
        _log = log;
        Load();
    }

    public event EventHandler? Changed;

    public int Count { get { lock (_gate) return _facts.Count; } }

    public IReadOnlyDictionary<string, TrackFacts> Snapshot()
    {
        lock (_gate)
            return _facts.Where(f => f.Value is not null).ToDictionary(f => f.Key, f => f.Value!, StringComparer.Ordinal);
    }

    public IReadOnlyList<string> Missing(IEnumerable<string> keys)
    {
        lock (_gate) return keys.Where(k => !string.IsNullOrEmpty(k) && !_facts.ContainsKey(k)).Distinct().ToList();
    }

    public void Add(IEnumerable<KeyValuePair<string, TrackFacts?>> facts, bool notify = true)
    {
        lock (_gate)
        {
            foreach (var (key, value) in facts) _facts[key] = value;
            Save();
        }
        if (notify) Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Notify() => Changed?.Invoke(this, EventArgs.Empty);

    private void Load()
    {
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            using var stream = File.OpenRead(_path);
            if (JsonSerializer.Deserialize<Dictionary<string, TrackFacts?>>(stream, Options) is { } facts)
                _facts = new Dictionary<string, TrackFacts?>(facts, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log?.LogWarning(ex, "Song details for trends unreadable; reading them again");
        }
    }

    private void Save()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, _facts, Options);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.LogWarning(ex, "Could not save song details for trends");
        }
    }
}
