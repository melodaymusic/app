using MelodayMusic.Core.Artwork;

namespace MelodayMusic.Core.Tests;

public class GlowFieldTests
{
    private const int Columns = 64;
    private const int Rows = 36;
    private const float Aspect = 16f / 9;
    private static readonly uint[] Sunset = [0xFF6E4B, 0x873769, 0xFFC800, 0x2D2350];

    private static float[] Render(double seconds, float energy = 0, uint deep = 0x140A12, uint[]? colours = null)
    {
        var cells = new float[Columns * Rows * 4];
        new GlowField(deep, colours ?? Sunset).Render(cells, Columns, Rows, Aspect, seconds, energy);
        return cells;
    }

    [Fact]
    public void Every_cell_is_opaque_and_in_range()
    {
        var cells = Render(30, 1);
        for (var i = 0; i < cells.Length; i += 4)
        {
            Assert.Equal(1f, cells[i + 3]);
            for (var c = 0; c < 3; c++) Assert.InRange(cells[i + c], 0f, 1f);
        }
    }

    [Fact]
    public void It_flows_over_time()
    {
        var a = Render(30);
        var b = Render(36);
        Assert.True(a.Zip(b, (x, y) => MathF.Abs(x - y)).Max() > 0.05f);
    }

    [Fact]
    public void It_shows_more_than_one_of_the_artwork_colours()
    {
        // Warm and cool artwork: some of the frame leans red, some leans blue.
        var cells = Render(30, colours: [0xE8402A, 0x2A5AE8]);
        var reds = 0;
        var blues = 0;
        for (var i = 0; i < cells.Length; i += 4)
        {
            if (cells[i] > cells[i + 2] + 0.08f) reds++;
            if (cells[i + 2] > cells[i] + 0.08f) blues++;
        }
        Assert.True(reds > Columns * Rows / 20, $"{reds} red cells");
        Assert.True(blues > Columns * Rows / 20, $"{blues} blue cells");
    }

    [Fact]
    public void White_words_stay_readable_over_the_lightest_colour()
    {
        var cells = Render(30, 1, colours: [0xFFFFF0, 0xFFF4C0]);
        for (var i = 0; i < cells.Length; i += 4)
            Assert.True(0.2126f * cells[i] + 0.7152f * cells[i + 1] + 0.0722f * cells[i + 2] < 0.85f);
    }

    [Fact]
    public void The_edges_are_darker_than_the_middle()
    {
        var cells = Render(30);
        float Luma(int row, int col)
        {
            var i = (row * Columns + col) * 4;
            return 0.2126f * cells[i] + 0.7152f * cells[i + 1] + 0.0722f * cells[i + 2];
        }
        var corners = (Luma(0, 0) + Luma(0, Columns - 1) + Luma(Rows - 1, 0) + Luma(Rows - 1, Columns - 1)) / 4;
        var middle = Enumerable.Range(Rows / 3, Rows / 3).SelectMany(r => Enumerable.Range(Columns / 3, Columns / 3).Select(c => Luma(r, c))).Average();
        Assert.True(corners < middle);
    }

    /// <summary>Set MELODAY_GLOW_PREVIEW to a folder to see the field at a few moments.</summary>
    [Fact]
    public void Writes_previews_when_asked()
    {
        var folder = Environment.GetEnvironmentVariable("MELODAY_GLOW_PREVIEW");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        foreach (var seconds in new[] { 10.0, 40.0 })
        {
            var cells = Render(seconds, 0.5f);
            var (width, height) = (960, 540);
            var stride = (width * 3 + 3) & ~3;
            using var file = new BinaryWriter(File.Create(Path.Combine(folder, $"glow-{seconds:0}.bmp")));
            file.Write((byte)'B'); file.Write((byte)'M');
            file.Write(54 + stride * height); file.Write(0); file.Write(54);
            file.Write(40); file.Write(width); file.Write(height); file.Write((short)1); file.Write((short)24);
            file.Write(0); file.Write(stride * height); file.Write(2835); file.Write(2835); file.Write(0); file.Write(0);
            var row = new byte[stride];
            for (var y = height - 1; y >= 0; y--)
            {
                for (var x = 0; x < width; x++)
                {
                    float sx = Math.Clamp((x + 0.5f) / width * Columns - 0.5f, 0, Columns - 1), sy = Math.Clamp((y + 0.5f) / height * Rows - 0.5f, 0, Rows - 1);
                    int x0 = (int)sx, y0 = (int)sy, x1 = Math.Min(x0 + 1, Columns - 1), y1 = Math.Min(y0 + 1, Rows - 1);
                    float fx = sx - x0, fy = sy - y0;
                    for (var c = 0; c < 3; c++)
                    {
                        float At(int cx, int cy) => cells[(cy * Columns + cx) * 4 + c];
                        var v = (At(x0, y0) * (1 - fx) + At(x1, y0) * fx) * (1 - fy) + (At(x0, y1) * (1 - fx) + At(x1, y1) * fx) * fy;
                        row[x * 3 + 2 - c] = (byte)Math.Round(v * 255);
                    }
                }
                file.Write(row);
            }
        }
    }
}
