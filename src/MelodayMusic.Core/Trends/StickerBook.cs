using System.Globalization;

namespace MelodayMusic.Core.Trends;

// The moment a sticker was earned, what you did, and the songs, albums or artists that did it.
public sealed record StickerUnlock(DateTimeOffset At, string Description, StickerEvidence Evidence)
{
    public string When => At.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture);
}

// How close you've come to a sticker you haven't earned. Fraction runs from 0 to 1 for a bar; null when the sticker
// is a single moment with nothing to count towards.
public sealed record StickerProgress(double? Fraction, string Text);

// One sticker: earned once and kept, or still to earn with how close you've come.
public sealed record StickerRecord(BadgeInfo Info, StickerUnlock? Unlock, StickerProgress? Progress)
{
    public bool Earned => Unlock is not null;
}

public sealed record StickerBook(IReadOnlyList<StickerRecord> Records)
{
    public static readonly StickerBook Empty = new([]);
    public int Earned => Records.Count(r => r.Earned);
}
