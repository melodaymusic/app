namespace MelodayMusic.Core.Playback;

public enum VisualizerStyle
{
    Off,
    Bars,
    Halo,
    Sun = 4,
    LyricVideo,
    LyricGlow,

    ProjectMAirhandler = 7,
    ProjectMNeonSpace = 8,
    ProjectMSpiralArtifact = 9,
    ProjectMCosmicDust = 10,
    ProjectMMoltenGlass = 11,

    Pillars = 12,
    Tiles = 15,

    // 3, 16 to 22 and 25 belonged to visualizers that were taken out; they aren't reused.
    LightWall = 23,
    Bloom = 24,
    Daybreak = 26,
    Groove = 27,
    Contour = 28,
    Weave = 29,
    Flock = 30,
    Whirl = 31,
    Strings = 32,
    Maze = 33,
    Billow = 34,
    Blocks = 35,
    Echoes = 36,

    Corona = Halo,
    Radial = Halo,
    Orbs = Sun,
    Ripples = Sun,
}

public static class VisualizerStyles
{
    /// <summary>In the order the menu offers them; the saved numbers never change.</summary>
    public static IReadOnlyList<VisualizerStyle> All { get; } =
    [
        VisualizerStyle.Off, VisualizerStyle.Bars, VisualizerStyle.Halo, VisualizerStyle.Sun,
        VisualizerStyle.Pillars, VisualizerStyle.Tiles,
        VisualizerStyle.LightWall, VisualizerStyle.Bloom,
        VisualizerStyle.Daybreak, VisualizerStyle.Groove, VisualizerStyle.Contour, VisualizerStyle.Weave, VisualizerStyle.Flock,
        VisualizerStyle.Whirl, VisualizerStyle.Strings, VisualizerStyle.Maze, VisualizerStyle.Billow, VisualizerStyle.Blocks, VisualizerStyle.Echoes,
        VisualizerStyle.LyricVideo, VisualizerStyle.LyricGlow,
        VisualizerStyle.ProjectMAirhandler, VisualizerStyle.ProjectMNeonSpace, VisualizerStyle.ProjectMSpiralArtifact,
        VisualizerStyle.ProjectMCosmicDust, VisualizerStyle.ProjectMMoltenGlass,
    ];

    public static bool IsProjectM(VisualizerStyle style) => PresetFile(style) is not null;

    public static string? PresetFile(VisualizerStyle style) => style switch
    {
        VisualizerStyle.ProjectMAirhandler => "Aderrasi - Airhandler (Principle of Sharing).milk",
        VisualizerStyle.ProjectMNeonSpace => "martin - neon space ps2.milk",
        VisualizerStyle.ProjectMSpiralArtifact => "Geiss - Spiral Artifact.milk",
        VisualizerStyle.ProjectMCosmicDust => "Geiss - Cosmic Dust 1.milk",
        VisualizerStyle.ProjectMMoltenGlass => "shifter + Geiss - molten glass wrap.milk",
        _ => null,
    };

    public static string Name(VisualizerStyle style) => style switch
    {
        VisualizerStyle.Off => "Off",
        VisualizerStyle.Bars => "Bars",
        VisualizerStyle.Halo => "Halo",
        VisualizerStyle.Sun => "Sun",
        VisualizerStyle.Pillars => "Pillars",
        VisualizerStyle.Tiles => "Tiles",
        VisualizerStyle.LightWall => "Light Wall",
        VisualizerStyle.Bloom => "Bloom",
        VisualizerStyle.Daybreak => "Daybreak",
        VisualizerStyle.Groove => "Groove",
        VisualizerStyle.Contour => "Contour",
        VisualizerStyle.Weave => "Weave",
        VisualizerStyle.Flock => "Flock",
        VisualizerStyle.Whirl => "Whirl",
        VisualizerStyle.Strings => "Strings",
        VisualizerStyle.Maze => "Maze",
        VisualizerStyle.Billow => "Billow",
        VisualizerStyle.Blocks => "Blocks",
        VisualizerStyle.Echoes => "Echoes",
        VisualizerStyle.LyricVideo => "Lyric Video",
        VisualizerStyle.LyricGlow => "Lyric Glow",
        VisualizerStyle.ProjectMAirhandler => "Airhandler",
        VisualizerStyle.ProjectMNeonSpace => "Neon Space",
        VisualizerStyle.ProjectMSpiralArtifact => "Spiral Artifact",
        VisualizerStyle.ProjectMCosmicDust => "Cosmic Dust",
        VisualizerStyle.ProjectMMoltenGlass => "Molten Glass",
        _ => style.ToString(),
    };

    public static string Description(VisualizerStyle style) => style switch
    {
        VisualizerStyle.Off => "Just the artwork",
        VisualizerStyle.Bars => "Rounded pills for each part of the pitch, swelling from the middle",
        VisualizerStyle.Halo => "The spectrum as spokes round a ring that pulses with the bass",
        VisualizerStyle.Sun => "Meloday's sun: rings that each swell with their own part of the sound",
        VisualizerStyle.Pillars => "Tall rounded columns whose pills slide with each part of the sound",
        VisualizerStyle.Tiles => "A patchwork of nested outlines, each lighting inwards to its own part of the sound, new for every song",
        VisualizerStyle.LightWall => "Columns of lights in the artwork's colours, each rising and falling with its own part of the sound",
        VisualizerStyle.Bloom => "A disc of fine strands that bristles with the sound and changes colour every bar, with the time at its centre",
        VisualizerStyle.Daybreak => "Meloday's sun rising and setting over the length of the song, above hills that move with the sound",
        VisualizerStyle.Groove => "A record that cuts itself as the song plays, so every song leaves its own pattern",
        VisualizerStyle.Contour => "A map whose summits rise with each part of the sound and ripple on the beat",
        VisualizerStyle.Weave => "Woven ribbons that swell with each part of the sound, out from the middle",
        VisualizerStyle.Flock => "Six flocks that each follow a part of the sound and scatter on the beat",
        VisualizerStyle.Whirl => "Discs streaming out along curling arms, each arm swelling with its own part of the sound",
        VisualizerStyle.Strings => "String art that folds into petals and bows with the bass",
        VisualizerStyle.Maze => "Rounded tunnels with light running down them, laid out afresh for every song",
        VisualizerStyle.Billow => "Three plumes of soft discs shaped by the last few seconds of the song",
        VisualizerStyle.Blocks => "A turning square of blocks that the sound lifts from the middle outwards",
        VisualizerStyle.Echoes => "The sound as one bright line, with earlier moments drifting away behind it",
        VisualizerStyle.LyricVideo => "The words as they are sung, over the artist's backdrop, the album and the artists on the track in turn",
        VisualizerStyle.LyricGlow => "The words as they are sung, over a lively gradient of the artwork's colours",
        VisualizerStyle.ProjectMAirhandler => "projectM · Aderrasi's flowing liquid colours",
        VisualizerStyle.ProjectMNeonSpace => "projectM · martin's neon lasers in space",
        VisualizerStyle.ProjectMSpiralArtifact => "projectM · Geiss's spiralling waveform",
        VisualizerStyle.ProjectMCosmicDust => "projectM · Geiss's classic cosmic particle trails",
        VisualizerStyle.ProjectMMoltenGlass => "projectM · shifter and Geiss's molten glass",
        _ => string.Empty,
    };
}
