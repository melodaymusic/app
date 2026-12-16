using System.Text;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Playlists;

namespace MelodayMusic.Core.Tests;

public class PlaylistSharingTests
{
    private static Track T(string key, string title, string artist, string? album = null, int seconds = 200, string? performer = null, string? guid = null, string? path = null) => new()
    {
        RatingKey = key, Title = title, ArtistTitle = artist, TrackArtist = performer, AlbumTitle = album, DurationMs = seconds * 1000L, Guid = guid,
        Media = path is null ? null : new AudioMediaInfo { FilePath = path },
    };

    private static string? Key(LibraryMatcher matcher, string title, string? artist, string? album = null, int? seconds = null, string? guid = null) =>
        matcher.Find(new PlaylistEntry(title, artist, album, seconds is { } s ? TimeSpan.FromSeconds(s) : null, guid))?.RatingKey;

    [Fact]
    public void A_shared_playlist_reads_back_as_it_was_written()
    {
        Track[] songs =
        [
            T("1", "Dashes - All - Over", "Simon - Garfunkel", "Best Of", 181, guid: "plex://track/abc"),
            T("2", "Déjà Vu", "Various Artists", "Hits, Vol. 2", 215, performer: "Beyoncé & JAY-Z"),
        ];
        var read = PlaylistFile.Read("file.m3u8", Encoding.UTF8.GetBytes(PlaylistFile.ToM3u("Road Trip", songs)));
        Assert.Equal("Road Trip", read.Name);
        Assert.Equal([
            new PlaylistEntry("Dashes - All - Over", "Simon - Garfunkel", "Best Of", TimeSpan.FromSeconds(181), "plex://track/abc"),
            new PlaylistEntry("Déjà Vu", "Beyoncé & JAY-Z", "Hits, Vol. 2", TimeSpan.FromSeconds(215)),
        ], read.Songs);
    }

    [Fact]
    public void A_shared_file_never_says_where_the_music_is_kept()
    {
        var text = PlaylistFile.ToM3u("Mine", [T("1", "AC/DC: Live?", "AC/DC", "Back", path: @"\\nas\private\alex\music\AC-DC\01.flac")]);
        Assert.DoesNotContain("nas", text);
        Assert.DoesNotContain("alex", text);
        Assert.Contains("\nAC_DC/Back/AC_DC_ Live_.flac\n", text);
    }

    [Fact]
    public void Spreadsheets_and_lists_read_back_too()
    {
        Track[] songs = [T("1", "Say \"Hi\", Bye", "A, B & C", "Album", 61), T("2", "Second", "Someone", seconds: 130)];
        var sheet = PlaylistFile.Read("My List.csv", Encoding.UTF8.GetBytes(PlaylistFile.ToCsv(songs)));
        Assert.Equal("My List", sheet.Name);
        Assert.Equal(new PlaylistEntry("Say \"Hi\", Bye", "A, B & C", "Album", TimeSpan.FromSeconds(61)), sheet.Songs[0]);
        Assert.Null(sheet.Songs[1].Album);

        var list = PlaylistFile.Parse(PlaylistFile.ToText("Road Trip", songs));
        Assert.Equal("Road Trip", list.Name);
        Assert.Equal([("Say \"Hi\", Bye", "A, B & C"), ("Second", "Someone")], list.Songs.Select(s => (s.Title, s.Artist!)));
    }

    [Fact]
    public void Playlists_from_other_players_are_understood()
    {
        var plain = PlaylistFile.Parse("""
            # made by hand
            C:\Music\Radiohead\OK Computer\02 - Paranoid Android.flac
            ../Björk - Jóga.mp3
            file:///music/Moby/Play/1-03%20Porcelain.mp3
            """);
        Assert.Equal([
            new PlaylistEntry("Paranoid Android", "Radiohead", "OK Computer"),
            new PlaylistEntry("Jóga", "Björk", EitherWay: true),
            new PlaylistEntry("Porcelain", "Moby", "Play"),
        ], plain.Songs);

        var old = PlaylistFile.Read("old.m3u", Encoding.Latin1.GetBytes("#EXTM3U\r\n#EXTINF:120,Sigur Rós - Sæglópur\r\na.mp3\r\n"));
        Assert.Equal(("Sæglópur", "Sigur Rós"), (old.Songs[0].Title, old.Songs[0].Artist));

        var xspf = PlaylistFile.Parse("""
            <?xml version="1.0"?><playlist version="1" xmlns="http://xspf.org/ns/0/"><title>Mix</title><trackList>
            <track><title>Song</title><creator>Band</creator><album>LP</album><duration>123000</duration></track></trackList></playlist>
            """);
        Assert.Equal("Mix", xspf.Name);
        Assert.Equal(new PlaylistEntry("Song", "Band", "LP", TimeSpan.FromSeconds(123)), Assert.Single(xspf.Songs));
    }

