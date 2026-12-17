using System.Xml.Linq;
using MelodayMusic.Core.Artwork;
using MelodayMusic.Core.Covers;
using Xunit;

namespace MelodayMusic.Core.Tests;

public sealed class CoverDesignTests
{
    [Fact]
    public void A_first_design_is_the_same_each_time_for_a_playlist()
    {
        var a = CoverDesign.For("Road Trip", "playlist-1");
        var b = CoverDesign.For("Road Trip", "playlist-1");
        Assert.Equal(a.Colour, b.Colour);
        Assert.Equal("Road Trip", a.Title);
        Assert.Equal(CoverBackdrop.Colour, a.Backdrop);
    }

    [Fact]
    public void First_designs_use_a_palette_swatch_that_white_type_reads_on()
    {
        for (var i = 0; i < 200; i++)
        {
            var design = CoverDesign.For("x", "playlist-" + i);
            Assert.Contains(CoverSwatches.All, s => s.Colour == design.Colour);
            Assert.Equal(0xFFFFFFu, design.Ink);
        }
    }

    [Fact]
    public void Automatic_ink_reads_on_the_background()
    {
        Assert.Equal(0xFFFFFFu, new CoverDesign { Colour = 0x1C1B20 }.Ink);
        Assert.Equal(0x111111u, new CoverDesign { Colour = 0xF2EEE6 }.Ink);
        Assert.Equal(0xDC143Cu, new CoverDesign { Colour = 0xF2EEE6, TextColour = 0xDC143C }.Ink);
    }

    [Fact]
    public void Graphics_land_apart_and_stop_at_the_limit()
    {
        var design = new CoverDesign();
        var heart = CoverGraphics.Find("heart")!;
        var first = design.Add(heart)!;
        var second = design.Add(heart)!;
        Assert.NotEqual((first.X, first.Y), (second.X, second.Y));
        while (design.Add(heart) is not null) { }
        Assert.Equal(CoverDesign.MaxGraphics, design.Graphics.Count);
    }

    [Fact]
    public void The_top_graphic_is_the_one_picked_and_can_come_forward()
    {
        var design = new CoverDesign();
        var below = design.Add(CoverGraphics.Find("star")!)!;
        var above = design.Add(CoverGraphics.Find("moon")!)!;
        below.MoveTo(0.5, 0.5);
        above.MoveTo(0.5, 0.5);
        Assert.Same(above, design.At(0.5, 0.5));
        design.BringToFront(below);
        Assert.Same(below, design.At(0.5, 0.5));
        Assert.Null(design.At(0.02, 0.98));
    }

    [Fact]
    public void A_graphic_can_hang_off_the_edge_but_not_leave()
    {
        var g = new PlacedGraphic { Size = 0.4 };
        g.MoveTo(-3, 5);
        Assert.True(g.X > -0.2 && g.X < 0);
        Assert.True(g.Y > 1 && g.Y < 1.2);
    }

    [Fact]
    public void Copies_dont_share_graphics()
    {
        var design = new CoverDesign();
        design.Add(CoverGraphics.Find("sun")!);
        var copy = design.Copy();
        copy.Graphics[0].MoveTo(0.1, 0.1);
        Assert.NotEqual(copy.Graphics[0].X, design.Graphics[0].X);
    }

    [Fact]
    public void Tidy_puts_odd_values_back_in_range()
    {
        var design = new CoverDesign
        {
            TextScale = 40,
            PhotoShade = double.NaN,
            Backdrop = CoverBackdrop.Photo,
            Graphics = [new PlacedGraphic { Key = "gone" }, new PlacedGraphic { Key = "star", Size = 9, X = double.PositiveInfinity }],
        }.Tidy();
        Assert.Equal(CoverDesign.MaxTextScale, design.TextScale);
        Assert.Equal(0, design.PhotoShade);
        Assert.Equal(CoverBackdrop.Colour, design.Backdrop);
        Assert.Single(design.Graphics);
        Assert.Equal(PlacedGraphic.MaxSize, design.Graphics[0].Size);
    }

