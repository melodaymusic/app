using MelodayMusic.Core.Playback;
using MelodayMusic.Core.Settings;
using MelodayMusic.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace MelodayMusic.Core.Tests
{
    public sealed class RoutingEngineTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "meloday-routing-" + Guid.NewGuid());
        private readonly SettingsStore _settings;
        private readonly MediaPlayerEngine _local = new();
        private readonly MixEngine _mixer = new();
        private readonly RoutingEngine _routing;
        public RoutingEngineTests()
        {
            _settings = new SettingsStore(Path.Combine(_folder, "settings.json"), NullLogger<SettingsStore>.Instance);
            _routing = new RoutingEngine(_local, _mixer, _settings);
        }
        private Task<bool> Open() => _routing.OpenAsync(new Uri("https://plex.test/song"), TimeSpan.FromSeconds(12), true, CancellationToken.None);

        [Fact]
        public async Task Routing_between_mixer_cast_and_local_preserves_volume_and_mute()
        {
            _settings.Current.AutoMix = true;
            await Open();
            _routing.Volume = 0.37;
            _routing.IsMuted = true;
            var cast = new CastEngine();
            _routing.Route(cast);
            Assert.Equal(0.37, cast.Volume);
            Assert.True(cast.IsMuted);
            _routing.Volume = 0.61;
            _routing.IsMuted = false;
            _routing.Route(null);
            Assert.Equal(0.61, _routing.Volume);
            Assert.False(_routing.IsMuted);
            _settings.Current.AutoMix = false;
            _settings.Current.Visualizer = VisualizerStyle.Off;
            await Open();
            Assert.Equal(0.61, _local.Volume);
            Assert.False(_local.IsMuted);
            Assert.True(cast.Disposed);
        }

        [Fact]
        public async Task Only_the_active_engine_can_report_end_failure_or_state_and_controls_reach_it()
        {
            _settings.Current.AutoMix = true;
            await Open();
            var ends = 0;
            var failures = 0;
            _routing.MediaEnded += (_, _) => ends++;
            _routing.MediaFailed += (_, _) => failures++;
            _local.End(); _local.Fail();
            Assert.Equal(0, ends); Assert.Equal(0, failures);
            _mixer.End(); _mixer.Fail();
            Assert.Equal(1, ends); Assert.Equal(1, failures);
            _routing.Play(); Assert.Equal(EngineState.Playing, _mixer.State);
            _routing.Pause(); Assert.Equal(EngineState.Paused, _mixer.State);
            _routing.Seek(TimeSpan.FromSeconds(25)); Assert.Equal(TimeSpan.FromSeconds(25), _routing.Position);
            _routing.Route(new CastEngine());
            _mixer.End(); _mixer.Fail();
            Assert.Equal(1, ends); Assert.Equal(1, failures);
        }
        public void Dispose() { _routing.Dispose(); if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }
    }
}

// These stand in for Windows audio endpoints; the production RoutingEngine is compiled unchanged above.
namespace MelodayMusic.Services
{
    public class FakeEndpoint : IPlaybackEngine
    {
        public EngineState State { get; private set; }
        public TimeSpan Position { get; private set; }
        public TimeSpan? NaturalDuration => TimeSpan.FromMinutes(3);
        public bool CanSeek => true;
        public double Volume { get; set; } = 1;
        public bool IsMuted { get; set; }
        public bool Disposed;
        public event EventHandler<EngineState>? StateChanged;
        public event EventHandler? MediaEnded;
        public event EventHandler<string>? MediaFailed;
        public event EventHandler<SystemMediaCommand>? SystemCommand;
        public void End() => MediaEnded?.Invoke(this, EventArgs.Empty);
        public void Fail() => MediaFailed?.Invoke(this, "Unavailable");
        public void Command(SystemMediaCommand command) => SystemCommand?.Invoke(this, command);
        private void Set(EngineState state) { State = state; StateChanged?.Invoke(this, state); }
        public Task<bool> OpenAsync(Uri source, TimeSpan startPosition, bool autoPlay, CancellationToken ct, CrossfadeShape? crossfade = null, double level = 1)
        { Position = startPosition; Set(autoPlay ? EngineState.Playing : EngineState.Paused); return Task.FromResult(true); }
        public void Play() => Set(EngineState.Playing);
        public void Pause() => Set(EngineState.Paused);
        public void Stop() => Set(EngineState.Idle);
        public void Seek(TimeSpan position) => Position = position;
        public void SetLevel(double level) { }
        public void UpdateSystemInfo(NowPlayingInfo? info) { }
        public void SetSystemControls(bool canPrevious, bool canNext) { }
        public void Dispose() => Disposed = true;
    }
    public sealed class MediaPlayerEngine : FakeEndpoint { public void ShowSystemState(EngineState state) { } }
    public sealed class MixEngine : FakeEndpoint { }
    public sealed class CastEngine : FakeEndpoint { public NowPlayingInfo? Info { get; set; } }
}
