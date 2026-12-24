using System.Text.RegularExpressions;

namespace MelodayMusic.Core.Caching;

/// <summary>
/// Keeps folders of files Meloday can make again (downloaded artwork, drawn covers) from growing without end.
/// Nothing here touches files that would take real work to rebuild, like song analysis.
/// </summary>
public static class StorageJanitor
{
    /// <summary>
    /// Deletes drawn files from older versions of a drawing. <paramref name="version"/> reads the version out of a file name,
    /// or gives null for files that aren't versioned drawings, which are left alone.
    /// </summary>
    public static long RemoveOtherVersions(string folder, Regex version, int current)
    {
        long freed = 0;
        foreach (var file in Files(folder, SearchOption.TopDirectoryOnly))
        {
            var match = version.Match(file.Name);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out var v) || v == current) continue;
            freed += Delete(file);
        }
        return freed;
    }

    /// <summary>Deletes the oldest files until the folder's files fit in <paramref name="maxBytes"/>.</summary>
    public static long TrimToSize(string folder, long maxBytes, string pattern = "*")
    {
        var files = Files(folder, SearchOption.TopDirectoryOnly, pattern).OrderBy(f => f.LastWriteTimeUtc).ToList();
        var total = files.Sum(f => f.Length);
        long freed = 0;
        foreach (var file in files)
        {
            if (total <= maxBytes) break;
            var gone = Delete(file);
            total -= gone;
            freed += gone;
        }
        return freed;
    }

    /// <summary>Deletes a whole folder an older Meloday made and nothing reads any more.</summary>
    public static long RemoveFolder(string folder)
    {
        var bytes = Bytes(folder);
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return bytes - Bytes(folder);
        }
    }

    public static long Bytes(string folder) => Files(folder, SearchOption.AllDirectories).Sum(f => f.Length);

    private static IEnumerable<FileInfo> Files(string folder, SearchOption depth, string pattern = "*")
    {
        if (!Directory.Exists(folder)) return [];
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = depth == SearchOption.AllDirectories,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            return new DirectoryInfo(folder).EnumerateFiles(pattern, options).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // A file in use (a cover on screen) stays; it goes next time.
    private static long Delete(FileInfo file)
    {
        try
        {
            var length = file.Length;
            file.Delete();
            return length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
