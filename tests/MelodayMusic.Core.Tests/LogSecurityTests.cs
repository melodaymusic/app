using MelodayMusic.Core.Logging;
using MelodayMusic.Core.Plex;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Core.Tests;

public class LogSecurityTests
{
    [Theory]
    [InlineData("Authorization: Bearer SECRET")]
    [InlineData("Authorization: Basic SECRET")]
    [InlineData("Authorization: Token SECRET")]
    [InlineData("Token SECRET")]
    [InlineData("""{"api_key":"SECRET","api_secret":"SECRET","session_key":"SECRET"}""")]
    [InlineData("<User authToken='SECRET' />")]
    [InlineData("url=https%3A%2F%2Fserver%2F%3FX-Plex-Token%3DSECRET%26size%3D300")]
    [InlineData("X-Plex-Token=SECRET&code=SECRET&refresh_token=SECRET")]
    [InlineData("""{"SharedSecret":"SECRET","SessionKey":"SECRET"}""")]
    [InlineData("""{"password":"words SECRET words"}""")]
    [InlineData("Authorization: SECRET")]
    [InlineData("POST https://plex.test/api/home/users/1/switch?pin=SECRET failed")]
    [InlineData("url=https%3A%2F%2Fserver%2Fswitch%3Fpin%3DSECRET")]
    [InlineData("https://music.test/2.0/?api_key=SECRET&api_sig=SECRET&sk=SECRET")]
    public void Credentials_are_redacted_in_headers_json_xml_and_nested_urls(string input)
    {
        var result = PlexHttp.Redact(input);
        Assert.DoesNotContain("SECRET", result);
        Assert.Contains("***", result);
    }

    [Fact]
    public void Diagnostic_fields_do_not_record_listening_names()
    {
        var message = LogRedaction.RemovePersonalFields("Playing Private Song by Private Artist (direct)",
            [new("Track", "Private Song"), new("Artist", "Private Artist"), new("Mode", "direct")]);
        Assert.Equal("Playing [private] by [private] (direct)", message);
    }

    [Fact]
    public void Playlist_updates_do_not_log_birthday_derived_titles_or_descriptions_in_request_urls()
    {
        var result = PlexHttp.Redact("PUT https://plex.test/playlists/1?title=Born%20in%201980&summary=Your%20private%20years&smart=0");
        Assert.DoesNotContain("1980", result);
        Assert.DoesNotContain("years", result);
        Assert.Contains("smart=0", result);
    }

    [Fact]
    public void Redaction_leaves_ordinary_words_alone() =>
        Assert.Equal("shipping=4 spin: 33 pinned=2 task=5", PlexHttp.Redact("shipping=4 spin: 33 pinned=2 task=5"));

    [Fact]
    public void Logs_from_before_this_version_are_cleared_once()
    {
        var folder = Path.Combine(Path.GetTempPath(), "meloday-log-test-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        var older = Path.Combine(folder, "meloday-20261220.log");
        try
        {
            File.WriteAllText(older, "old");
            File.WriteAllText(Path.Combine(folder, "unrelated.log"), "keep");
            new FileLoggerProvider(folder).Dispose();
            Assert.False(File.Exists(older));
            Assert.True(File.Exists(Path.Combine(folder, "unrelated.log")));
            File.WriteAllText(older, "newer");
            new FileLoggerProvider(folder).Dispose();
            Assert.True(File.Exists(older));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Clearing_logs_preserves_other_files_and_new_logs_still_work()
    {
        var folder = Path.Combine(Path.GetTempPath(), "meloday-log-test-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "meloday-old.log"), "old");
            File.WriteAllText(Path.Combine(folder, "unrelated.log"), "keep");
            using (var provider = new FileLoggerProvider(folder))
            {
                var log = provider.CreateLogger("Test");
                log.LogInformation("api_key=SECRET Playing {Track}", "Private Song");
                provider.ClearLogs();
                log.LogInformation("New diagnostic");
            }
            Assert.False(File.Exists(Path.Combine(folder, "meloday-old.log")));
            Assert.Equal("keep", File.ReadAllText(Path.Combine(folder, "unrelated.log")));
            var content = File.ReadAllText(Directory.GetFiles(folder, "meloday-*.log").Single());
            Assert.Contains("New diagnostic", content);
            Assert.DoesNotContain("SECRET", content);
            Assert.DoesNotContain("Private Song", content);
        }
        finally { Directory.Delete(folder, true); }
    }
}
