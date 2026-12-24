using System.Text.RegularExpressions;
using MelodayMusic.Core.Models;

namespace MelodayMusic.Core.Playlists;

/// <summary>
/// When a song came out, for playlists built around years. Plex only knows the album's year, which is wrong for a best-of or a
/// remaster, so those songs have no year here.
/// </summary>
public static partial class ReleaseYears
{
    public static int? Of(Track track) =>
        track.Year is not > 0 || LaterRelease().IsMatch(track.AlbumTitle ?? string.Empty) || LaterVersion().IsMatch(track.Title) ? null : track.Year;

    [GeneratedRegex(@"\b(greatest hits|(very )?best of|the essential|essentials|anthology|remaster(ed)?|reissue|anniversary|box ?set|number ones|the collection|the singles|live (at|in|from|on))\b|[\(\[]live\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LaterRelease();

    [GeneratedRegex(@"\bremaster(ed)?\b|[\(\[]live\b|- live\b|\bre-?recorded\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LaterVersion();
}
