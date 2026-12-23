using System.Text.Json;
using MelodayMusic.Core.Lyrics;
using MelodayMusic.Core.Meloday;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Mutes;
using MelodayMusic.Core.Radio;
using MelodayMusic.Core.Taste;
using MelodayMusic.Core.Trends;
using MelodayMusic.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests;

public sealed class SavedStateRecoveryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "meloday-recovery-" + Guid.NewGuid());
    public SavedStateRecoveryTests() => Directory.CreateDirectory(_folder);
    private string PathFor(string file) => Path.Combine(_folder, file);
    private QueueStore Queue() => new(NullLogger<QueueStore>.Instance, PathFor("queue.json"));

    [Fact]
    public async Task Damaged_queue_and_exclusions_are_preserved_before_replacement()
    {
        var damaged = "{broken, recoverable text";
        File.WriteAllText(PathFor("queue.json"), damaged);
        var queue = Queue();
        Assert.Null(queue.Load());
        await queue.SaveAsync(new SavedQueue());
        Assert.Equal(damaged, File.ReadAllText(Directory.GetFiles(_folder, "queue.json.unreadable-*").Single()));
        File.WriteAllText(PathFor("exclusions.json"), damaged);
        new TasteExclusions(PathFor("exclusions.json")).Set("playlist", true);
        Assert.Equal(damaged, File.ReadAllText(Directory.GetFiles(_folder, "exclusions.json.unreadable-*").Single()));
    }

    [Fact]
    public async Task Queue_roundtrip_retains_order_duplicates_position_and_scope_and_failed_write_keeps_previous_data()
    {
        var queue = Queue();
        await queue.SaveAsync(new SavedQueue
        {
            ServerId = "a", SectionKey = "music", CurrentIndex = 1, PositionMs = 45678, Shuffled = true,
            Items = [new Track { RatingKey = "2" }, new Track { RatingKey = "1" }, new Track { RatingKey = "2" }],
            OriginalOrder = [new Track { RatingKey = "1" }, new Track { RatingKey = "2" }, new Track { RatingKey = "2" }]
        });
        var saved = Queue().Load()!;
        Assert.Equal(new[] { "2", "1", "2" }, saved.Items.Select(t => t.RatingKey));
        Assert.Equal(new[] { "1", "2", "2" }, saved.OriginalOrder.Select(t => t.RatingKey));
        Assert.Equal(("a", "music", 1, 45678L, true), (saved.ServerId, saved.SectionKey, saved.CurrentIndex, saved.PositionMs, saved.Shuffled));
        var before = File.ReadAllText(PathFor("queue.json"));
        using (File.Open(PathFor("queue.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            await queue.SaveAsync(new SavedQueue());
        Assert.Equal(before, File.ReadAllText(PathFor("queue.json")));
    }

    [Fact]
    public void A_bad_history_header_does_not_hide_recoverable_plays_or_valid_lines_after_a_damaged_line()
    {
        var path = PathFor("history.jsonl");
        var play = new LoggedPlay(DateTimeOffset.Now, "song", "album", "artist", 120);
        File.WriteAllText(path, "{broken header\n" + JsonSerializer.Serialize(play) + "\n{interrupted line\n" + JsonSerializer.Serialize(play with { Track = "second" }) + "\n");
        var log = new ListeningLog(path);
        Assert.Equal(new[] { "song", "second" }, log.Plays().Select(p => p.Track));
        Assert.Single(Directory.GetFiles(_folder, "history.jsonl.unreadable-*"));
    }

    [Fact]
    public void A_history_file_that_is_locked_at_startup_keeps_its_plays_and_gains_the_new_ones()
    {
        var path = PathFor("history.jsonl");
        var play = new LoggedPlay(DateTimeOffset.Now.AddDays(-1), "old", "album", "artist", 120);
        new ListeningLog(path).Add(play);
        var before = File.ReadAllText(path);
        ListeningLog log;
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            log = new ListeningLog(path);
            log.MergeHistory([play with { Track = "plex", At = play.At.AddYears(-1) }]);
            log.Add(play with { Track = "new", At = DateTimeOffset.Now });
            Assert.False(log.HistoryCounted);
        }
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal(["old", "new"], log.Plays().Select(p => p.Track));
        Assert.Equal(["old", "new"], new ListeningLog(path).Plays().Select(p => p.Track));
    }

    [Fact]
    public void A_play_that_could_not_be_saved_is_saved_with_the_next_one()
    {
        var path = PathFor("history.jsonl");
        var play = new LoggedPlay(DateTimeOffset.Now, "first", "album", "artist", 120);
        var log = new ListeningLog(path);
        log.Add(play);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            log.Add(play with { Track = "second", At = play.At.AddMinutes(3) });
        log.Add(play with { Track = "third", At = play.At.AddMinutes(6) });
        Assert.Equal(["first", "second", "third"], new ListeningLog(path).Plays().Select(p => p.Track));
    }

    public static TheoryData<string, Action<string>> Stores => new()
    {
        { "mutes.json", path => new MuteStore(path).Mute("server", MuteKind.Song, "1", "Song", null, 7) },
        { "feedback.json", path => new StationFeedbackStore(path).Set("station", "1", off: true) },
        { "headliners.json", path => new HeadlinerHistory(path).Record(["artist"], DateTimeOffset.Now) },
        { "dupes.json", path => new DupeStore(path).Add(new("server", new("1", "Song", "Artist", null, null), new("2", "Song", "Artist", null, null), DateTimeOffset.Now)) },
        { "lyric.json", path => new LyricEdits(Path.GetDirectoryName(path)!).Set("lyric", new LyricEdit { OffsetMs = 100 }) },
    };

    [Theory]
    [MemberData(nameof(Stores))]
    public void A_damaged_file_is_copied_aside_before_it_is_replaced(string file, Action<string> save)
    {
        const string damaged = "{broken, recoverable text";
        File.WriteAllText(PathFor(file), damaged);
        save(PathFor(file));
        Assert.Equal(damaged, File.ReadAllText(Directory.GetFiles(_folder, file + ".unreadable-*").Single()));
        Assert.NotEqual(damaged, File.ReadAllText(PathFor(file)));
        Assert.False(File.Exists(PathFor(file) + ".tmp"));
    }

    [Fact]
    public void A_file_that_was_locked_when_read_is_copied_aside_before_it_is_replaced()
    {
        var path = PathFor("saved.json");
        File.WriteAllText(path, "[\"old\"]");
        var file = new SavedFile(path);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(file.Read<List<string>>());
            Assert.False(file.Write(new List<string> { "new" }));
        }
        Assert.Equal("[\"old\"]", File.ReadAllText(path));
        Assert.True(file.Write(new List<string> { "new" }));
        Assert.Equal("[\"old\"]", File.ReadAllText(Directory.GetFiles(_folder, "saved.json.unreadable-*").Single()));
        Assert.Equal(["new"], new SavedFile(path).Read<List<string>>());
    }

    public void Dispose() => Directory.Delete(_folder, true);
}
