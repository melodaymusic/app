namespace MelodayMusic.Core.Playlists;

/// <summary>Keep preferences belong to a server and library, like the saved Plex playlist identities.</summary>
public static class PlaylistKeeps
{
    public static bool Migrate(HashSet<string> keeps, IEnumerable<string> savedKeys, string scope)
    {
        var legacy = keeps.Where(k => !k.Contains('|')).ToList();
        var copies = savedKeys.ToList();
        foreach (var id in legacy)
        {
            var known = copies.Where(k => k.EndsWith("|" + id, StringComparison.Ordinal)).ToList();
            if (known.Count == 0) keeps.Add(scope + "|" + id);
            else keeps.UnionWith(known);
            keeps.Remove(id);
        }
        return legacy.Count > 0;
    }

    public static List<string> InScope(IEnumerable<string> keeps, string scope) => keeps
        .Where(k => k.StartsWith(scope + "|", StringComparison.Ordinal)).Select(k => k[(scope.Length + 1)..]).ToList();
}
