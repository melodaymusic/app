using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace MelodayMusic.Core.Trends;

public sealed record LoggedPlay(
    [property: JsonPropertyName("a")] DateTimeOffset At,
    [property: JsonPropertyName("t")] string Track,
    [property: JsonPropertyName("l")] string? Album,
    [property: JsonPropertyName("r")] string? Artist,
    [property: JsonPropertyName("s")] int Seconds)
{
    [JsonPropertyName("src")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ListenSource Source { get; init; }

    // The playlist a play came from, when it came from one, so lists Meloday makes can leave out plays of themselves.
    [JsonPropertyName("from")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? From { get; init; }

    [JsonPropertyName("e")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Estimated { get; init; }

    // A song started and left before it counted. Kept apart from plays; only skip and finish rates read it.
    [JsonPropertyName("k")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Skipped { get; init; }

    // Whether a counted play was heard through; null for plays from before this was kept and from Plex history.
    [JsonPropertyName("f")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Finished { get; init; }
}

public sealed class ListeningLog
{
    private sealed record Header(
        [property: JsonPropertyName("since")] DateTimeOffset Since,
        [property: JsonPropertyName("history")] bool HistoryCounted);

    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly string? _path;
    private readonly ILogger? _log;
    private readonly object _gate = new();
    private List<LoggedPlay> _plays = [];
    private List<LoggedPlay> _skips = [];
    private Header _header;
    // The file is there but couldn't be opened. Nothing is written until it has been read.
    private bool _unread;
    // Some plays are only in memory, so the next save writes everything.
    private bool _behind;

    public ListeningLog(string? path = null, Func<DateTimeOffset>? clock = null, ILogger<ListeningLog>? log = null)
    {
        _path = path;
        _log = log;
        _header = new Header((clock ?? (() => DateTimeOffset.Now))(), false);
        Load();
    }

    public event EventHandler? Changed;

    public DateTimeOffset Since { get { lock (_gate) return _header.Since; } }
    public bool HistoryCounted { get { lock (_gate) { CatchUp(); return _header.HistoryCounted; } } }
    public int Count { get { lock (_gate) return _plays.Count; } }

    public IReadOnlyList<LoggedPlay> Plays() { lock (_gate) { CatchUp(); return _plays.ToList(); } }

    public IReadOnlyList<LoggedPlay> Skips() { lock (_gate) { CatchUp(); return _skips.ToList(); } }

    public void Add(LoggedPlay play)
    {
        lock (_gate)
        {
            CatchUp();
            var list = play.Skipped ? _skips : _plays;
            var at = list.Count;
            while (at > 0 && list[at - 1].At > play.At) at--;
            list.Insert(at, play);
            if (at == list.Count - 1 && !_behind) Append(play);
            else Rewrite();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MergeHistory(IEnumerable<LoggedPlay> history)
    {
        lock (_gate)
        {
            CatchUp();
            if (_unread || _header.HistoryCounted) return;
            var since = _header.Since;
            _plays = history.Where(p => p.At < since).Concat(_plays).OrderBy(p => p.At).ToList();
            _header = _header with { HistoryCounted = true };
            Rewrite();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // Reads a file that was locked before, and adds the plays heard since to what it held.
    private void CatchUp()
    {
        if (!_unread) return;
        var (plays, skips) = (_plays, _skips);
        Load();
        if (plays.Count + skips.Count == 0) return;
        _plays = _plays.Concat(plays).OrderBy(p => p.At).ToList();
        _skips = _skips.Concat(skips).OrderBy(p => p.At).ToList();
        _behind = true;
        Rewrite();
    }

    private void Load()
    {
        _unread = false;
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            using var reader = new StreamReader(_path);
            if (reader.ReadLine() is { } first)
            {
                try
                {
                    if (JsonSerializer.Deserialize<Header>(first, Options) is { } header) _header = header;
                }
                catch (JsonException) { FileRecovery.Preserve(_path); }
            }
            var plays = new List<LoggedPlay>();
            var skips = new List<LoggedPlay>();
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0) continue;
                try
                {
                    if (JsonSerializer.Deserialize<LoggedPlay>(line, Options) is { Track: not null } play) (play.Skipped ? skips : plays).Add(play);
                }
                catch (JsonException)
                {
                }
            }
            _plays = plays.OrderBy(p => p.At).ToList();
            _skips = skips.OrderBy(p => p.At).ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log?.LogWarning(ex, "The listening log can't be opened yet");
            _unread = true;
            _plays = [];
            _skips = [];
        }
    }

    private void Append(LoggedPlay play)
    {
        if (_path is null || _unread) return;
        try
        {
            if (!File.Exists(_path)) { Rewrite(); return; }
            File.AppendAllText(_path, JsonSerializer.Serialize(play, Options) + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _behind = true;
            _log?.LogWarning(ex, "Could not add to the listening log");
        }
    }

    private void Rewrite()
    {
        if (_path is null || _unread) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            using (var writer = new StreamWriter(temp))
            {
                writer.Write(JsonSerializer.Serialize(_header, Options));
                writer.Write('\n');
                foreach (var play in _plays.Concat(_skips))
                {
                    writer.Write(JsonSerializer.Serialize(play, Options));
                    writer.Write('\n');
                }
            }
            File.Move(temp, _path, overwrite: true);
            _behind = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _behind = true;
            _log?.LogWarning(ex, "Could not save the listening log");
        }
    }
}
