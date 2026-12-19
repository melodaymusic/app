using System.Runtime.Versioning;
using System.Text;
using MelodayMusic.Core.Playlists;
using MelodayMusic.Core.Security;
using MelodayMusic.Core.Weather;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class PersonalPlaylistStorageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "meloday-personal-" + Guid.NewGuid());
    private ProtectedSecret Secret(string profile, string file, string purpose) => new(
        Path.Combine(AppPaths.ProfileFolder(_folder, profile), file), purpose, NullLogger<ProtectedSecret>.Instance);

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Encrypted_details_survive_reopening_and_stay_separate_for_each_home_profile()
    {
        var birthday = new DateOnly(1992, 2, 29);
        var a = new BirthdayStore(Secret("a", "birthday.bin", "Birthday"));
        a.Set(birthday);
        Assert.Equal(birthday, new BirthdayStore(Secret("a", "birthday.bin", "Birthday")).Get());
        Assert.Null(new BirthdayStore(Secret("b", "birthday.bin", "Birthday")).Get());
        var place = new Place("Test Town", 44.64876, -63.57532);
        new LocationStore(Secret("a", "location.bin", "Location")).Set(place);
        Assert.Equal(Place.Rough(place.Name, place.Latitude, place.Longitude), new LocationStore(Secret("a", "location.bin", "Location")).Get());
        Assert.Null(new LocationStore(Secret("b", "location.bin", "Location")).Get());
        Assert.All(Directory.GetFiles(_folder, "*.bin", SearchOption.AllDirectories), path =>
        {
            var text = Encoding.UTF8.GetString(File.ReadAllBytes(path));
            Assert.DoesNotContain("1992-02-29", text);
            Assert.DoesNotContain("Test Town", text);
        });
        a.Set(null);
        Assert.Null(new BirthdayStore(Secret("a", "birthday.bin", "Birthday")).Get());
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Failed_deletion_does_not_report_that_personal_details_were_forgotten()
    {
        var secret = Secret("a", "birthday.bin", "Birthday");
        var birthday = new BirthdayStore(secret);
        var original = new DateOnly(1992, 2, 29);
        birthday.Set(original);
        using (File.Open(Path.Combine(AppPaths.ProfileFolder(_folder, "a"), "birthday.bin"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Throws<IOException>(() => birthday.Set(null));
            Assert.Equal(original, birthday.Get());
        }
        Assert.Equal(original, new BirthdayStore(secret).Get());
        var locationSecret = Secret("a", "location.bin", "Location");
        var location = new LocationStore(locationSecret);
        var place = new Place("Test Town", 44.6, -63.6);
        location.Set(place);
        using (File.Open(Path.Combine(AppPaths.ProfileFolder(_folder, "a"), "location.bin"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Throws<IOException>(() => location.Set(null));
            Assert.Equal(place, location.Get());
        }
    }
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }
}
