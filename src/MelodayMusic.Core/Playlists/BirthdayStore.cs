using System.Globalization;
using MelodayMusic.Core.Security;

namespace MelodayMusic.Core.Playlists;

/// <summary>
/// Your birthday, for the birthday playlists. It lives in its own file in your profile folder, encrypted to your Windows account,
/// and nowhere else: not in settings.json (which is copied for new Plex Home members), not in logs, and never sent anywhere.
/// </summary>
public sealed class BirthdayStore
{
    private readonly ISecretStore _secret;
    private readonly object _gate = new();
    private DateOnly? _day;
    private bool _loaded;

    public BirthdayStore(ISecretStore secret) => _secret = secret;

    public event EventHandler? Changed;

    public DateOnly? Get()
    {
        lock (_gate)
        {
            if (_loaded) return _day;
            _loaded = true;
            _day = DateOnly.TryParseExact(_secret.Load(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && Valid(day)
                ? day : null;
            return _day;
        }
    }

    /// <summary>Saves a birthday, or forgets it with null.</summary>
    public void Set(DateOnly? day)
    {
        if (day is { } d && !Valid(d)) return;
        lock (_gate)
        {
            if (_loaded && _day == day) return;
            if (day is { } value) _secret.Save(value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            else
            {
                _secret.Clear();
                if (_secret.HasSecret) throw new IOException("The saved birthday could not be removed.");
            }
            _day = day;
            _loaded = true;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static bool Valid(DateOnly day) => day.Year >= 1900 && day <= DateOnly.FromDateTime(DateTime.Today);
}
