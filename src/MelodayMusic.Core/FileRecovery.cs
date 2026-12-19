namespace MelodayMusic.Core;

/// <summary>Preserves unreadable user data before a later save can replace it.</summary>
public static class FileRecovery
{
    public static void Preserve(string path)
    {
        try
        {
            if (File.Exists(path)) File.Copy(path, path + ".unreadable-" + Guid.NewGuid().ToString("N"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
