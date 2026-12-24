using System.Text.Json;

namespace MelodayMusic.Core.Radio;

public sealed class StationFeedbackStore
{
    public const int MaxPerStation = 2000;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly SavedFile? _file;
    private readonly object _gate = new();
    private Dictionary<string, List<string>> _off = [];
    private bool _loaded;

    public StationFeedbackStore(string? path = null) => _file = path is null ? null : new SavedFile(path);

    private void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        _off = _file?.Read<Dictionary<string, List<string>>>(Json) ?? [];
    }

    private void Save() => _file?.Write(_off, Json);

    public IReadOnlySet<string> Off(string station)
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _off.TryGetValue(station, out var songs) ? songs.ToHashSet(StringComparer.Ordinal) : new HashSet<string>();
        }
    }

    public bool IsOff(string station, string song)
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _off.TryGetValue(station, out var songs) && songs.Contains(song);
        }
    }

    public void Set(string station, string song, bool off)
    {
        lock (_gate)
        {
            EnsureLoaded();
            if (off)
            {
                if (!_off.TryGetValue(station, out var songs)) _off[station] = songs = [];
                if (songs.Contains(song)) return;
                songs.Add(song);
                if (songs.Count > MaxPerStation) songs.RemoveRange(0, songs.Count - MaxPerStation);
            }
            else if (_off.TryGetValue(station, out var songs) && songs.Remove(song))
            {
                if (songs.Count == 0) _off.Remove(station);
            }
            else
            {
                return;
            }
            Save();
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                EnsureLoaded();
                return _off.Values.Sum(s => s.Count);
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            EnsureLoaded();
            if (_off.Count == 0) return;
            _off = [];
            Save();
        }
    }
}
