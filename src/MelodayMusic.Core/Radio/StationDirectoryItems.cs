using MelodayMusic.Core.Artwork;
using MelodayMusic.Core.Models;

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

    public static PagedResult<Station> Page(IReadOnlyList<Station> stations, int start, int size) => new()
    {
        Items = stations.Skip(start).Take(size).ToList(), Offset = start, TotalSize = stations.Count,
    };
}
