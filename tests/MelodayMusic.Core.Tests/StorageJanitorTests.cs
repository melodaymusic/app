using System.Text.RegularExpressions;
using MelodayMusic.Core.Caching;
using Xunit;

namespace MelodayMusic.Core.Tests;

public sealed class StorageJanitorTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "meloday-janitor-" + Guid.NewGuid().ToString("N"));

    public StorageJanitorTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Make(string name, int bytes, DateTime? written = null)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        if (written is { } at) File.SetLastWriteTimeUtc(path, at);
        return path;
    }

    [Fact]
    public void Old_versions_go_and_the_current_one_and_other_files_stay()
    {
        Make("rock-v12.png", 10);
        Make("rock-v13.png", 10);
        Make("index.json", 10);
        var freed = StorageJanitor.RemoveOtherVersions(_folder, new Regex(@"-v(\d+)\.png$"), current: 13);

        Assert.Equal(10, freed);
        Assert.Equal(["index.json", "rock-v13.png"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Trimming_drops_the_oldest_files_first_until_it_fits()
    {
        var now = DateTime.UtcNow;
        Make("a.png", 100, now.AddDays(-3));
        Make("b.png", 100, now.AddDays(-2));
        Make("c.png", 100, now.AddDays(-1));
        var freed = StorageJanitor.TrimToSize(_folder, maxBytes: 150, "*.png");

        Assert.Equal(200, freed);
        Assert.Equal(["c.png"], Directory.GetFiles(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public void Trimming_leaves_subfolders_and_other_patterns_alone()
    {
        Make("a.png", 100);
        Make("keep.json", 100);
        Make(Path.Combine("inner", "b.png"), 100);
        StorageJanitor.TrimToSize(_folder, 0, "*.png");

        Assert.False(File.Exists(Path.Combine(_folder, "a.png")));
        Assert.True(File.Exists(Path.Combine(_folder, "keep.json")));
        Assert.True(File.Exists(Path.Combine(_folder, "inner", "b.png")));
    }

    [Fact]
    public void A_missing_folder_is_fine()
    {
        var missing = Path.Combine(_folder, "nope");
        Assert.Equal(0, StorageJanitor.Bytes(missing));
        Assert.Equal(0, StorageJanitor.TrimToSize(missing, 0));
        Assert.Equal(0, StorageJanitor.RemoveFolder(missing));
    }

    [Fact]
    public void Removing_a_folder_reports_what_it_held()
    {
        Make(Path.Combine("shapes", "x.png"), 40);
        Make(Path.Combine("shapes", "deep", "y.json"), 60);
        Assert.Equal(100, StorageJanitor.RemoveFolder(Path.Combine(_folder, "shapes")));
        Assert.False(Directory.Exists(Path.Combine(_folder, "shapes")));
    }
}
