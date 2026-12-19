using System.Text;
using System.Xml.Linq;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Playlists;

namespace MelodayMusic.Core.Tests;

public class PlaylistImportWorkflowTests
{
    [Theory]
    [InlineData(".m3u8")]
    [InlineData(".csv")]
    [InlineData(".txt")]
    [InlineData(".xspf")]
    [InlineData(".tsv")]
    public void Large_import_previews_keep_matched_order_accents_missing_songs_and_duplicate_policy(string extension)
    {
        var library = Enumerable.Range(1, 1200).Select(i => new Track
        {
            RatingKey = i.ToString(), Title = $"Déjà Vu {i}", ArtistTitle = "Beyoncé", AlbumTitle = "Album", DurationMs = 180000
        }).ToList();
        var source = library.AsEnumerable().Reverse().Concat([library[3], new Track { Title = "Missing Song", ArtistTitle = "Missing Artist" }]).ToList();
        var content = extension switch
        {
            ".m3u8" => PlaylistFile.ToM3u("Import", source),
            ".csv" => PlaylistFile.ToCsv(source),
            ".txt" => PlaylistFile.ToText("Import", source),
            ".tsv" => "Title\tArtist\tAlbum\n" + string.Join('\n', source.Select(t => $"{t.Title}\t{t.DisplayArtist}\tAlbum")),
            _ => new XDocument(new XElement("playlist", new XElement("title", "Import"), new XElement("trackList",
                source.Select(t => new XElement("track", new XElement("title", t.Title), new XElement("creator", t.DisplayArtist), new XElement("duration", t.DurationMs)))))).ToString()
        };
        var parsed = PlaylistFile.Read("Import" + extension, Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(content)).ToArray());
        var preview = new LibraryMatcher(library).Match(parsed.Songs);
        Assert.Equal(library.AsEnumerable().Reverse().Select(t => t.RatingKey), preview.Found.Select(t => t.RatingKey));
        Assert.Equal("Missing Song", Assert.Single(preview.Missing).Title);
        Assert.Equal(1200, preview.Found.Count);
    }
}
