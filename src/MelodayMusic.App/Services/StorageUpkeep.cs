using System.Text.RegularExpressions;
using MelodayMusic.Core;
using MelodayMusic.Core.Caching;
using MelodayMusic.Core.Settings;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Services;

/// <summary>
/// Keeps Meloday's caches to a sensible size while it runs, not only at start, since people leave it open for days.
/// It clears only what Meloday can fetch or draw again; song analysis, taste and history are never touched.
/// </summary>
public sealed partial class StorageUpkeep
{
    private const long CoversLimit = 150L * 1024 * 1024;
    private static readonly TimeSpan FirstRun = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    private readonly ArtworkCache _artwork;
    private readonly ResponseCache _responses;
    private readonly SettingsStore _settings;
    private readonly ILogger<StorageUpkeep> _log;
    private int _started;

    public StorageUpkeep(ArtworkCache artwork, ResponseCache responses, SettingsStore settings, ILogger<StorageUpkeep> log)
    {
        _artwork = artwork;
        _responses = responses;
        _settings = settings;
        _log = log;
    }

    /// <summary>The caches Meloday can make again, which Clear Cache empties.</summary>
    public static long RebuildableBytes() =>
        StorageJanitor.Bytes(AppPaths.ArtworkCache) + StorageJanitor.Bytes(CoversFolder)
        + StorageJanitor.Bytes(Path.Combine(AppPaths.Root, "cache", "responses"));

    /// <summary>Song analysis, kept through Clear Cache because redoing it takes hours.</summary>
    public static long AnalysisBytes() =>
        StorageJanitor.Bytes(Path.Combine(AppPaths.Cache, "analysis")) + StorageJanitor.Bytes(Path.Combine(AppPaths.Cache, "engine"));

    /// <summary>Empties the drawn covers; they're drawn again as they're needed.</summary>
    public static void ClearCovers()
    {
        StorageJanitor.TrimToSize(CoversFolder, 0, "*.png");
        StorageJanitor.TrimToSize(Path.Combine(AppPaths.ArtworkCache, "essentials"), 0, "*.png");
        StorageJanitor.TrimToSize(Path.Combine(AppPaths.ArtworkCache, "playlists"), 0, "*.png");
    }

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(FirstRun).ConfigureAwait(false);
            using var timer = new PeriodicTimer(Every);
            do Run();
            while (await timer.WaitForNextTickAsync().ConfigureAwait(false));
        });
    }

    private void Run()
    {
        try
        {
            long freed = 0;
            freed += TrimArtwork();
            _responses.TrimDisk();
            freed += StorageJanitor.TrimToSize(CoversFolder, CoversLimit, "*.png");
            freed += RemoveOldDrawings();
            // Covers were once drawn in layers kept here; nothing has read this folder since 0.98.0.
            freed += StorageJanitor.RemoveFolder(Path.Combine(CoversFolder, "shapes"));
            // Lyrics were kept here by song id alone until 0.101.0.
            freed += StorageJanitor.RemoveFolder(Path.Combine(AppPaths.Cache, "lyrics"));
            if (freed > 0) _log.LogInformation("Storage: cleared {Size} of old cached files", Helpers.Format.Bytes(freed));
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Storage upkeep failed");
        }
    }

    private long TrimArtwork()
    {
        var before = _artwork.SizeBytes();
        _artwork.Trim(_settings.Current.ArtworkCacheLimitMb * 1024L * 1024L);
        return Math.Max(0, before - _artwork.SizeBytes());
    }

    // A new drawing version leaves the old files behind, and nothing asks for them again.
    private static long RemoveOldDrawings()
    {
        long freed = 0;
        freed += StorageJanitor.RemoveOtherVersions(Path.Combine(AppPaths.ArtworkCache, "essentials"), LeadingVersion(), EssentialsCover.Version);
        freed += StorageJanitor.RemoveOtherVersions(Path.Combine(AppPaths.ArtworkCache, "playlists"), LeadingVersion(), PlaylistCover.Version);
        freed += StorageJanitor.RemoveOtherVersions(Path.Combine(AppPaths.Shared, "made", "genres"), TrailingVersion(), GenreCoverArt.Version);
        foreach (var root in PersonFolders())
        {
            freed += StorageJanitor.RemoveOtherVersions(Path.Combine(root, "made"), MadeCoverVersion(), MadePlaylistCover.Version);
            freed += StorageJanitor.RemoveOtherVersions(Path.Combine(root, "made", "replay"), TrailingVersion(), ReplayCover.Version);
        }
        return freed;
    }

    private static IEnumerable<string> PersonFolders()
    {
        yield return AppPaths.Shared;
        var profiles = Path.Combine(AppPaths.Shared, "profiles");
        if (!Directory.Exists(profiles)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(profiles)) yield return folder;
    }

    private static string CoversFolder => Path.Combine(AppPaths.Cache, "covers");

    [GeneratedRegex(@"^v(\d+)-[0-9A-F]+\.png$", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingVersion();

    [GeneratedRegex(@"-v(\d+)\.png$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingVersion();

    [GeneratedRegex(@"^cover-.+-v(\d+)\.png$", RegexOptions.IgnoreCase)]
    private static partial Regex MadeCoverVersion();
}
