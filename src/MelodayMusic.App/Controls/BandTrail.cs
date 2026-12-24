namespace MelodayMusic.Controls;

/// <summary>Each band's level now and over the last few moments, for visuals where the sound travels.</summary>
internal sealed class BandTrail(int count, float seconds)
{
    private const float SampleSeconds = 1 / 60f;

    private readonly BandFollower _sound = new(count);
    private readonly float[] _level = new float[count];
    private readonly float[,] _past = new float[count, (int)(seconds / SampleSeconds) + 3];
    private int _head;
    private float _since;

    public float this[int band] => _level[band];

    public void Update(float[] bands, float dt)
    {
        _sound.Update(bands, count, dt);
        for (var i = 0; i < count; i++)
            _level[i] += (_sound[i] - _level[i]) * (1 - MathF.Exp(-dt / (_sound[i] > _level[i] ? 0.05f : 0.2f)));
        for (_since += dt; _since >= SampleSeconds; _since -= SampleSeconds)
        {
            _head = (_head + 1) % _past.GetLength(1);
            for (var i = 0; i < count; i++) _past[i, _head] = _level[i];
        }
    }

    /// <summary>A band's level some seconds ago, read between samples so that movement glides.</summary>
    public float Ago(int band, float secondsAgo)
    {
        var samples = _past.GetLength(1);
        var at = Math.Clamp((secondsAgo + _since) / SampleSeconds, 0, samples - 2);
        var i = (int)at;
        var newer = _past[band, (_head - i + samples) % samples];
        var older = _past[band, (_head - i - 1 + samples) % samples];
        return newer + (older - newer) * (at - i);
    }
}
