using MelodayMusic.Core.Meloday;

namespace MelodayMusic.Core.Tests;

public class MelodayDayPartTests
{
    [Fact]
    public void The_usual_parts_cover_the_day()
    {
        var parts = MelodayPeriods.From(MelodayPeriods.DefaultStarts);
        Assert.Equal(Enumerable.Range(0, 24), parts.SelectMany(p => p.Hours).Order());
        Assert.Equal([23, 0, 1, 2], parts.Single(p => p.Name == "Late Night").Hours);
    }

    [Fact]
    public void Moving_one_part_leaves_the_others_where_they_were() =>
        Assert.Equal([3, 6, 10, 13, 17, 20, 23], MelodayPeriods.Move(MelodayPeriods.DefaultStarts, 2, 10));

    [Fact]
    public void A_part_pushes_the_ones_it_runs_into()
    {
        Assert.Equal([3, 6, 15, 16, 17, 20, 23], MelodayPeriods.Move(MelodayPeriods.DefaultStarts, 2, 15));
        Assert.Equal([2, 3, 4, 13, 17, 20, 23], MelodayPeriods.Move(MelodayPeriods.DefaultStarts, 2, 4));
        Assert.Equal([3, 6, 9, 13, 17, 20, 1], MelodayPeriods.Move(MelodayPeriods.DefaultStarts, 6, 1));
    }

    [Fact]
    public void Any_move_still_makes_a_whole_day()
    {
        var starts = MelodayPeriods.DefaultStarts;
        var random = new Random(7);
        for (var i = 0; i < 2000; i++)
        {
            var (part, hour) = (random.Next(7), random.Next(24));
            starts = MelodayPeriods.Move(starts, part, hour);
            Assert.Equal(hour, starts[part]);
            Assert.True(MelodayPeriods.IsDay(starts), string.Join(',', starts));
        }
    }

    [Theory]
    [InlineData(3, 6, 9)]
    [InlineData(3, 6, 9, 13, 17, 20, 20)]
    [InlineData(3, 9, 6, 13, 17, 20, 23)]
    [InlineData(3, 6, 9, 13, 17, 20, 24)]
    public void Hours_that_dont_make_a_day_are_refused(params int[] starts) => Assert.False(MelodayPeriods.IsDay(starts));
}
