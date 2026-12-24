using System.Security.Cryptography;
using System.Text;

namespace MelodayMusic.Core.Caching;

public static class CacheFile
{
    /// <summary>A file name for something kept from a server. Ids can hold any characters, and two servers can use the same one.</summary>
    public static string Name(string? server, string id) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{server?.Length ?? 0}:{server}{id}")))[..32];
}
