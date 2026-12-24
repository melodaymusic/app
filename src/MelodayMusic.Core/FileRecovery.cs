namespace MelodayMusic.Core;

/// <summary>Preserves unreadable user data before a later save can replace it.</summary>
public static class FileRecovery
{
    /// <returns>False when the file is there but couldn't be copied.</returns>
    public static bool Preserve(string path)
    {
        try
        {
            if (File.Exists(path)) File.Copy(path, path + ".unreadable-" + Guid.NewGuid().ToString("N"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
