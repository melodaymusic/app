using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MelodayMusic.Core.Artwork;

namespace MelodayMusic.Core.Covers;

public enum CoverBackdrop { Colour, Gradient, Photo, Artist, Grid }

public enum CoverGridKind { Albums, Artists }

public enum CoverTextPlace { Bottom, Middle, Top }

public enum CoverFont { Sans, Serif, Display, Mono, Hand }

public enum CoverGradient { Down, Diagonal, Across, Glow }

public sealed record CoverGraphic(string Key, string Name, string Group, string Svg);

/// <summary>A graphic placed on a cover. Position is the graphic's centre and size its width, both as parts of the cover's side.</summary>
public sealed class PlacedGraphic
{
    public const double MinSize = 0.06, MaxSize = 0.9;

    public string Key { get; set; } = string.Empty;
    public double X { get; set; } = 0.5;
    public double Y { get; set; } = 0.45;
    public double Size { get; set; } = 0.3;
    public double Rotation { get; set; }
    public uint Colour { get; set; } = 0xFFFFFF;
    public bool Filled { get; set; }

    public PlacedGraphic Copy() => (PlacedGraphic)MemberwiseClone();

    /// <summary>Keeps at least a corner of the graphic on the cover, so it can always be grabbed again.</summary>
    public void MoveTo(double x, double y)
    {
        var half = Size / 2;
        X = Math.Clamp(x, -half * 0.6, 1 + half * 0.6);
        Y = Math.Clamp(y, -half * 0.6, 1 + half * 0.6);
    }

    public bool Contains(double x, double y)
    {
        var half = Math.Max(Size / 2, 0.04);
        return Math.Abs(x - X) <= half && Math.Abs(y - Y) <= half;
    }
}

/// <summary>A cover someone designs for a playlist: a background, their words and a few graphics.</summary>
public sealed class CoverDesign
{
    public const double MinTextScale = 0.6, MaxTextScale = 1.8;
    public const int MaxGraphics = 12;
    public const int MinGrid = 2, MaxGrid = 4;

