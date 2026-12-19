using System.Text.Json;
using MelodayMusic.Core.Security;

namespace MelodayMusic.Core.Weather;

/// <summary>
/// The place you picked for weather playlists: its name and rough position. It lives in its own file in your profile folder,
/// encrypted to your Windows account, and is only ever sent to the weather service.
/// </summary>
public sealed class LocationStore
{
    private readonly ISecretStore _secret;
    private readonly object _gate = new();
    private Place? _place;
    private bool _loaded;

    public LocationStore(ISecretStore secret) => _secret = secret;

    public event EventHandler? Changed;

    public Place? Get()
    {
        lock (_gate)
        {
            if (_loaded) return _place;
            _loaded = true;
            try
            {
                _place = _secret.Load() is { } json ? JsonSerializer.Deserialize<Place>(json) : null;
                if (_place is { } p) _place = Valid(p) ? Place.Rough(p.Name, p.Latitude, p.Longitude) : null;
            }
            catch (JsonException)
            {
                _place = null;
            }
            return _place;
        }
    }

    /// <summary>Saves a place, rounded to about 10 km, or forgets it with null.</summary>
    public void Set(Place? place)
    {
        if (place is { } p && !Valid(p)) return;
        var rough = place is null ? null : Place.Rough(place.Name, place.Latitude, place.Longitude);
        lock (_gate)
        {
            if (_loaded && _place == rough) return;
            if (rough is null)
            {
                _secret.Clear();
                if (_secret.HasSecret) throw new IOException("The saved location could not be removed.");
            }
            else _secret.Save(JsonSerializer.Serialize(rough));
            _place = rough;
            _loaded = true;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static bool Valid(Place p) =>
        !string.IsNullOrWhiteSpace(p.Name) && p.Latitude is >= -90 and <= 90 && p.Longitude is >= -180 and <= 180;
}
