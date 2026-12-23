using MelodayMusic.Core.Audio;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Radio;

namespace MelodayMusic.Core.Tests;

public class StationSoundTests
{
    private static HeardCategory Category(string id, string label, double confidence) => new(id, id, [new(label, confidence, 0.4)]);
    private static SoundDescription Sound(string energy, double confidence = 0.65, params HeardCategory[] other) =>
        new([Category("energy", energy, confidence), .. other], new Dictionary<string, double>
        {
            [energy is "Energetic" or "Intense" ? "High" : energy is "Very Calm" or "Relaxed" ? "Low" : "Medium"] = confidence,
        });
    private static Track T(string key) => new() { RatingKey = key, Title = key, ArtistRatingKey = key, ArtistTitle = key };

    [Theory]
    [InlineData("Energetic")]
    [InlineData("Intense")]
    public void Chill_vetoes_65_percent_high_energy_even_with_calm_tags_and_fingerprint_moods(string energy)
    {
        var sound = Sound(energy, 0.65, Category("mood", "Peaceful", 0.8), Category("genre", "Ambient", 0.9));
        var fit = StationSound.Fit(StationKind.Chill, sound);
        Assert.Equal(-1, fit);
        Assert.Empty(StationSound.Select([T("dance")], [], new Dictionary<string, double?> { ["dance"] = fit }));
    }

    [Fact]
    public void Chill_also_vetoes_high_energy_split_between_energetic_and_intense()
    {
        var sound = new SoundDescription([Category("energy", "Energetic", 0.32)], new Dictionary<string, double> { ["High"] = 0.6 });
        Assert.Equal(-1, StationSound.Fit(StationKind.Chill, sound));
    }

    [Theory]
    [InlineData("Very Calm")]
    [InlineData("Relaxed")]
    public void Calm_fingerprints_can_supply_chill_without_metadata_tags(string energy)
    {
        var fit = StationSound.Fit(StationKind.Chill, Sound(energy));
        Assert.True(fit > 0);
        Assert.Equal(["calm"], StationSound.Select([], [T("calm")], new Dictionary<string, double?> { ["calm"] = fit }).Select(t => t.RatingKey));
        Assert.Equal(-1, StationSound.Fit(StationKind.Club, Sound(energy, 0.65, Category("genre", "House", 0.9))));
    }

    [Fact]
    public void Uncertain_fingerprints_and_unanalysed_songs_use_metadata_only()
    {
        var fit = StationSound.Fit(StationKind.Chill, Sound("Energetic", 0.25));
        Assert.Null(fit);
        var selected = StationSound.Select([T("tagged"), T("unknown")], [T("untagged")],
            new Dictionary<string, double?> { ["tagged"] = fit, ["untagged"] = fit });
        Assert.Equal(["tagged", "unknown"], selected.Select(t => t.RatingKey));
    }

    [Fact]
    public void Chill_accepts_steady_calm_music_but_rejects_aggressive_music()
    {
        Assert.True(StationSound.Fit(StationKind.Chill, Sound("Steady", 0.6, Category("mood", "Peaceful", 0.6))) > 0);
        Assert.Equal(-1, StationSound.Fit(StationKind.Chill, Sound("Relaxed", 0.6, Category("mood", "Aggressive", 0.8))));
    }

    [Fact]
    public void Club_uses_dance_fingerprints_but_does_not_take_energetic_rock()
    {
        Assert.True(StationSound.Fit(StationKind.Club, Sound("Energetic", 0.65, Category("genre", "House", 0.8))) > 0);
        Assert.Equal(-1, StationSound.Fit(StationKind.Club, Sound("Energetic", 0.65, Category("genre", "Rock", 0.8))));
    }

    [Fact]
    public void Mood_radio_uses_its_named_fingerprint_category_and_respects_uncertainty()
    {
        var term = new SoundTerm("mood", "Peaceful", null, [], [], []);
        var query = new SoundQuery("peaceful", [new(term, 1)], []);
        Assert.True(StationSound.Fit(StationKind.Mood, Sound("Steady", 0.6, Category("mood", "Peaceful", 0.7)), query) > 0);
        Assert.Equal(-1, StationSound.Fit(StationKind.Mood, Sound("Steady", 0.6, Category("mood", "Aggressive", 0.7)), query));
        Assert.Null(StationSound.Fit(StationKind.Mood, Sound("Steady", 0.6, Category("mood", "Aggressive", 0.2)), query));
        Assert.Null(StationSound.Fit(StationKind.Mood, Sound("Energetic"), new SoundQuery("unknown", [], ["unknown"])));
    }

    [Fact]
    public void A_clear_sound_match_is_preferred_in_the_radio_ranker()
    {
        var known = T("known");
        var unknown = T("unknown");
        var context = new RadioContext { SoundFit = new Dictionary<string, double> { ["known"] = 0.65 } };
        Assert.True(RadioEngine.Score(known, context) > RadioEngine.Score(unknown, context, jitter: 0.8));
    }

    [Fact]
    public void Saved_schedule_revalidation_replaces_an_ineligible_current_song_and_keeps_history()
    {
        var now = DateTimeOffset.UtcNow;
        var schedule = LiveSchedule.Begin([new("past", 180000), new("dance", 180000), new("calm", 180000), new("intense", 180000)], now, TimeSpan.FromSeconds(200));
        schedule.ImportRotation();
        Assert.Equal(2, schedule.Revalidate(now, new HashSet<string> { "calm" }));
        Assert.Equal(["past", "calm"], schedule.Entries.Select(e => e.Key));
        Assert.Equal((1, 0), schedule.Locate(now));
        Assert.Contains(schedule.Rotation, p => p.Key == "past");
        Assert.DoesNotContain(schedule.Rotation, p => p.Key == "intense");
    }

    [Fact]
    public void Saved_schedule_revalidation_keeps_an_eligible_current_songs_offset()
    {
        var now = DateTimeOffset.UtcNow;
        var schedule = LiveSchedule.Begin([new("calm", 180000), new("dance", 180000)], now, TimeSpan.FromSeconds(40));
        Assert.Equal(1, schedule.Revalidate(now, new HashSet<string> { "calm" }));
        Assert.Equal((0, 40000), schedule.Locate(now));
    }

    [Fact]
    public void An_entirely_ineligible_schedule_can_be_refilled()
    {
        var now = DateTimeOffset.UtcNow;
        var schedule = LiveSchedule.Begin([new("dance", 180000)], now, TimeSpan.FromSeconds(40));
        Assert.Equal(1, schedule.Revalidate(now, new HashSet<string>()));
        Assert.Null(schedule.Locate(now));
        schedule.AppendProgrammed([new("calm", 180000)]);
        Assert.Equal((0, 0), schedule.Locate(now));
    }
}
