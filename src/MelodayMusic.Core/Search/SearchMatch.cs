using System.Globalization;
using System.Text;
using MelodayMusic.Core.Models;

namespace MelodayMusic.Core.Search;

public static class SearchMatch
{
    public static IReadOnlyList<T> Rank<T>(IEnumerable<T> items, string query) where T : MediaItem
    {
        var wanted = Key(query);
        if (wanted.Length == 0) return [];
        return items.DistinctBy(i => i.RatingKey).Select(i => (Item: i, Score: Score(Key(i.Title), wanted)))
            .Where(i => i.Score > 0).OrderByDescending(i => i.Score).ThenBy(i => i.Item.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(i => i.Item).ToList();
    }

    private static int Score(string title, string query)
    {
        if (title == query) return 4;
        if (title.EndsWith(" radio", StringComparison.Ordinal) && title[..^6] == query) return 3;
        if (title.StartsWith(query, StringComparison.Ordinal)) return 2;
        return query.Split(' ').All(word => title.Contains(word, StringComparison.Ordinal)) ? 1 : 0;
    }

    private static string Key(string text)
    {
        var words = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) words.Append(char.ToLowerInvariant(c));
            else if (words.Length > 0 && words[^1] != ' ') words.Append(' ');
        }
        return words.ToString().Trim();
    }
}
