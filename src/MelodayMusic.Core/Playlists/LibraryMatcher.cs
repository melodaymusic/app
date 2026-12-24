using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MelodayMusic.Core.Meloday;
using MelodayMusic.Core.Models;

namespace MelodayMusic.Core.Playlists;

public sealed record PlaylistMatch(IReadOnlyList<Track> Found, IReadOnlyList<PlaylistEntry> Missing);

/// <summary>
/// Finds a shared playlist's songs in this library. Plex's own id settles it when both sides have one. Otherwise title and
/// artist have to agree, however they're punctuated, and a remix or live take only matches another of the same kind.
/// </summary>
public sealed partial class LibraryMatcher
{
    private static readonly TimeSpan SameLength = TimeSpan.FromSeconds(3);

    private readonly ILookup<string, Song> _byGuid, _byTitle, _byMain;

    /// <param name="Key">The title without credits or version notes.</param>
    /// <param name="Main">The part of the title before any brackets.</param>
    /// <param name="Kinds">What sets this recording apart, such as "live" or "remix".</param>
    private readonly record struct Name(string Key, string Main, string Version, IReadOnlyList<string> Kinds);

    private sealed record Song(Track Track, Name Name, HashSet<string> Artists);

    [GeneratedRegex(@"\(([^()]*)\)|\[([^\[\]]*)\]|\s[-–—]\s(.+)$")]
    private static partial Regex Asides();

    [GeneratedRegex(@"^(?:feat|ft|featuring|with|from|prod|duet)\b|\bre-?master|\b(?:album|single|original|explicit|clean|deluxe|lp|stereo|mono) (?:version|edition|mix)\b|^(?:mono|stereo|explicit|clean|radio edit|single edit|edit|bonus track|deluxe)$", RegexOptions.IgnoreCase)]
    private static partial Regex Ignorable();

