using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MelodayMusic.Core.Models;

namespace MelodayMusic.Core.Playlists;

/// <param name="Guid">Plex's own id for the song. It's the same on every server, so it finds the exact song in someone else's library.</param>
/// <param name="EitherWay">The line didn't say which half was the artist, so the matcher may try it the other way round.</param>
public sealed record PlaylistEntry(string Title, string? Artist, string? Album = null, TimeSpan? Length = null, string? Guid = null, bool EitherWay = false);

public sealed record SharedPlaylist(string? Name, IReadOnlyList<PlaylistEntry> Songs);

/// <summary>Writes a playlist to share and reads the kinds people pass around: M3U, XSPF, spreadsheets and plain lists.</summary>
public static partial class PlaylistFile
{
    public static IReadOnlyList<string> Extensions { get; } = [".m3u8", ".m3u", ".xspf", ".csv", ".tsv", ".txt"];

    private const string GuidTag = "#MELODAY-SONG:";

    private static readonly HashSet<string> AudioTypes = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".flac", ".m4a", ".aac", ".ogg", ".opus", ".wav", ".wma", ".aiff", ".aif", ".alac", ".ape", ".wv", ".dsf", ".mp4" };

    [GeneratedRegex(@"^(?:\d{1,2}-\d{1,3}|\d{1,3})\s*[-._]\s*(?=\D)|^(?:\d{1,2}-\d{2,3}|0\d)\s+")]
    private static partial Regex TrackNumber();

    [GeneratedRegex(@"^\s*(?:\d+[.)]\s+|[-•*]\s+)")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"\s+[-–—]\s+|\t+")]
    private static partial Regex Dash();

    /// <summary>
    /// An extended M3U. Real file paths would give away folders on the listener's server and mean nothing on another one,
    /// so each song gets a plain Artist/Album/Song path instead.
    /// </summary>
    public static string ToM3u(string name, IEnumerable<Track> tracks)
    {
        var text = new StringBuilder("#EXTM3U\n").Append("#PLAYLIST:").Append(Line(name)).Append('\n');
        foreach (var t in tracks)
        {
            var artist = Line(t.DisplayArtist);
            text.Append(CultureInfo.InvariantCulture, $"#EXTINF:{Math.Round(t.Duration.TotalSeconds)},{artist} - {Line(t.Title)}\n");
            text.Append("#EXTART:").Append(artist).Append('\n');
            if (!string.IsNullOrWhiteSpace(t.AlbumTitle)) text.Append("#EXTALB:").Append(Line(t.AlbumTitle)).Append('\n');
            if (t.Guid is not null) text.Append(GuidTag).Append(t.Guid).Append('\n');
            var number = t.TrackNumber is > 0 and var n ? $"{n:00} - " : "";
            var type = Path.GetExtension(t.Media?.FilePath) is { Length: > 1 } extension ? extension : ".mp3";
            text.Append($"{FileName(t.ArtistTitle ?? artist)}/{FileName(t.AlbumTitle ?? "Unknown Album")}/{number}{FileName(t.Title)}{type}\n");
        }
        return text.ToString();
    }

    /// <summary>A spreadsheet with the column names playlist converters such as Soundiiz and TuneMyMusic look for.</summary>
    public static string ToCsv(IEnumerable<Track> tracks)
    {
        static string Cell(string? value) =>
            value is null ? "" : value.AsSpan().IndexOfAny("\",\r\n") >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
        var text = new StringBuilder("Title,Artist,Album,Duration\r\n");
        foreach (var t in tracks)
            text.Append($"{Cell(t.Title)},{Cell(t.DisplayArtist)},{Cell(t.AlbumTitle)},{(int)t.Duration.TotalMinutes}:{t.Duration.Seconds:00}\r\n");
        return text.ToString();
    }

    public static string ToText(string name, IEnumerable<Track> tracks) =>
        $"{Line(name)}\n\n{string.Join('\n', tracks.Select((t, i) => $"{i + 1}. {Line(t.DisplayArtist)} - {Line(t.Title)}"))}\n";

    /// <summary>A name that's safe to use for a file or folder.</summary>
    public static string FileName(string name)
    {
        var safe = string.Concat(Line(name).Select(c => "<>:\"/\\|?*".Contains(c) || char.IsControl(c) ? '_' : c)).Trim(' ', '.');
        return safe.Length == 0 ? "_" : safe;
    }

    private static string Line(string text) => text.ReplaceLineEndings(" ").Trim();

    public static SharedPlaylist Read(string fileName, byte[] content)
    {
        var playlist = Parse(Decode(content));
        return playlist.Name is null ? playlist with { Name = Path.GetFileNameWithoutExtension(fileName) } : playlist;
    }

    // Older players write .m3u files in the system's own code page instead of UTF-8.
    private static string Decode(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content), new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
        try { return reader.ReadToEnd(); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(content); }
    }

    /// <summary>Reads a playlist by what's in it rather than by its file type, so a pasted one works the same.</summary>
    public static SharedPlaylist Parse(string text)
    {
        text = text.TrimStart('﻿');
        if (text.AsSpan().TrimStart().StartsWith("<")) return ParseXspf(text.TrimStart());
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        if (lines.Any(l => l.StartsWith("#EXT", StringComparison.OrdinalIgnoreCase)) || ArePaths(lines)) return ParseM3u(lines);
        return ParseTable(text) ?? ParseList(lines);
    }

    private static bool ArePaths(string[] lines)
    {
        var songs = lines.Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        return songs.Count > 0 && songs.All(l => AudioTypes.Contains(Path.GetExtension(l)));
    }

    private static SharedPlaylist ParseM3u(string[] lines)
    {
        string? name = null, info = null, artist = null, album = null, guid = null;
        TimeSpan? length = null;
        var songs = new List<PlaylistEntry>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (After(line, "#PLAYLIST:") is { } title) name = title;
            else if (After(line, "#EXTART:") is { } by) artist = by;
            else if (After(line, "#EXTALB:") is { } from) album = from;
            else if (After(line, GuidTag) is { } id) guid = id;
            else if (After(line, "#EXTINF:") is { } detail)
            {
                var comma = detail.IndexOf(',');
                info = comma < 0 ? null : detail[(comma + 1)..].Trim();
                var digits = string.Concat(detail.TakeWhile(char.IsAsciiDigit));
                length = int.TryParse(digits, CultureInfo.InvariantCulture, out var seconds) && seconds > 0 ? TimeSpan.FromSeconds(seconds) : null;
            }
            else if (!line.StartsWith('#'))
            {
                var entry = info is { Length: > 0 } ? FromInfo(info, artist) : FromPath(line);
                if (entry is not null) songs.Add(entry with { Album = album ?? entry.Album, Length = length, Guid = guid });
                info = artist = album = guid = null;
                length = null;
            }
        }
        return new SharedPlaylist(name, songs);
    }

    private static string? After(string line, string tag) =>
        line.StartsWith(tag, StringComparison.OrdinalIgnoreCase) && line[tag.Length..].Trim() is { Length: > 0 } value ? value : null;

    private static PlaylistEntry? FromInfo(string info, string? artist) =>
        artist is not null && After(info, artist + " - ") is { } title ? new(title, artist) : FromLine(info);

    private static PlaylistEntry? FromPath(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile) path = uri.LocalPath;
        else if (path.Contains('%') && !path.Contains(' ')) path = Uri.UnescapeDataString(path);
        var parts = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var file = TrackNumber().Replace(Path.GetFileNameWithoutExtension(parts[^1]), "").Trim();
        if (file.Length == 0) return null;
        var names = file.Split(" - ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 2) return new(names[1], names[0], EitherWay: true);
        if (names.Length > 2) return new(names[^1], names[0], names[1]);
        return parts.Length >= 3 ? new(file, parts[^3], parts[^2]) : new(file, null);
    }

    private static PlaylistEntry? FromLine(string line)
    {
        line = line.Trim();
        if (line.Length == 0 || line.Contains("://")) return null;
        var halves = Dash().Split(line, 2);
        if (halves.Length == 2 && halves[0].Trim().Length > 0 && halves[1].Trim().Length > 0)
            return new(halves[1].Trim(), halves[0].Trim(), EitherWay: true);
        var by = line.LastIndexOf(" by ", StringComparison.OrdinalIgnoreCase);
        return by > 0 ? new(line[..by].Trim().Trim('"', '“', '”'), line[(by + 4)..].Trim()) : new(line, null);
    }

    // A name on a line of its own, followed by a gap, is the playlist's title, as ToText writes it.
    private static SharedPlaylist ParseList(string[] lines)
    {
        string? name = null;
        if (lines.Length > 2 && lines[1].Trim().Length == 0 && !ListMarker().IsMatch(lines[0]) && FromLine(lines[0]) is { Artist: null } title)
        {
            name = title.Title;
            lines = lines[2..];
        }
        return new SharedPlaylist(name, lines.Select(l => FromLine(ListMarker().Replace(l, ""))).OfType<PlaylistEntry>().ToList());
    }

    private static SharedPlaylist ParseXspf(string text)
    {
        static string? Value(XElement parent, string name) =>
            parent.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() is { Length: > 0 } value ? value : null;
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            if (XDocument.Load(reader).Root is not { Name.LocalName: "playlist" } root) return new SharedPlaylist(null, []);
            var songs = new List<PlaylistEntry>();
            foreach (var track in root.Descendants().Where(e => e.Name.LocalName == "track"))
            {
                var entry = Value(track, "title") is { } title ? new PlaylistEntry(title, Value(track, "creator"), Value(track, "album"))
                    : Value(track, "location") is { } path ? FromPath(path) : null;
                if (entry is null) continue;
                songs.Add(entry with { Length = long.TryParse(Value(track, "duration"), CultureInfo.InvariantCulture, out var ms) && ms > 0 ? TimeSpan.FromMilliseconds(ms) : null });
            }
            return new SharedPlaylist(Value(root, "title"), songs);
        }
        catch (XmlException) { return new SharedPlaylist(null, []); }
    }

    private static readonly string[] TitleColumns = ["title", "trackname", "tracktitle", "track", "songname", "songtitle", "song", "name"];
    private static readonly string[] ArtistColumns = ["artist", "artistname", "artistnames", "artists", "trackartist", "creator"];
    private static readonly string[] AlbumColumns = ["album", "albumname", "albumtitle"];
    private static readonly string[] LengthColumns = ["durationms", "trackdurationms", "duration", "length", "time"];

    /// <summary>Reads a spreadsheet by its column names, which covers Exportify, Soundiiz, TuneMyMusic and Apple Music's exported playlists.</summary>
    private static SharedPlaylist? ParseTable(string text)
    {
        var end = text.AsSpan().IndexOfAny('\r', '\n');
        var header = end < 0 ? text : text[..end];
        var separator = ",;\t".MaxBy(c => header.Count(h => h == c));
        if (!header.Contains(separator)) return null;

        var rows = Rows(text, separator);
        var columns = rows[0].Select(c => string.Concat(c.Where(char.IsLetter)).ToLowerInvariant()).ToList();
        int Find(string[] names) => names.Select(n => columns.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        var (title, artist, album, length) = (Find(TitleColumns), Find(ArtistColumns), Find(AlbumColumns), Find(LengthColumns));
        if (title < 0 || artist < 0) return null;

        var songs = new List<PlaylistEntry>();
        foreach (var row in rows.Skip(1))
        {
            string? Cell(int i) => i >= 0 && i < row.Count && row[i].Trim() is { Length: > 0 } value ? value : null;
            if (Cell(title) is { } name)
                songs.Add(new PlaylistEntry(name, Cell(artist), Cell(album), ReadLength(Cell(length), milliseconds: length >= 0 && columns[length].EndsWith("ms"))));
        }
        return new SharedPlaylist(null, songs);
    }

    private static TimeSpan? ReadLength(string? text, bool milliseconds)
    {
        if (text is null) return null;
        var seconds = 0d;
        foreach (var part in text.Split(':'))
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return null;
            seconds = seconds * 60 + value;
        }
        if (milliseconds) seconds /= 1000;
        return seconds is > 0 and < 86_400 ? TimeSpan.FromSeconds(seconds) : null;
    }

    private static List<List<string>> Rows(string text, char separator)
    {
        List<List<string>> rows = [];
        List<string> row = [];
        var cell = new StringBuilder();
        var quoted = false;
        void EndCell()
        {
            row.Add(cell.ToString());
            cell.Clear();
        }
        void EndRow()
        {
            EndCell();
            if (rows.Count == 0 || row.Any(c => c.Length > 0)) rows.Add(row);
            row = [];
        }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == separator) EndCell();
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                EndRow();
            }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }
}
