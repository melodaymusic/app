using MelodayMusic.Core.Updates;

namespace MelodayMusic.Core.Tests;

public class AppReleaseTests
{
    private static readonly string Hash = new('a', 64);

    private static string Json(string tag = "v1.2.0", string name = "MelodayMusic-Setup-1.2.0-x64.exe", string? digest = null, string host = "https://github.com/melodaymusic/app") => $$"""
        {"tag_name":"{{tag}}","body":"Hi\n\n## New\n\n- **Sharing**, see [the guide](https://example.com)\n\n## Install\n\nDownload it.","assets":[
          {"name":"notes.txt","size":1,"digest":null,"browser_download_url":"{{host}}/releases/download/{{tag}}/notes.txt"},
          {"name":"{{name}}","size":42,"digest":"{{digest ?? "sha256:" + Hash}}","browser_download_url":"{{host}}/releases/download/{{tag}}/{{name}}"}]}
        """;

    [Fact]
    public void A_release_gives_its_installer_and_whats_new()
    {
        var release = AppRelease.Parse(Json())!;
        Assert.Equal(new Version(1, 2, 0), release.Version);
        Assert.Equal("MelodayMusic-Setup-1.2.0-x64.exe", release.FileName);
        Assert.Equal((42, Hash), (release.Size, release.Sha256));
        Assert.Equal("Hi\n\nNew\n• Sharing, see the guide", release.Notes);
        Assert.Equal("https://github.com/melodaymusic/app/releases/tag/v1.2.0", release.Page.AbsoluteUri);
    }

    [Theory]
    [InlineData("1.1.9", true)]
    [InlineData("1.2.0", false)]
    [InlineData("1.10.0", false)]
    [InlineData("0.99.0", true)]
    [InlineData("dev", false)]
    [InlineData("1.2.1-local", false)]
    [InlineData("1.2.0-local", true)]
    [InlineData("1.1.9-local", true)]
    [InlineData("1.2.0+commit", false)]
    [InlineData("1.2.0-local+commit", true)]
    public void Only_a_later_version_is_an_update(string installed, bool newer) =>
        Assert.Equal(newer, AppRelease.Parse(Json())!.IsNewerThan(installed));

    [Fact]
    public void Installers_that_cant_be_trusted_are_ignored()
    {
        Assert.Null(AppRelease.Parse(Json(digest: "md5:123")));
        Assert.Null(AppRelease.Parse(Json(host: "https://example.com/melodaymusic/app")));
        Assert.Null(AppRelease.Parse(Json(name: "..\\\\other.exe")));
        Assert.Null(AppRelease.Parse(Json(tag: "nightly")));
        Assert.Null(AppRelease.Parse("{}"));
        Assert.Null(AppRelease.Parse("Rate limited"));
    }
}
