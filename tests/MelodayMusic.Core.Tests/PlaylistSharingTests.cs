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

    [Fact]
    public void Songs_copied_off_a_streaming_page_are_understood()
    {
        // Deezer, with the cookie notice and page header caught in the selection.
        var deezer = PlaylistFile.Parse("""

            Advertising, Marketing, Personalised advertising and content
            Refuse
            Accept
            Top Worldwide
            Deezer Charts
            100 tracks
            TRACK
            ARTIST


            1. All I Want for Christmas Is You
            Mariah Carey
            04:01


            2. Christmas Eve / Sarajevo 12/24 (Instrumental)
            Trans-Siberian Orchestra
            03:25


            3. Santa, Can’t You Hear Me
            Kelly Clarkson, Ariana Grande
            04:02

            Live the music with Deezer
            Create a free account
            """);
        Assert.Equal([
            new PlaylistEntry("All I Want for Christmas Is You", "Mariah Carey", Length: TimeSpan.FromSeconds(241)),
            new PlaylistEntry("Christmas Eve / Sarajevo 12/24 (Instrumental)", "Trans-Siberian Orchestra", Length: TimeSpan.FromSeconds(205)),
            new PlaylistEntry("Santa, Can’t You Hear Me", "Kelly Clarkson, Ariana Grande", Length: TimeSpan.FromSeconds(242)),
        ], deezer.Songs);

        // Apple Music on the web, with its preview buttons.
        var apple = PlaylistFile.Parse("Today’s Hits\n\t\nSong\n\t\nArtist\n\tTime\n\t\nHousewife\n\t\nTate McRae\n\t\nPREVIEW\n3:28\n\t\nNicole Kidman \n\t\nADÉLA\n\t\nPREVIEW\n3:01\n\t\n1979\n\t\nThe Smashing Pumpkins\n\t\nPREVIEW\n4:25\n");
        Assert.Equal([("Housewife", "Tate McRae"), ("Nicole Kidman", "ADÉLA"), ("1979", "The Smashing Pumpkins")], apple.Songs.Select(s => (s.Title, s.Artist!)));

        // Numbered rows with an album, an explicit badge and the date each song was added.
        var numbered = PlaylistFile.Parse("""
            #
            Title
            Album
            Date added
            1
            Stop The Wedding!
            Ashe
            Stop The Wedding!
            Dec 5, 2026
            3:18
            2
            22
            E
            Taylor Swift
            Red
            3 days ago
            3:52
            3
            Clean
            Taylor Swift
            1989
            Dec 1, 2026
            4:31
            """);
        Assert.Equal([
            new PlaylistEntry("Stop The Wedding!", "Ashe", "Stop The Wedding!", TimeSpan.FromSeconds(198)),
            new PlaylistEntry("22", "Taylor Swift", "Red", TimeSpan.FromSeconds(232)),
            new PlaylistEntry("Clean", "Taylor Swift", "1989", TimeSpan.FromSeconds(271)),
        ], numbered.Songs);

        var dotted = PlaylistFile.Parse("Song One\nBand • Album\n1.2M plays\n3:00\nSong Two\nOther Band • Record\n12K plays\n1:02:03\n");
        Assert.Equal(new PlaylistEntry("Song Two", "Other Band", "Record", new TimeSpan(1, 2, 3)), dotted.Songs[1]);
    }

    [Fact]
    public void Rows_copied_out_of_a_music_app_are_understood()
    {
        var rows = PlaylistFile.Parse("1\tParanoid Android\t6:23\tRadiohead\tOK Computer\n2\tKarma Police\t4:21\tRadiohead\tOK Computer\n");
        Assert.Equal(new PlaylistEntry("Paranoid Android", "Radiohead", "OK Computer", TimeSpan.FromSeconds(383), EitherWay: true), rows.Songs[0]);
        Assert.Equal(2, rows.Songs.Count);
    }

    [Theory]
    [InlineData("https://open.spotify.com/track/4uLU6hMCjMI75M1A2tKUQC\nhttps://open.spotify.com/track/7GhIk7Il098yCjg4BQjzvb?si=1\n", "Spotify")]
    [InlineData("spotify:track:4uLU6hMCjMI75M1A2tKUQC", "Spotify")]
    [InlineData("https://music.apple.com/us/playlist/todays-hits/pl.f4d106fed2bd41149aaacabb233eb5eb", "Apple Music")]
    [InlineData("https://music.youtube.com/playlist?list=PL123", "YouTube")]
    public void Pasted_links_say_where_they_came_from(string text, string service)
    {
        var read = PlaylistFile.Parse(text);
        Assert.Empty(read.Songs);
        Assert.Equal(service, read.LinksFrom);
    }

    private const string AppleLibrary = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
          <key>Major Version</key><integer>1</integer>
          <key>Tracks</key><dict>
            <key>101</key><dict><key>Track ID</key><integer>101</integer><key>Name</key><string>Jóga</string><key>Artist</key><string>Björk</string><key>Album</key><string>Homogenic</string><key>Total Time</key><integer>305000</integer></dict>
            <key>102</key><dict><key>Track ID</key><integer>102</integer><key>Name</key><string>Hyperballad</string><key>Album Artist</key><string>Björk</string><key>Album</key><string>Post</string></dict>
            <key>103</key><dict><key>Track ID</key><integer>103</integer><key>Name</key><string>An Episode</string><key>Podcast</key><true/></dict>
          </dict>
          <key>Playlists</key><array>
            <dict><key>Name</key><string>Library</string><key>Master</key><true/><key>Playlist Items</key><array><dict><key>Track ID</key><integer>101</integer></dict></array></dict>
            <dict><key>Name</key><string>Music</string><key>Distinguished Kind</key><integer>4</integer><key>Playlist Items</key><array><dict><key>Track ID</key><integer>101</integer></dict></array></dict>
            <dict><key>Name</key><string>Iceland</string><key>Playlist Items</key><array>
              <dict><key>Track ID</key><integer>102</integer></dict><dict><key>Track ID</key><integer>103</integer></dict><dict><key>Track ID</key><integer>101</integer></dict>
            </array></dict>
            <dict><key>Name</key><string>Empty One</string></dict>
            <dict><key>Name</key><string>Night</string><key>Playlist Items</key><array><dict><key>Track ID</key><integer>101</integer></dict></array></dict>
          </array>
        </dict></plist>
        """;

    [Fact]
    public void Apple_Music_exports_are_understood()
    {
        var all = PlaylistFile.ReadAll("Library.xml", Encoding.UTF8.GetBytes(AppleLibrary));
        Assert.Equal(["Iceland", "Night"], all.Select(p => p.Name));
        Assert.Equal([
            new PlaylistEntry("Hyperballad", "Björk", "Post"),
            new PlaylistEntry("Jóga", "Björk", "Homogenic", TimeSpan.FromSeconds(305)),
        ], all[0].Songs);

        // Its text export is UTF-16, with or without the mark that says so.
        var text = "Name\tArtist\tAlbum\tTime\r\nJóga\tBjörk\tHomogenic\t305\r\n";
        foreach (var bytes in new[] { Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray(), Encoding.Unicode.GetBytes(text) })
        {
            var read = PlaylistFile.Read("Iceland.txt", bytes);
            Assert.Equal("Iceland", read.Name);
            Assert.Equal(new PlaylistEntry("Jóga", "Björk", "Homogenic", TimeSpan.FromSeconds(305)), Assert.Single(read.Songs));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>Not a playlist</body></html>")]
    [InlineData("<playlist")]
    [InlineData("#EXTM3U\n")]
    [InlineData("<plist><dict></dict></plist>")]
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
    public void Live_venues_are_not_silently_substituted_and_a_bare_live_title_cannot_choose_between_them()
    {
        var matcher = new LibraryMatcher([T("paris", "Song (Live in Paris)", "Band"), T("london", "Song (Live in London)", "Band")]);
        Assert.Equal("paris", Key(matcher, "Song - Live in Paris", "Band"));
        Assert.Null(Key(matcher, "Song (Live in Rome)", "Band"));
        Assert.Null(Key(matcher, "Song (Live)", "Band"));
    }

    [Fact]
    public void Titles_in_other_alphabets_match()
    {
        var matcher = new LibraryMatcher([T("1", "夜に駆ける", "YOASOBI"), T("2", "???", "Band"), T("3", "!", "Band")]);
        Assert.Equal("1", Key(matcher, "夜に駆ける", "YOASOBI"));
        Assert.Equal("3", Key(matcher, "!", "Band"));
    }

    [Theory]
    [InlineData("=Song", "'=Song")]
    [InlineData("+44", "'+44")]
    [InlineData("-", "'-")]
    [InlineData("@home, again", "\"'@home, again\"")]
    public void A_title_that_looks_like_a_formula_stays_text_in_a_spreadsheet(string title, string cell)
    {
        var csv = PlaylistFile.ToCsv([new Track { RatingKey = "1", Title = title, ArtistTitle = "Band" }]);
        Assert.Contains($"\n{cell},Band,", csv);
        Assert.Equal(title, Assert.Single(PlaylistFile.Parse(csv).Songs).Title);
    }

    [Theory]
    [InlineData("a", "b")]
    [InlineData("1", "x")]
    [InlineData("1", "- x")]
    [InlineData("a", "\u2022 x")]
    [InlineData("-", "x")]
    public async Task A_line_with_a_long_gap_is_read_quickly(string before, string after)
    {
        var text = before + new string(' ', 200_000) + after + "\nOne - Two";
        await Task.Run(() => PlaylistFile.ParseAll(text)).WaitAsync(TimeSpan.FromSeconds(5));
    }
}
