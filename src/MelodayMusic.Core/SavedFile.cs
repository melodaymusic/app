using System.Text.Json;

namespace MelodayMusic.Core;

/// <summary>A small JSON file that is replaced whole, and never before what it held has been read or copied aside.</summary>
public sealed class SavedFile(string path)
{
    private bool _unread;

    public T? Read<T>(JsonSerializerOptions? options = null) where T : class
    {
        _unread = false;
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), options) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _unread = !FileRecovery.Preserve(path);
            return null;
        }
    }

    public bool Write<T>(T value, JsonSerializerOptions? options = null)
    {
        try
        {
            // The file was locked when it was read, so it still needs its copy.
            if (_unread && !FileRecovery.Preserve(path)) return false;
            _unread = false;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, options));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