    [Fact]
    public void Grids_take_the_picked_pictures_first_then_fill_from_the_pool()
    {
        Assert.Equal(["c", "a", "b", "d"], CoverDesign.FillGrid(["c"], ["a", "b", "c", "d", "e"], 4));
        Assert.Equal(["a", "b", "a", "b"], CoverDesign.FillGrid([], ["a", "b"], 4));
        Assert.Empty(CoverDesign.FillGrid([], [], 9));
        Assert.Equal(9, CoverDesign.FillGrid([], ["a", "", "b", "a"], 9).Count);
    }

    [Fact]
    public void Picture_covers_without_their_picture_fall_back_to_colour()
    {
        Assert.Equal(CoverBackdrop.Colour, new CoverDesign { Backdrop = CoverBackdrop.Artist }.Tidy().Backdrop);
        Assert.Equal(CoverBackdrop.Colour, new CoverDesign { Backdrop = CoverBackdrop.Grid }.Tidy().Backdrop);
        var grid = new CoverDesign { Backdrop = CoverBackdrop.Grid, Tiles = ["x"], GridSize = 9 }.Tidy();
        Assert.Equal(CoverBackdrop.Grid, grid.Backdrop);
        Assert.Equal(CoverDesign.MaxGrid, grid.GridSize);
        Assert.True(grid.HasPicture);
    }

    [Fact]
    public void Every_graphic_is_a_valid_svg()
    {
        Assert.True(CoverGraphics.All.Count >= 80);
        Assert.Equal(CoverGraphics.All.Count, CoverGraphics.All.Select(g => g.Key).Distinct().Count());
        Assert.Equal(CoverGraphics.All.Count, CoverGraphics.All.Select(g => g.Name).Distinct().Count());
        foreach (var g in CoverGraphics.All)
        {
            var svg = XDocument.Parse(CoverGraphics.Svg(g, 0xDC143C, filled: true));
            Assert.True(svg.Root!.Elements().Any(), g.Key);
            Assert.Equal("#DC143C", svg.Root.Attribute("stroke")!.Value);
        }
        Assert.Equal(["Music", "Feelings", "Sky", "Outdoors", "Everyday"], CoverGraphics.Groups);
    }

    [Fact]
    public void Swatches_hold_the_neutrals_and_every_palette_shade()
    {
        Assert.Equal(CoverSwatches.Neutrals.Count + MelodayPalette.Families.Count * 3, CoverSwatches.All.Count);
        Assert.Equal("White", CoverSwatches.NameOf(0xFFFFFF));
        Assert.Equal("Crimson", CoverSwatches.NameOf(MelodayPalette.Families[0].Original));
    }

    [Fact]
    public void Designs_are_remembered_per_playlist()
    {
        var path = Path.Combine(Path.GetTempPath(), "meloday-designs-" + Guid.NewGuid().ToString("N"), "designs.json");
        try
        {
            var store = new CoverDesignStore(path);
            Assert.Null(store.Load("1"));
            var design = CoverDesign.For("Late Night", "1");
            design.Backdrop = CoverBackdrop.Gradient;
            design.Font = CoverFont.Serif;
            design.Photo = "C:\\photo.jpg";
            design.Add(CoverGraphics.Find("moon-star")!);
            store.Save("1", design);

            var back = new CoverDesignStore(path).Load("1")!;
            Assert.Equal(CoverBackdrop.Gradient, back.Backdrop);
            Assert.Equal(CoverFont.Serif, back.Font);
            Assert.Equal("moon-star", Assert.Single(back.Graphics).Key);
            Assert.Contains("C:\\photo.jpg", store.Photos());
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void A_broken_file_starts_fresh()
    {
        var path = Path.Combine(Path.GetTempPath(), "meloday-designs-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{ not json");
        try { Assert.Null(new CoverDesignStore(path).Load("1")); }
        finally { File.Delete(path); }
    }
}
