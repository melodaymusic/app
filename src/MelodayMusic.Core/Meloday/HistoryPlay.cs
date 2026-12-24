namespace MelodayMusic.Core.Meloday;

public sealed record HistoryPlay(string RatingKey, string? AlbumKey, string? Artist, DateTimeOffset ViewedAt, long? DurationMs = null, int? Year = null, string? ArtistKey = null);

public sealed record AlbumTags(IReadOnlySet<string> Genres, IReadOnlySet<string> Moods, int? Year)
{
    public static AlbumTags Empty { get; } = new(new HashSet<string>(), new HashSet<string>(), null);
}
