using MelodayMusic.Core.Meloday;

namespace MelodayMusic.Core.Tests;

public class MelodayHaloTests
{
    private const int Columns = 160;
    private const int Rows = 90;
    private const float Aspect = 1.78f;

    private static float[] Render(string period, double seconds)
    {
        var cells = new float[Columns * Rows * 4];
        MelodayHalo.For(period).Render(cells, Columns, Rows, Aspect, seconds);
        return cells;
    }

    [Theory]
    [MemberData(nameof(Periods))]
    public void Colour_is_premultiplied_and_in_range(string period)
    {
        var cells = Render(period, 40);
        for (var i = 0; i < cells.Length; i += 4)
        {
            Assert.InRange(cells[i + 3], 0f, 1f);
            for (var c = 0; c < 3; c++)
            {
                Assert.InRange(cells[i + c], 0f, 1f);
                Assert.True(cells[i + c] <= cells[i + 3] + 1e-5f);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Periods))]
    public void Glow_is_brightest_at_the_top_and_gone_at_the_bottom(string period)
    {
        var cells = Render(period, 40);
        float Alpha(int row, int col) => cells[(row * Columns + col) * 4 + 3];
        Assert.True(Alpha(1, Columns / 2) > 0.5f);
        Assert.True(Alpha(Rows - 1, Columns / 2) < 0.02f);
        Assert.True(Alpha(1, Columns / 2) > Alpha(Rows / 2, Columns / 2));
    }

    [Theory]
    [MemberData(nameof(Periods))]
    public void Uses_three_colours_from_the_cover(string period)
    {
        var style = MelodaySun.For(period);
        var colours = MelodayHalo.For(period).Colours;
        Assert.Equal(3, colours.Count);
        Assert.Equal(style.Background, colours[2]);
        Assert.Equal(3, colours.Distinct().Count());
    }

    [Fact]
    public void Cover_colours_stack_the_rings_over_the_sky()
    {
        // Afternoon: a yellow sun of four see-through rings over blue. The core is every ring stacked, so it lands on the sun itself.
        var colours = MelodayHalo.CoverColours(MelodaySun.For("Afternoon"));
        Assert.Equal(0xFFC800u, colours[0]);
        Assert.Equal(0x1E5ADCu, colours[2]);
        Assert.NotEqual(colours[0], colours[1]);
    }

    [Fact]
    public void Glow_moves_over_time()
    {
        var a = Render("Evening", 40);
        var b = Render("Evening", 52);
        Assert.True(a.Zip(b, (x, y) => MathF.Abs(x - y)).Max() > 0.02f);
    }

    [Fact]
    public void Disc_stays_out_of_sight_above_the_top_edge()
    {
        var (x, y, radius) = MelodayHalo.Disc(Aspect);
        Assert.Equal(Aspect / 2, x);
        Assert.True(y + radius < 0);
    }

    public static TheoryData<string> Periods() => new(MelodayPeriods.All.Select(p => p.Name));

    /// <summary>Set MELODAY_HALO_PREVIEW to a folder to see each part of the day drawn over the app's window colour.</summary>
    [Fact]
    public void Writes_previews_when_asked()
    {
        var folder = Environment.GetEnvironmentVariable("MELODAY_HALO_PREVIEW");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        foreach (var period in MelodayPeriods.All)
            foreach (var seconds in new[] { 40.0, 75.0 })
                WriteBmp(Path.Combine(folder, $"halo-{period.Name.Replace(' ', '-')}-{seconds:0}.bmp"), Render(period.Name, seconds), 1000, 562);
    }

    private static void WriteBmp(string path, float[] cells, int width, int height)
    {
        var stride = (width * 3 + 3) & ~3;
        using var file = new BinaryWriter(File.Create(path));
        file.Write((byte)'B'); file.Write((byte)'M');
        file.Write(54 + stride * height); file.Write(0); file.Write(54);
        file.Write(40); file.Write(width); file.Write(height); file.Write((short)1); file.Write((short)24);
        file.Write(0); file.Write(stride * height); file.Write(2835); file.Write(2835); file.Write(0); file.Write(0);
        var row = new byte[stride];
        float Sample(float x, float y, int c)
        {
            x = Math.Clamp(x, 0, Columns - 1); y = Math.Clamp(y, 0, Rows - 1);
            int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, Columns - 1), y1 = Math.Min(y0 + 1, Rows - 1);
            float fx = x - x0, fy = y - y0;
            float At(int cx, int cy) => cells[(cy * Columns + cx) * 4 + c];
            return (At(x0, y0) * (1 - fx) + At(x1, y0) * fx) * (1 - fy) + (At(x0, y1) * (1 - fx) + At(x1, y1) * fx) * fy;
        }
        var window = new[] { 0x14 / 255f, 0x11 / 255f, 0x12 / 255f };
        for (var y = height - 1; y >= 0; y--)
        {
            for (var x = 0; x < width; x++)
            {
                var sx = (x + 0.5f) / width * Columns - 0.5f;
                var sy = (y + 0.5f) / height * Rows - 0.5f;
                var alpha = Sample(sx, sy, 3);
                for (var c = 0; c < 3; c++)
                    row[x * 3 + c] = (byte)Math.Clamp((Sample(sx, sy, 2 - c) + window[c] * (1 - alpha)) * 255, 0, 255);
            }
            file.Write(row);
        }
    }
}
