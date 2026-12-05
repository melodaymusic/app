using MelodayMusic.Core.Audio;
using MelodayMusic.Core.Models;
using MelodayMusic.Core.Plex;
using MelodayMusic.Core.Services;
using MelodayMusic.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Windows.Networking.Connectivity;
using Windows.System.Power;

namespace MelodayMusic.Services;

public sealed class BackgroundAudioAnalysis : IDisposable
{
    private readonly PlexSession _session;
    private readonly AudioAnalysisService _analysis;
    private readonly MelodayEngine _engine;
    private readonly PlayerService _player;
    private readonly SettingsStore _settings;
    private readonly ILogger<BackgroundAudioAnalysis> _log;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _timer;
    private readonly Queue<Track> _page = new();
    private readonly Dictionary<string, (DateTimeOffset Retry, int Count)> _failed = [];
    private CancellationTokenSource _lifetime = new();
    private string? _scope;
    private int _cursor;
    private bool _reachedEnd;
    private DateTimeOffset _nextSweep;
    private bool _working;
    private bool _disposed;
    private readonly Dictionary<string, (AnalysisNote? Head, AnalysisNote? Tail)> _coverage = [];
    private bool _inventoryWorking;
    private bool _inventoryKnown;
    private int _total;
    private DateTimeOffset _nextInventory;
    public event EventHandler? Changed;
    public AnalysisLibrarySummary Summary { get; private set; } = AnalysisLibrarySummary.Create(0, []);
    public bool InventoryKnown => _inventoryKnown;
    public string Status { get; private set; } = "Waiting for your music library";
    public bool FastMode => _settings.Current.FastAudioAnalysis;

    public void SetFastMode(bool fast)
    {
        if (fast == FastMode) return;
        _settings.Current.FastAudioAnalysis = fast;
        _settings.Save();
        _log.LogInformation("Audio analysis pace: {Mode}", fast ? "Power through" : "Background");
        Changed?.Invoke(this, EventArgs.Empty);
        if (!_working) ScheduleNext();
    }

    public bool Learning => _settings.Current.LearnLibrary;

    // While the listener is away, Power through analyses several songs at once.
    private bool _away;

    private void ScheduleNext()
    {
        if (_disposed) return;
        var fast = FastMode && _session.IsReady && !_player.IsBuffering && HasBackgroundBudget()
            && (_nextSweep <= DateTimeOffset.UtcNow || _analysis.HasPriority);
        var away = fast && Learning && UserPresence.IsAway();
        if (away != _away)
        {
            _away = away;
            _log.LogInformation(away ? "Audio analysis: listener away, analysing {Width} songs at once" : "Audio analysis: back to one song at a time",
                AudioAnalysisService.MaxWidth);
        }
        _analysis.SetWidth(away ? AudioAnalysisService.MaxWidth : 1);
        _timer.Stop();
        _timer.Interval = fast ? TimeSpan.FromMilliseconds(250) : TimeSpan.FromSeconds(10);
        _timer.Start();
    }