    public CoverBackdrop Backdrop { get; set; }
    public uint Colour { get; set; } = 0x1E5ADC;
    public uint GradientTo { get; set; } = 0x8732FF;
    public CoverGradient Gradient { get; set; } = CoverGradient.Diagonal;
    public string? Photo { get; set; }
    /// <summary>Extra darkening over a photo, artist picture or grid, on top of the fade every picture cover has at the bottom.</summary>
    public double PhotoShade { get; set; }
    /// <summary>The Plex picture behind an Artist cover: an artist's photo or backdrop.</summary>
    public string? Artwork { get; set; }
    public string? ArtworkName { get; set; }
    /// <summary>The Plex pictures in a Grid cover, in reading order.</summary>
    public List<string> Tiles { get; set; } = [];
    public int GridSize { get; set; } = 2;
    public CoverGridKind GridKind { get; set; }
    /// <summary>The bars along the left and bottom edges that Made by Meloday covers have.</summary>
    public bool Bars { get; set; } = true;
    /// <summary>Null takes the bars' colour from the background, as the house covers do.</summary>
    public uint? BarColour { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    /// <summary>Null picks black or white, whichever reads best on the background.</summary>
    public uint? TextColour { get; set; }
    public double TextScale { get; set; } = 1;
    public CoverTextPlace Place { get; set; }
    public CoverFont Font { get; set; }
    public bool Bold { get; set; } = true;
    public bool Mark { get; set; } = true;
    public List<PlacedGraphic> Graphics { get; set; } = [];

    /// <summary>A first design for a playlist: its name over a colour from the Meloday palette that stays the same for that playlist.</summary>
    public static CoverDesign For(string title, string identity)
    {
        var families = MelodayPalette.Families;
        var pick = BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(identity)), 0);
        var family = families[(int)(pick % (uint)families.Count)];
        var partner = families[(int)((pick / 7 + 3) % (uint)families.Count)];
        return new CoverDesign
        {
            Title = title,
            // A shade straight from the palette, so its swatch shows as picked; dark enough for white type.
            Colour = DominantColor.Luminance(family.Original) < 0.4 ? family.Original : family.Darker,
            GradientTo = partner.Darker,
        };
    }

    public CoverDesign Copy()
    {
        var copy = (CoverDesign)MemberwiseClone();
        copy.Graphics = Graphics.Select(g => g.Copy()).ToList();
        copy.Tiles = [.. Tiles];
        return copy;
    }

    /// <summary>The colour the background mostly shows, for choosing ink that reads on it.</summary>
    public uint Ground => Backdrop switch
    {
        CoverBackdrop.Gradient => Mix(Colour, GradientTo),
        CoverBackdrop.Photo or CoverBackdrop.Artist or CoverBackdrop.Grid => PhotoShade >= 0.45 ? 0x202020u : 0x606060u,
        _ => Colour,
    };

    public uint Ink => TextColour ?? (DominantColor.Luminance(Ground) >= 0.45 ? 0x111111u : 0xFFFFFFu);

    /// <summary>Whether the background is a picture, which gets the house fade at the bottom and bar colours taken from it.</summary>
    public bool HasPicture => Backdrop is CoverBackdrop.Photo or CoverBackdrop.Artist or CoverBackdrop.Grid;

    public int GridCells => GridSize * GridSize;

    /// <summary>
    /// The pictures for a grid: the ones picked first, in the order they were picked, then the rest of the pool in its order,
    /// with no picture twice, until every cell has one. Short pools repeat rather than leave holes.
    /// </summary>
    public static List<string> FillGrid(IEnumerable<string> picked, IReadOnlyList<string> pool, int cells)
    {
        var tiles = picked.Concat(pool).Where(t => !string.IsNullOrEmpty(t)).Distinct(StringComparer.Ordinal).Take(cells).ToList();
        if (tiles.Count == 0) return tiles;
        for (var i = 0; tiles.Count < cells; i++) tiles.Add(tiles[i]);
        return tiles;
    }

    public void SetTextScale(double scale) => TextScale = Math.Clamp(scale, MinTextScale, MaxTextScale);

    public PlacedGraphic? Add(CoverGraphic graphic)
    {
        if (Graphics.Count >= MaxGraphics || CoverGraphics.Find(graphic.Key) is null) return null;
        // Each new one lands a little apart from the last, so they don't stack invisibly.
        var step = Graphics.Count % 5;
        var placed = new PlacedGraphic { Key = graphic.Key, X = 0.5 + (step - 2) * 0.09, Y = 0.42 - (step - 2) * 0.05, Colour = Ink };
        Graphics.Add(placed);
        return placed;
    }

    /// <summary>The graphic on top at a point on the cover, or null.</summary>
    public PlacedGraphic? At(double x, double y)
    {
        for (var i = Graphics.Count - 1; i >= 0; i--)
            if (Graphics[i].Contains(x, y)) return Graphics[i];
        return null;
    }

    public void BringToFront(PlacedGraphic graphic)
    {
        if (!Graphics.Remove(graphic)) return;
        Graphics.Add(graphic);
    }

    /// <summary>Puts every value back in range, for designs read from disk.</summary>
    public CoverDesign Tidy()
    {
        TextScale = Math.Clamp(double.IsFinite(TextScale) ? TextScale : 1, MinTextScale, MaxTextScale);
        PhotoShade = Math.Clamp(double.IsFinite(PhotoShade) ? PhotoShade : 0, 0, 0.8);
        Title ??= string.Empty;
        Label ??= string.Empty;
        Graphics = (Graphics ?? []).Where(g => g is not null && CoverGraphics.Find(g.Key) is not null).Take(MaxGraphics).ToList();
        foreach (var g in Graphics)
        {
            g.Size = Math.Clamp(double.IsFinite(g.Size) ? g.Size : 0.3, PlacedGraphic.MinSize, PlacedGraphic.MaxSize);
            g.Rotation = double.IsFinite(g.Rotation) ? g.Rotation % 360 : 0;
            g.MoveTo(double.IsFinite(g.X) ? g.X : 0.5, double.IsFinite(g.Y) ? g.Y : 0.5);
        }
        GridSize = Math.Clamp(GridSize, MinGrid, MaxGrid);
        Tiles = (Tiles ?? []).Where(t => !string.IsNullOrEmpty(t)).Take(MaxGrid * MaxGrid).ToList();
        if (Backdrop == CoverBackdrop.Photo && string.IsNullOrEmpty(Photo)) Backdrop = CoverBackdrop.Colour;
        if (Backdrop == CoverBackdrop.Artist && string.IsNullOrEmpty(Artwork)) Backdrop = CoverBackdrop.Colour;
        if (Backdrop == CoverBackdrop.Grid && Tiles.Count == 0) Backdrop = CoverBackdrop.Colour;
        return this;
    }

    // The middle of a gradient, through OKLab so two colours meet bright rather than muddy.
    private static uint Mix(uint a, uint b) => MelodayMusic.Core.Artwork.OkLab.Mix(a, b, 0.5);
}

