using MelodayMusic.Core.Artwork;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;

namespace MelodayMusic.Core.Radio;

public static class StationDirectoryItems
{
    public static IReadOnlyList<Station> FromTags(StationKind kind, IEnumerable<TagItem> tags)
    {
        var families = MelodayPalette.Families;
        return tags.Where(t => !t.Title.Equals("ArtistPopular", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(t.FilterValue))
            .DistinctBy(t => t.FilterValue)
            .OrderByDescending(t => t.Count ?? 0).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select((t, i) => new Station
            {
                RatingKey = $"station:local:{kind.ToString().ToLowerInvariant()}/{t.FilterValue}",
                Title = t.Title + " Radio",
                StationKind = kind,
                Tag = t.FilterValue,
                IsLocal = true,
                Colour = families[(i * 7 + 3) % families.Count].Name,
            }).ToList();
    }

    // For places that show several lists together: one that can't load is left out, and the rest still show.
    public static async Task<IReadOnlyList<Station>> OrEmptyAsync(Task<IReadOnlyList<Station>> load)
    {
        try { return await load.ConfigureAwait(false); }
        catch (PlexException ex) when (ex is not PlexUnauthorizedException) { return []; }
    }

    public static PagedResult<Station> Page(IReadOnlyList<Station> stations, int start, int size) => new()
    {
        Items = stations.Skip(start).Take(size).ToList(), Offset = start, TotalSize = stations.Count,
    };
}