    [GeneratedRegex(@"\b(remix|live|acoustic|instrumental|demo|karaoke|cover|sped up|slowed|nightcore|dub|rework|bootleg|mix|unplugged|a cappella|acapella)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Kind();

    [GeneratedRegex(@"\s(?:feat\.?|ft\.?|featuring)\s.*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingGuest();

    [GeneratedRegex(@"\s*[,;/&+]\s*|\s+(?:feat\.?|ft\.?|featuring|with|and|x|vs\.?)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex ArtistBreak();

    public LibraryMatcher(IEnumerable<Track> library)
    {
        var songs = library.Select(t => new Song(t, Read(t.Title), [.. Names(t.TrackArtist), .. Names(t.ArtistTitle)])).ToList();
        _byGuid = songs.Where(s => s.Track.Guid is not null).ToLookup(s => s.Track.Guid!, StringComparer.Ordinal);
        _byTitle = songs.ToLookup(s => s.Name.Key, StringComparer.Ordinal);
        _byMain = songs.ToLookup(s => s.Name.Main, StringComparer.Ordinal);
    }

    public PlaylistMatch Match(IEnumerable<PlaylistEntry> entries)
    {
        var found = new List<Track>();
        var missing = new List<PlaylistEntry>();
        foreach (var entry in entries)
        {
            if (Find(entry) is { } track) found.Add(track);
            else missing.Add(entry);
        }
        return new PlaylistMatch(found.DistinctBy(t => t.RatingKey).ToList(), missing);
    }

    public Track? Find(PlaylistEntry entry)
    {
        // A song on both a single and its album has the same id, so the copies still compete.
        if (entry.Guid is { } guid && _byGuid[guid].MaxBy(s => Score(s, Read(entry.Title), entry)) is { } exact) return exact.Track;
        return ByName(entry) ?? (entry is { EitherWay: true, Artist: { } artist } ? ByName(entry with { Title = artist, Artist = entry.Title }) : null);
    }

    private Track? ByName(PlaylistEntry entry)
    {
        var name = Read(entry.Title);
        if (name.Key.Length == 0) return null;
        var artists = Names(entry.Artist).ToHashSet(StringComparer.Ordinal);
        var songs = _byTitle[name.Key].Where(s => SameRecording(s, name, entry) && SameArtist(s, artists, entry)).ToList();
        // Brackets can hold a subtitle one side leaves out. The same length says it's still the same song.
        if (songs.Count == 0)
            songs = _byMain[name.Main].Where(s => Near(s, entry) && SameRecording(s, name, entry) && SameArtist(s, artists, entry)).ToList();
        if (songs.Count == 0) return null;
        // Without an artist to go by, a title several artists share says nothing.
        if (artists.Count == 0 && songs.Select(s => Fold(s.Track.ArtistTitle)).Distinct().Count() > 1) return null;
        // Different live takes are different recordings, even when the artist and base title agree.
        // A bare "Live" can match a sole take, but cannot choose a venue on the listener's behalf.
        if (name.Kinds.Contains("live"))
        {
            var exact = songs.Where(s => s.Name.Version == name.Version).ToList();
            if (exact.Count > 0) songs = exact;
            else if (songs.Select(s => s.Name.Version).Distinct().Count() > 1) return null;
        }
        return songs.MaxBy(s => Score(s, name, entry))!.Track;
    }

    private static bool SameRecording(Song song, Name name, PlaylistEntry entry) =>
        song.Name.Kinds.SequenceEqual(name.Kinds)
        && (!name.Kinds.Contains("live") || song.Name.Version == name.Version || song.Name.Version == "live" || name.Version == "live")
        && (!name.Kinds.Contains("remix") || song.Name.Version == name.Version || Near(song, entry));

    private static bool SameArtist(Song song, HashSet<string> artists, PlaylistEntry entry) =>
        artists.Count == 0 || song.Artists.Overlaps(artists) || (song.Artists.Contains("variousartists") && Near(song, entry));

    private static bool Near(Song song, PlaylistEntry entry) =>
        entry.Length is { } length && (song.Track.Duration - length).Duration() <= SameLength;

    private static double Score(Song song, Name name, PlaylistEntry entry)
    {
        // Which copy the library would rather play only decides between copies that fit equally well.
        var score = MelodayText.Score(song.Track) / 10_000;
        if (Fold(song.Track.Title) == Fold(entry.Title)) score += 4;
        if (song.Name.Version == name.Version) score += 1;
        if (entry.Album is { } album && Fold(song.Track.AlbumTitle) is { Length: > 0 } own && Fold(album) is { Length: > 0 } theirs)
            score += own == theirs ? 3 : own.StartsWith(theirs, StringComparison.Ordinal) || theirs.StartsWith(own, StringComparison.Ordinal) ? 2 : 0;
        if (entry.Length is { } length)
            score += (song.Track.Duration - length).Duration().TotalSeconds switch { <= 3 => 3, <= 10 => 1, > 30 => -2, _ => 0 };
        return score;
    }

    private static Name Read(string title)
    {
        title = TrailingGuest().Replace(title, "");
        var kinds = new SortedSet<string>(StringComparer.Ordinal);
        var version = new StringBuilder();
        var key = Asides().Replace(title, match =>
        {
            var aside = match.Groups.Values.Skip(1).First(g => g.Success).Value.Trim();
            if (Ignorable().IsMatch(aside)) return " ";
            var found = Kind().Matches(aside);
            if (found.Count == 0) return $" {aside} ";
            foreach (Match kind in found) kinds.Add(kind.Value.ToLowerInvariant() is "mix" ? "remix" : kind.Value.ToLowerInvariant());
            version.Append(Fold(aside));
            return " ";
        });
        var main = Fold(Asides().Replace(title, " "));
        var whole = Fold(key) is { Length: > 0 } folded ? folded : Fold(title);
        return new Name(whole, main.Length > 0 ? main : whole, version.ToString(), kinds.ToList());
    }

    /// <summary>Every name a credit could be filed under: the whole of it, then each artist in it.</summary>
    private static IEnumerable<string> Names(string? credit) =>
        string.IsNullOrWhiteSpace(credit) ? [] : ArtistBreak().Split(credit).Prepend(credit).Select(FoldArtist).Where(n => n.Length > 0);

    private static string FoldArtist(string name) =>
        Fold(name.Trim().StartsWith("the ", StringComparison.OrdinalIgnoreCase) ? name.Trim()[4..] : name);

    /// <summary>Letters and digits only, without accents, so "Beyoncé" and "BEYONCE" agree.</summary>
    private static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var folded = new StringBuilder(text.Length);
        foreach (var c in text.Replace("&", " and ").Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) folded.Append(char.ToLower(c, CultureInfo.InvariantCulture));
        return folded.Length > 0 ? folded.ToString() : text.Trim();
    }
}