    [Fact]
    public void Exports_from_streaming_services_are_understood()
    {
        var spotify = PlaylistFile.Parse("\uFEFF\"Track URI\",\"Track Name\",\"Album Name\",\"Artist Name(s)\",\"Track Duration (ms)\"\n\"spotify:track:1\",\"Hello, Again\",\"LP\",\"One;Two\",\"200500\"\n");
        Assert.Equal(new PlaylistEntry("Hello, Again", "One;Two", "LP", TimeSpan.FromSeconds(200.5)), Assert.Single(spotify.Songs));

        var apple = PlaylistFile.Parse("Name\tArtist\tAlbum\tTime\nSong\tBand\tLP\t215\n");
        Assert.Equal(new PlaylistEntry("Song", "Band", "LP", TimeSpan.FromSeconds(215)), Assert.Single(apple.Songs));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>Not a playlist</body></html>")]
    [InlineData("<playlist")]
    [InlineData("#EXTM3U\n")]
    public void Files_without_songs_come_back_empty(string text) => Assert.Empty(PlaylistFile.Parse(text).Songs);

    [Fact]
    public void Plexs_own_id_settles_it()
    {
        var matcher = new LibraryMatcher([T("1", "Song", "Band", guid: "plex://track/a"), T("2", "Renamed Here", "Band", guid: "plex://track/b")]);
        Assert.Equal("2", Key(matcher, "Song", "Band", guid: "plex://track/b"));
        Assert.Equal("1", Key(matcher, "Song", "Band", guid: "plex://track/unknown"));

        matcher = new LibraryMatcher([T("single", "Song", "Band", "Song", guid: "plex://track/a"), T("album", "Song", "Band", "Debut", guid: "plex://track/a")]);
        Assert.Equal("album", Key(matcher, "Song", "Band", "Debut", guid: "plex://track/a"));
    }

    [Theory]
    [InlineData("DEJA VU", "Beyonce")]
    [InlineData("Déjà Vu (feat. JAY-Z)", "Beyoncé")]
    [InlineData("Deja Vu - 2019 Remaster", "Beyoncé, JAY-Z")]
    [InlineData("Deja Vu feat. Jay-Z", "JAY-Z & Beyoncé")]
    [InlineData("Déjà Vu [Explicit]", "The Beyoncé")]
    public void Spelling_credits_and_remasters_dont_get_in_the_way(string title, string artist) =>
        Assert.Equal("1", Key(new LibraryMatcher([T("1", "Déjà Vu", "Beyoncé")]), title, artist));

    [Fact]
    public void Another_version_or_another_artist_is_not_a_match()
    {
        var matcher = new LibraryMatcher([T("live", "Creep (Live)", "Radiohead"), T("tlc", "Creep", "TLC"), T("mix", "Halo (Gaudino Remix)", "Beyoncé")]);
        Assert.Null(Key(matcher, "Creep", "Radiohead"));
        Assert.Equal("live", Key(matcher, "Creep - Live at Glastonbury", "Radiohead"));
        Assert.Null(Key(matcher, "Halo", "Beyoncé"));
        Assert.Null(Key(matcher, "Halo (Dave Audé Remix)", "Beyoncé"));
        Assert.Equal("mix", Key(matcher, "Halo - Gaudino Remix", "Beyoncé"));
    }

    [Fact]
    public void The_same_album_and_length_pick_between_copies()
    {
        var matcher = new LibraryMatcher([T("hits", "Song", "Band", "Greatest Hits", 240), T("album", "Song", "Band", "Debut (Deluxe)", 200)]);
        Assert.Equal("album", Key(matcher, "Song", "Band", "Debut"));
        Assert.Equal("hits", Key(matcher, "Song", "Band", "Greatest Hits"));
        Assert.Equal("album", Key(matcher, "Song", "Band", seconds: 201));
    }

    [Fact]
    public void A_missing_subtitle_matches_when_the_length_agrees()
    {
        var matcher = new LibraryMatcher([T("1", "(I Can't Get No) Satisfaction", "The Rolling Stones", seconds: 223)]);
        Assert.Equal("1", Key(matcher, "Satisfaction", "Rolling Stones", seconds: 224));
        Assert.Null(Key(matcher, "Satisfaction", "Rolling Stones"));
    }

    [Fact]
    public void Lists_written_title_first_still_match()
    {
        var matcher = new LibraryMatcher([T("1", "Creep", "Radiohead"), T("2", "Intro", "A"), T("3", "Intro", "B")]);
        Assert.Equal("1", matcher.Find(PlaylistFile.Parse("Creep - Radiohead").Songs[0])?.RatingKey);
        Assert.Equal("1", matcher.Find(PlaylistFile.Parse("\"Creep\" by Radiohead").Songs[0])?.RatingKey);
        Assert.Equal("1", Key(matcher, "Creep", null));
        Assert.Null(Key(matcher, "Intro", null));
    }

    [Fact]
    public void A_playlist_keeps_its_order_and_lists_whats_missing()
    {
        var matcher = new LibraryMatcher([T("1", "One", "A"), T("2", "Two", "B")]);
        var match = matcher.Match([new("Two", "B"), new("Three", "C"), new("One", "A"), new("Two (Remastered)", "B")]);
        Assert.Equal(["2", "1"], match.Found.Select(t => t.RatingKey));
        Assert.Equal("Three", Assert.Single(match.Missing).Title);
    }

    [Fact]
    public void Titles_in_other_alphabets_match()
    {
        var matcher = new LibraryMatcher([T("1", "夜に駆ける", "YOASOBI"), T("2", "???", "Band"), T("3", "!", "Band")]);
        Assert.Equal("1", Key(matcher, "夜に駆ける", "YOASOBI"));
        Assert.Equal("3", Key(matcher, "!", "Band"));
    }
}
