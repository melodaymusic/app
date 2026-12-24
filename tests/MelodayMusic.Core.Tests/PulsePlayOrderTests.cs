using MelodayMusic.Core.Models;
using MelodayMusic.Core.Radio;

namespace MelodayMusic.Core.Tests;

public class PulsePlayOrderTests
{
    private static List<Track> Songs(string prefix, int count, Func<int, Track>? make = null) =>
        Enumerable.Range(0, count).Select(i => make?.Invoke(i) ?? new Track { RatingKey = prefix + i, ArtistRatingKey = prefix + "a" + i, Title = prefix + i }).ToList();

    [Fact]
    public void Programs_shuffle_by_default_and_charts_always_keep_chart_order()
    {
        Assert.Equal(PulseScheduleOrder.Shuffle, PulseProgramme.For(PulseFormat.NewMusic).PlayOrder);
        Assert.Equal(PulseScheduleOrder.InOrder, (PulseProgramme.For(PulseFormat.NewMusic) with { Order = PulseScheduleOrder.InOrder }).PlayOrder);
        foreach (var chart in new[] { PulseFormat.Chart, PulseFormat.ReleaseCountdown, PulseFormat.LastFmChart })
        {
            Assert.False(PulseProgramme.HasOrderChoice(chart));
            var slot = new PulseSlot { Start = new TimeOnly(9, 0), End = new TimeOnly(10, 0), Format = chart, Order = PulseScheduleOrder.Shuffle };
            Assert.Equal(PulseScheduleOrder.InOrder, slot.PlayOrder);
        }
    }

    [Fact]
    public void A_slots_order_reaches_its_programme()
    {
        var slot = new PulseSlot { Start = new TimeOnly(9, 0), End = new TimeOnly(12, 0), Format = PulseFormat.Throwbacks, Order = PulseScheduleOrder.InOrder };
        Assert.Equal(PulseScheduleOrder.InOrder, slot.Programme.PlayOrder);
        Assert.Equal(PulseScheduleOrder.Shuffle, (slot with { Order = null }).Programme.PlayOrder);
    }

    [Fact]
    public void Shuffled_programmes_leave_the_order_to_artist_blocks()
    {
        var pools = new HeadlinerPools(Songs("p", 20), [], []);
        Assert.Null(PulseProgramme.For(PulseFormat.Rotation).OrderedPicks(pools));
    }

    [Fact]
    public void In_order_throwbacks_run_oldest_to_newest()
    {
        var played = Songs("p", 12, i => new Track { RatingKey = "p" + i, ArtistRatingKey = "a" + i, Title = "p" + i, Year = 2020 - i * 3 });
        var programme = PulseProgramme.For(PulseFormat.Throwbacks) with { Order = PulseScheduleOrder.InOrder };
        var picks = programme.OrderedPicks(new HeadlinerPools(played, [], []))!;
        Assert.Equal(played.OrderBy(t => t.Year).Select(t => t.RatingKey), picks.Select(p => p.Track.RatingKey));
    }

    [Fact]
    public void In_order_rotation_starts_with_the_most_played()
    {
        var played = Songs("p", 10, i => new Track { RatingKey = "p" + i, ArtistRatingKey = "a" + i, Title = "p" + i, ViewCount = i });
        var programme = PulseProgramme.For(PulseFormat.Rotation) with { Order = PulseScheduleOrder.InOrder };
        Assert.Equal("p9", programme.OrderedPicks(new HeadlinerPools(played, [], []))![0].Track.RatingKey);
    }

    [Fact]
    public void Lastfm_chart_plays_straight_down_the_chart()
    {
        var chart = Songs("c", 12);
        var pools = new HeadlinerPools(Songs("p", 30), [], [], chart);
        var programme = PulseProgramme.For(PulseFormat.LastFmChart);
        Assert.Equal("Last.fm Chart", programme.Title);
        var selected = programme.Select(pools, DateTimeOffset.Now);
        Assert.Equal(chart.Select(t => t.RatingKey), selected.Played.Select(t => t.RatingKey));
        Assert.Equal(chart.Select(t => t.RatingKey), programme.OrderedPicks(selected)!.Select(p => p.Track.RatingKey));
    }

    [Fact]
    public void Lastfm_chart_without_a_chart_falls_back_to_the_library()
    {
        var pools = new HeadlinerPools(Songs("p", 30), [], []);
        Assert.Same(pools, PulseProgramme.For(PulseFormat.LastFmChart).Select(pools, DateTimeOffset.Now));
    }

    [Fact]
    public void The_order_choice_is_saved_with_the_lineup()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pulse-order-{Guid.NewGuid():N}.json");
        try
        {
            var lineup = PulseLineup.Defaults.Select(s => s.Id == "default-new-music" ? s with { Order = PulseScheduleOrder.InOrder } : s).ToList();
            new PulseLineupStore(path).Set("a", lineup);
            var reloaded = new PulseLineupStore(path).Get("a");
            Assert.Equal(PulseScheduleOrder.InOrder, reloaded.Single(s => s.Id == "default-new-music").PlayOrder);
            Assert.Equal(PulseScheduleOrder.Shuffle, reloaded.Single(s => s.Id == "default-morning").PlayOrder);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
