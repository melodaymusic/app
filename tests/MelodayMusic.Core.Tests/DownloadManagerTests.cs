using System.Net;
using System.Text;
using System.Text.Json;
using MelodayMusic.Core.Caching;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests;

public sealed class DownloadManagerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "meloday-download-" + Guid.NewGuid().ToString("N"));
    private readonly AudioServer _audio = new();
    private PlexServerClient? _client;
    private readonly DownloadManager _downloads;
    public DownloadManagerTests()
    {
        Directory.CreateDirectory(_folder);
        _client = Client("a");
        _downloads = NewManager();
    }
    private DownloadManager NewManager() => new(_folder, () => _client, new HttpClient(_audio), _ => false, NullLogger<DownloadManager>.Instance);
    private static PlexServerClient Client(string id)
    {
        var http = new PlexHttp(new HttpClient(), new PlexClientIdentity("test", "1", "test", "test"), NullLogger<PlexHttp>.Instance);
        return new(http, new PlexServer { MachineIdentifier = id, AccessToken = "token-" + id },
            new ServerConnection { Uri = new Uri($"https://{id}.test/") }, new ResponseCache());
    }
    private static Track Song(string key) => new() { RatingKey = key, Title = key, Media = new AudioMediaInfo { PartKey = $"/audio/{key}.mp3", Codec = "mp3" } };
    private async Task DownloadAsync(params Track[] tracks)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Finished(int _, int __) => done.TrySetResult();
        _downloads.Finished += Finished;
        try { _downloads.Download(tracks); await done.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
        finally { _downloads.Finished -= Finished; }
    }
    [Fact]
    public async Task Identical_rating_keys_have_separate_files_lookup_and_removal_on_each_server()
    {
        var song = Song("123");
        await DownloadAsync(song);
        var first = _downloads.LocalUri(song)!;
        _client = Client("b");
        Assert.False(_downloads.IsDownloaded("123"));
        Assert.Null(_downloads.LocalUri(Song("123")));
        Assert.Equal(first, _downloads.LocalUri(song));
        Assert.Empty(_downloads.Tracks);
        song = Song("123");
        await DownloadAsync(song);
        var second = _downloads.LocalUri(song)!;
        Assert.NotEqual(first, second);
        Assert.Equal("a.test", File.ReadAllText(first.LocalPath));
        Assert.Equal("b.test", File.ReadAllText(second.LocalPath));
        await _downloads.RemoveAsync(["123"]);
        Assert.False(File.Exists(second.LocalPath));
        Assert.True(File.Exists(first.LocalPath));
        _client = Client("a");
        Assert.True(NewManager().IsDownloaded("123"));
    }
    [Fact]
    public async Task Switching_servers_while_waiting_keeps_the_source_client_and_pending_identity()
    {
        _audio.Block = true;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _downloads.Finished += (_, _) => finished.TrySetResult();
        _downloads.Download([Song("1"), Song("2")]);
        await _audio.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _client = Client("b");
        _downloads.Download([Song("2")]);
        Assert.Equal(3, _downloads.Remaining);
        _audio.Release.TrySetResult();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(new[] { "a.test", "a.test", "b.test" }, _audio.Hosts);
        Assert.Equal("b.test", File.ReadAllText(_downloads.LocalUri(Song("2"))!.LocalPath));
        _client = Client("a");
        Assert.Equal(2, _downloads.Count);
        Assert.Equal("a.test", File.ReadAllText(_downloads.LocalUri(Song("2"))!.LocalPath));
    }
    [Fact]
    public async Task Legacy_known_files_migrate_in_place_and_unknown_identity_and_orphans_are_preserved()
    {
        File.WriteAllText(Path.Combine(_folder, "123.mp3"), "original");
        File.WriteAllText(Path.Combine(_folder, "unknown.mp3"), "unidentified");
        File.WriteAllText(Path.Combine(_folder, "orphan.mp3"), "recoverable");
        File.WriteAllText(Path.Combine(_folder, "index.json"), JsonSerializer.Serialize(new[] {
            new DownloadedTrack { Track = Song("123"), FileName = "123.mp3", ServerId = "a" },
            new DownloadedTrack { Track = Song("456"), FileName = "unknown.mp3" }
        }));
        var migrated = NewManager();
        Assert.Equal("original", File.ReadAllText(migrated.LocalUri(Song("123"))!.LocalPath));
        Assert.False(migrated.IsDownloaded("456"));
        Assert.Single(migrated.Tracks);
        _client = Client("b");
        Assert.Null(migrated.LocalUri(Song("123")));
        await migrated.RemoveAsync(["123"]);
        Assert.True(File.Exists(Path.Combine(_folder, "123.mp3")));
        Assert.True(File.Exists(Path.Combine(_folder, "unknown.mp3")));
        Assert.True(File.Exists(Path.Combine(_folder, "orphan.mp3")));
        Assert.Equal(2, JsonSerializer.Deserialize<List<DownloadedTrack>>(File.ReadAllText(Path.Combine(_folder, "index.json")))!.Count);
    }
    [Fact]
    public void Damaged_index_does_not_delete_recoverable_audio()
    {
        File.WriteAllText(Path.Combine(_folder, "index.json"), "{broken");
        File.WriteAllText(Path.Combine(_folder, "123.mp3"), "recoverable");
        Assert.Empty(NewManager().Tracks);
        Assert.True(File.Exists(Path.Combine(_folder, "123.mp3")));
    }

    [Fact]
    public async Task Track_provenance_survives_restart_and_a_stale_page_cannot_download_from_a_different_server()
    {
        var original = Song("123");
        await DownloadAsync(original);
        _client = Client("b");
        var reloaded = NewManager();
        Assert.NotNull(reloaded.LocalUri(original));
        Assert.Null(reloaded.LocalUri(Song("123")));
        reloaded.Download([original]);
        Assert.Equal(0, reloaded.Remaining);
        await reloaded.RemoveTracksAsync([original]);
        _client = Client("a");
        Assert.Empty(NewManager().Tracks);
    }

    [Fact]
    public async Task Ambiguous_legacy_files_are_not_played_as_either_server_and_removal_preserves_other_references()
    {
        File.WriteAllText(Path.Combine(_folder, "123.mp3"), "unknown source");
        File.WriteAllText(Path.Combine(_folder, "index.json"), JsonSerializer.Serialize(new[] {
            new DownloadedTrack { Track = Song("123"), FileName = "123.mp3", ServerId = "a" },
            new DownloadedTrack { Track = Song("123"), FileName = "123.mp3", ServerId = "b" }
        }));
        var manager = NewManager();
        Assert.Null(manager.LocalUri(Song("123")));
        Assert.Empty(manager.Tracks);
        _client = Client("b");
        Assert.Null(manager.LocalUri(Song("123")));
        await manager.RemoveAsync(["123"]);
        Assert.True(File.Exists(Path.Combine(_folder, "123.mp3")));
        _client = Client("a");
        Assert.Null(NewManager().LocalUri(Song("123")));
    }

    [Fact]
    public void A_partly_damaged_index_preserves_the_original_and_loads_valid_records()
    {
        File.WriteAllText(Path.Combine(_folder, "123.mp3"), "audio");
        var valid = JsonSerializer.Serialize(new DownloadedTrack { Track = Song("123"), FileName = "123.mp3", ServerId = "a" });
        File.WriteAllText(Path.Combine(_folder, "index.json"), "[null,{\"Track\":null,\"FileName\":\"bad.mp3\"}," + valid + "]");
        Assert.Single(NewManager().Tracks);
        Assert.Single(Directory.GetFiles(_folder, "index.json.unreadable-*"));
    }
    public void Dispose() => Directory.Delete(_folder, true);
    [Fact]
    public async Task A_song_without_a_file_on_the_server_is_converted_by_it()
    {
        var song = new Track { RatingKey = "5", Title = "5", Media = new AudioMediaInfo { PartKey = "https://other.test/5.flac", Codec = "flac" } };
        await DownloadAsync(song);
        Assert.Equal(["a.test"], _audio.Hosts);
        Assert.Equal(".mp3", Path.GetExtension(_downloads.LocalUri(song)!.LocalPath));
    }

    private sealed class AudioServer : HttpMessageHandler
    {
        public bool Block;
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> Hosts = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Hosts.Add(request.RequestUri!.Host);
            Started.TrySetResult();
            if (Block) await Release.Task.WaitAsync(ct);
            return new(HttpStatusCode.OK) { Content = new StringContent(request.RequestUri.Host, Encoding.UTF8) };
        }
    }
}
