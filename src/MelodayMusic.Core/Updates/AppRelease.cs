using System.Text.Json;
using System.Text.RegularExpressions;

namespace MelodayMusic.Core.Updates;

/// <summary>A version of the app published on GitHub, with the installer to get it.</summary>
public sealed partial record AppRelease(Version Version, string Notes, Uri Page, Uri Installer, string FileName, long Size, string Sha256)
{
    public const string LatestUrl = "https://api.github.com/repos/melodaymusic/app/releases/latest";

    private const string Releases = "https://github.com/melodaymusic/app/releases/";
    private const string Digest = "sha256:";

    [GeneratedRegex(@"^MelodayMusic-Setup-[\d.]+-x64\.exe$")]
    private static partial Regex InstallerName();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"^(#+ .*)\n\n+", RegexOptions.Multiline)]
    private static partial Regex HeadingGap();

    public bool IsNewerThan(string current)
    {
        var label = current.Split('+')[0];
        var suffix = label.IndexOf('-');
        var number = suffix < 0 ? label : label[..suffix];
        return Version.TryParse(number, out var installed)
            && (Version > installed || (suffix >= 0 && Version == installed));
    }

    /// <summary>Reads GitHub's answer. Null unless it has an installer from this project's own releases with a checksum to test it against.</summary>
    public static AppRelease? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!Version.TryParse(Text(root, "tag_name")?.TrimStart('v'), out var version)) return null;
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                if (Text(asset, "name") is not { } name || !InstallerName().IsMatch(name)) continue;
                if (Text(asset, "digest") is not { } digest || !digest.StartsWith(Digest, StringComparison.Ordinal) || digest.Length != Digest.Length + 64) continue;
                if (Text(asset, "browser_download_url") is not { } url || !url.StartsWith(Releases, StringComparison.Ordinal)) continue;
                return new AppRelease(version, PlainNotes(Text(root, "body") ?? ""), new Uri($"{Releases}tag/v{version}"), new Uri(url), name,
                    asset.GetProperty("size").GetInt64(), digest[Digest.Length..]);
            }
            return null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return null; }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>What changed, as plain text. The download steps that follow are for people on the website.</summary>
    private static string PlainNotes(string markdown)
    {
        var lines = HeadingGap().Replace(markdown.ReplaceLineEndings("\n"), "$1\n").Split('\n')
            .TakeWhile(l => !l.StartsWith("## Install", StringComparison.OrdinalIgnoreCase));
        return string.Join('\n', lines.Select(line =>
        {
            line = Link().Replace(line, "$1").Replace("**", "").Replace("`", "");
            return line.StartsWith("- ") ? "• " + line[2..] : line.TrimStart('#').TrimStart();
        })).Trim();
    }
}