public static partial class CoverGraphics
{
    // Built on first use: the list lives in the other half of this class, and static fields across files start in no set order.
    private static Dictionary<string, CoverGraphic>? _byKey;
    private static Dictionary<string, CoverGraphic> ByKey => _byKey ??= All.ToDictionary(g => g.Key, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Groups => All.Select(g => g.Group).Distinct().ToList();

    public static CoverGraphic? Find(string? key) => key is not null && ByKey.TryGetValue(key, out var g) ? g : null;

    /// <summary>A graphic as a whole SVG document in one colour, outlined or filled.</summary>
    public static string Svg(CoverGraphic graphic, uint colour, bool filled)
    {
        var hex = $"#{colour & 0xFFFFFF:X6}";
        return $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' fill='{(filled ? hex : "none")}' stroke='{hex}' " +
            $"stroke-width='2' stroke-linecap='round' stroke-linejoin='round'>{graphic.Svg}</svg>";
    }
}

/// <summary>The colours a cover can use: the Meloday palette's shades, after a row of neutrals.</summary>
public static class CoverSwatches
{
    public static IReadOnlyList<(string Name, uint Colour)> Neutrals { get; } =
        [("White", 0xFFFFFF), ("Paper", 0xF2EEE6), ("Silver", 0xB8B6B2), ("Graphite", 0x5A5860), ("Ink", 0x1C1B20), ("Black", 0x000000)];

    public static IReadOnlyList<(string Name, uint Colour)> All { get; } =
        Neutrals.Concat(MelodayPalette.Families.SelectMany(f => new[] { ($"{f.Name}, light", f.Lighter), (f.Name, f.Original), ($"{f.Name}, dark", f.Darker) })).ToList();

    public static string NameOf(uint colour) => All.FirstOrDefault(s => s.Colour == colour).Name ?? $"#{colour:X6}";
}

/// <summary>Remembers the design behind each playlist's cover, so it can be changed later rather than started over.</summary>
public sealed class CoverDesignStore(string path)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Converters = { new JsonStringEnumConverter() } };
    private readonly object _gate = new();

    public CoverDesign? Load(string key)
    {
        lock (_gate)
            return Read().TryGetValue(key, out var design) ? design?.Tidy() : null;
    }

    public void Save(string key, CoverDesign design)
    {
        lock (_gate)
        {
            var all = Read();
            all[key] = design;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(all, Json));
            File.Move(temp, path, overwrite: true);
        }
    }

    /// <summary>Photos still used by a saved design; the rest can go.</summary>
    public IReadOnlySet<string> Photos()
    {
        lock (_gate)
            return Read().Values.Select(d => d?.Photo).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private Dictionary<string, CoverDesign> Read()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, CoverDesign>>(File.ReadAllText(path), Json) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