    private void Report(string? status = null)
    {
        if (status is not null) Status = status;
        Summary = AnalysisLibrarySummary.FromNotes(_total, _coverage.Values);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public BackgroundAudioAnalysis(PlexSession session, AudioAnalysisService analysis, MelodayEngine engine, PlayerService player, SettingsStore settings,
        ILogger<BackgroundAudioAnalysis> log)
    {
        _session = session; _analysis = analysis; _player = player; _log = log;
        _settings = settings;
        _engine = engine;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _timer = _dispatcher.CreateTimer();
        _timer.IsRepeating = false;
        _timer.Tick += async (_, _) =>
        {
            try { await WorkAsync(); }
            finally { ScheduleNext(); }
        };
        _session.StateChanged += OnSessionChanged;
        _player.PropertyChanged += OnPlayerChanged;
        _analysis.Completed += OnCompleted;
        ScheduleNext();
        OnSessionChanged(this, EventArgs.Empty);
        if (_player.CurrentTrack is { } current) _analysis.RequestPriority([current]);
    }

    private void OnSessionChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(() =>
    {
        var scope = _session.IsReady ? $"{_session.Server?.MachineIdentifier}|{_session.Section?.Key}" : null;
        if (scope == _scope) return;
        _lifetime.Cancel(); _lifetime.Dispose(); _lifetime = new();
        _analysis.ClearPriority();
        _scope = scope; _cursor = 0; _reachedEnd = false; _nextSweep = default; _page.Clear(); _failed.Clear();
        if (scope is not null)
            _analysis.RequestPriority((_player.CurrentTrack is { } current ? new[] { current } : Array.Empty<Track>())
                .Concat(_player.Queue.UpNext.Select(e => e.Track)).Take(10));
        _coverage.Clear(); _total = 0; _inventoryKnown = false; _nextInventory = default;
        Report(scope is null ? "Waiting for your music library" : "Checking saved analysis");
        if (!_working) ScheduleNext();
    });

    private void OnPlayerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerService.CurrentTrack) && _player.CurrentTrack is { } track)
        {
            _analysis.RequestPriority([track]);
            if (FastMode && !_working) ScheduleNext();
        }
    }

    private void OnCompleted(Track track, bool head, AudioAnalysis result)
    {
        var scope = $"{_session.Server?.MachineIdentifier}|{_session.Section?.Key}";
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed || scope != _scope) return;
            Observe(track, head ? result : null, head ? null : result);
            Report();
        });
    }

    private async Task WorkAsync()
    {
        if (_working || _disposed) return;
        if (!_session.IsReady) { Report("Waiting for your music library"); return; }
        if (_player.IsBuffering) { Report("Paused while playback buffers"); return; }
        if (!HasBackgroundBudget()) { Report("Paused for energy saver or a metered connection"); return; }
        if (_session.Client is not { } client || _session.Section is not { } section) return;
        if (!_inventoryWorking && DateTimeOffset.UtcNow >= _nextInventory) _ = InventoryAsync();
        if (_nextSweep > DateTimeOffset.UtcNow && !_analysis.HasPriority)
        {
            Report(_inventoryKnown && _total == 0 ? "Your library has no tracks" : Summary.Complete == _total && (_engine.Count >= _total || !Learning) && _inventoryKnown
                ? "Up to date · watching for new music" : "Waiting to retry remaining tracks");
            return;
        }
        _working = true;
        var ct = _lifetime.Token;
        var jobs = new List<Task>();
        var batch = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            for (var inspected = 0; inspected < 100 && jobs.Count < _analysis.Width && !ct.IsCancellationRequested; inspected++)
            {
                Track? track;
                if (!_analysis.TryPriority(out track))
                {
                    if (!Learning)
                    {
                        if (jobs.Count == 0) Report("Not learning your library · only songs you play are checked for transitions");
                        break;
                    }
                    if (_page.Count == 0)
                    {
                        if (_reachedEnd)
                        {
                            _reachedEnd = false;
                            _nextSweep = DateTimeOffset.UtcNow.AddMinutes(15);
                            break;
                        }
                        var (items, end, unreachable) = await PageAsync(client, section.Key, _cursor, ct);
                        if (ct.IsCancellationRequested || _session.Client != client) break;
                        if (unreachable)
                        {
                            _nextSweep = DateTimeOffset.UtcNow.AddMinutes(2);
                            Report("Library unavailable · retrying automatically");
                            break;
                        }
                        foreach (var t in items) _page.Enqueue(t);
                        _reachedEnd = end;
                        _cursor = _reachedEnd ? 0 : _cursor + SweepPage;
                        if (_page.Count == 0) break;
                    }
                    track = _page.Dequeue();
                }
                if (track is null || !batch.Add(track.RatingKey)) continue;
                if (_failed.TryGetValue(track.RatingKey, out var failure) && failure.Retry > DateTimeOffset.UtcNow) continue;
                if (IsComplete(track) && (_engine.Knows(track) || !Learning)) continue;
                var (_, head, tail, heard) = (await ReadCachedAsync([track], ct))[0];
                if (ct.IsCancellationRequested || _session.Client != client || _player.IsBuffering) break;
                Observe(track, head, tail);
                var (hasHead, hasTail) = (_coverage[track.RatingKey].Head is not null, _coverage[track.RatingKey].Tail is not null);
                if (!heard && Learning) jobs.Add(LearnAsync(track, ct));
                else if (!hasHead || !hasTail) jobs.Add(ListenAsync(track, hasHead, hasTail, ct));
            }
            await Task.WhenAll(jobs);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _log.LogDebug(ex, "Background audio analysis deferred"); Report("Library unavailable · retrying automatically"); }
        finally
        {
            try { await Task.WhenAll(jobs); }
            catch (Exception) { }
            _working = false;
        }
    }

    private const int SweepPage = 100;
    private const int InventoryPage = 500;
    private bool _steppedOver;

    // One page of the library sweep. Plex fails a whole page when a single item in it is broken, and retrying the
    // same page every tick flooded the log, so a failed page is read again in smaller steps and whatever still won't
    // load is stepped over. Those songs are still analysed when they're played.
    private async Task<(List<Track> Items, bool End, bool Unreachable)> PageAsync(PlexServerClient client, string section, int start, CancellationToken ct,
        int size = SweepPage)
    {
        async Task<IReadOnlyList<Track>?> Read(int at, int size)
        {
            try
            {
                using (PlexServerClient.Uncached()) return (await client.GetTracksAsync(section, at, size, "titleSort", ct)).Items;
            }
            catch (PlexException) when (!ct.IsCancellationRequested) { return null; }
        }

        if (await Read(start, size) is { } page) return (page.ToList(), page.Count < size, false);
        var items = new List<Track>();
        var skipped = 0;
        var anyRead = false;
        for (var at = start; at < start + size; at += 10)
        {
            if (await Read(at, 10) is { } chunk)
            {
                anyRead = true;
                items.AddRange(chunk);
                if (chunk.Count < 10) return (items, true, false);
                continue;
            }
            for (var one = at; one < at + 10; one++)
            {
                if (await Read(one, 1) is not { } single) { skipped++; continue; }
                anyRead = true;
                if (single.Count == 0) return (items, true, false);
                items.AddRange(single);
            }
            // Nothing at all would load: Plex is down rather than one song being broken.
            if (!anyRead) return ([], false, true);
        }
        if (skipped > 0)
        {
            _steppedOver = true;
            _log.LogWarning("Background audio analysis: stepped over {Count} songs Plex couldn't list (from position {Start})", skipped, start);
        }
        return (items, false, false);
    }

    private async Task LearnAsync(Track track, CancellationToken ct)
    {
        Report($"Learning the sound of {track.Title}");
        var profile = await _analysis.WarmEngineAsync(track, ct, fast: _away);
        if (ct.IsCancellationRequested) return;
        if (profile is not null) _analysis.RequestPriority([track]);
        else Fail(track);
        Report(profile is null ? _engine.Error ?? "Track unavailable · continuing" : "Analysing your library in the background");
    }

    private async Task ListenAsync(Track track, bool hasHead, bool hasTail, CancellationToken ct)
    {
        Report($"Analysing {track.Title}");
        var analysed = await _analysis.WarmAsync(track, head: !hasHead, ct, fast: _away);
        if (ct.IsCancellationRequested) return;
        if (analysed is null) Fail(track);
        else
        {
            Observe(track, hasHead ? null : analysed, hasHead ? analysed : null);
            if (!hasHead && !hasTail) _analysis.RequestPriority([track]);
        }
        Report(analysed is null ? "Track unavailable · continuing with other music" : "Analysing your library in the background");
    }

    // Back off on unreadable songs: 15 minutes, 2 hours, then a day.
    private void Fail(Track track)
    {
        if (_failed.Count >= 500) _failed.Clear();
        var count = _failed.TryGetValue(track.RatingKey, out var previous) ? previous.Count + 1 : 1;
        var wait = count switch { 1 => TimeSpan.FromMinutes(15), 2 => TimeSpan.FromHours(2), _ => TimeSpan.FromDays(1) };
        _failed[track.RatingKey] = (DateTimeOffset.UtcNow + wait, count);
    }

    private bool IsComplete(Track track) => _coverage.TryGetValue(track.RatingKey, out var known) && known.Head is not null && known.Tail is not null;

    private Task<(Track Track, AudioAnalysis? Head, AudioAnalysis? Tail, bool Heard)[]> ReadCachedAsync(IReadOnlyList<Track> tracks, CancellationToken ct)
    {
        var complete = tracks.Where(IsComplete).Select(t => t.RatingKey).ToHashSet(StringComparer.Ordinal);
        return Task.Run(async () =>
        {
            var found = new (Track, AudioAnalysis?, AudioAnalysis?, bool)[tracks.Count];
            for (var i = 0; i < tracks.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var track = tracks[i];
                var known = complete.Contains(track.RatingKey);
                var head = known ? null : await _analysis.CachedHeadAsync(track).ConfigureAwait(false);
                var tail = known ? null : await _analysis.CachedTailAsync(track).ConfigureAwait(false);
                found[i] = (track, head, tail, await _engine.CachedAsync(track, ct).ConfigureAwait(false) is not null);
            }
            return found;
        }, ct);
    }

    private void Observe(Track track, AudioAnalysis? head, AudioAnalysis? tail)
    {
        _coverage.TryGetValue(track.RatingKey, out var previous);
        _coverage[track.RatingKey] = (head is { } h ? AnalysisNote.Of(h) : previous.Head, tail is { } t ? AnalysisNote.Of(t) : previous.Tail);
    }

    private async Task InventoryAsync()
    {
        if (_session.Client is not { } client || _session.Section is not { } section) return;
        _inventoryWorking = true;
        var ct = _lifetime.Token;
        var seen = new HashSet<string>();
        try
        {
            _steppedOver = false;
            for (var offset = 0; ;)
            {
                var (items, end, unreachable) = await PageAsync(client, section.Key, offset, ct, InventoryPage);
                if (ct.IsCancellationRequested || _session.Client != client) return;
                if (unreachable) throw new PlexException("Plex couldn't list the library");
                var found = await ReadCachedAsync(items, ct);
                if (ct.IsCancellationRequested || _session.Client != client) return;
                foreach (var (track, head, tail, _) in found)
                {
                    seen.Add(track.RatingKey);
                    Observe(track, head, tail);
                }
                _total = Math.Max(_total, seen.Count);
                Report();
                offset += InventoryPage;
                if (end) break;
                await Task.Delay(100, ct);
            }
            // Songs Plex couldn't list are still in the library, so nothing is forgotten on a pass that stepped over some.
            if (!_steppedOver)
            {
                foreach (var removed in _coverage.Keys.Where(k => !seen.Contains(k)).ToArray()) _coverage.Remove(removed);
                _engine.Reconcile(seen, _scope ?? string.Empty);
            }
            _total = seen.Count;
            _inventoryKnown = true;
            Report(_total == 0 ? "Your library has no tracks" : null);
            _log.LogInformation("Audio analysis coverage: {Complete}/{Total} tracks, {Partial} partial, {Percent:0.0}%", Summary.Complete, Summary.Total, Summary.Partial, Summary.Percent);
            _nextInventory = DateTimeOffset.UtcNow.AddMinutes(15);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Audio analysis inventory deferred");
            if (!ct.IsCancellationRequested) { _nextInventory = DateTimeOffset.UtcNow.AddMinutes(1); Report("Library unavailable · retrying automatically"); }
        }
        finally { _inventoryWorking = false; }
    }

    private static bool HasBackgroundBudget()
    {
        try
        {
            if (PowerManager.EnergySaverStatus == EnergySaverStatus.On) return false;
            var cost = NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost();
            return cost is null || !cost.Roaming && !cost.OverDataLimit
                && cost.NetworkCostType is not (NetworkCostType.Fixed or NetworkCostType.Variable);
        }
        catch (Exception) { return false; }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _lifetime.Cancel();
        _session.StateChanged -= OnSessionChanged;
        _player.PropertyChanged -= OnPlayerChanged;
        _analysis.Completed -= OnCompleted;
    }
}
