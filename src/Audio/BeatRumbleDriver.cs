using System;
using System.Windows.Threading;
using UniPlaySong.Common;

namespace UniPlaySong.Audio
{
    // Fullscreen controller rumble for the selected game's own music: on an analysed song (SongAnalysisCache) a pulse
    // on each beat as it is heard, as strong as the bass then; otherwise the bass itself, as it is heard (chiptunes
    // included). Each tick applies the bass level now being heard (BassKickTap); the motor jumps up with a hit and
    // eases off after it. Xbox-type pads (XInputRumble). Quiet when the setting is off, Playnite isn't the active
    // window, or what plays isn't the selected game's music (radio's pick from another game, default music, Spotify,
    // no game selected); silence is quiet by itself.
    // A timer ticks every 15 ms while the setting is on, every 500 ms (to notice it turning on) while it is off.
    internal sealed class BeatRumbleDriver : IDisposable
    {
        private readonly Func<UniPlaySongSettings> _settings;
        private readonly Func<bool> _active;
        private readonly Func<string> _gameMusicFolder;
        private readonly FileLogger _log;
        private readonly DispatcherTimer _timer;
        private double _motor;      // the level the motor is at (0-1, before the strength setting)
        private double _sent = -1;  // what XInput was last given
        private string _idle = "off";
        private int _reportTick;
        private double _reportPeak;
        private double _lastHeard;     // the latest bass level heard
        private int _beatSong;         // the song _beats belongs to (provider SongId)
        private BeatTimeline _beats;   // its analysed beats, when known
        private int _beatCheckTick;    // when to look in the cache again for a song not analysed yet
        private string _mode;          // "beats" or "bass", for the debug line

        // active: one of Playnite's windows is the active one; gameMusicFolder: the selected game's music folder, or null
        public BeatRumbleDriver(Func<UniPlaySongSettings> settings, Func<bool> active, Func<string> gameMusicFolder, FileLogger log = null)
        {
            _settings = settings;
            _active = active;
            _gameMusicFolder = gameMusicFolder;
            _log = log;
            _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += (s, e) => Tick();
            _timer.Start();
        }

        private void Tick()
        {
            var settings = _settings?.Invoke();
            bool on = settings?.VisualizerBeatRumble == true;
            BassKickTap.Enabled = on;
            _timer.Interval = TimeSpan.FromMilliseconds(on ? 15 : 500);
            var p = VisualizationDataProvider.Current;
            string idle = !on ? null
                : _active?.Invoke() != true ? "Playnite not active"
                : !IsGameMusic(p?.SongPath, _gameMusicFolder?.Invoke()) ? "not the selected game's music"
                : null;
            if (on && idle != _idle) { _idle = idle; _log?.Debug($"[Rumble] {idle ?? "listening"}"); }
            if (!on || idle != null)
            {
                BassKickTap.Clear();
                _motor = 0;
                Send(0);
                return;
            }

            double heard = BassKickTap.TakeHeard(Constants.RumbleLeadSeconds);
            if (heard >= 0) _lastHeard = heard;
            var beats = BeatsFor(p);
            if (beats != null)
            {
                // An analysed song: a pulse on each beat as it is heard, as strong as the bass is at that moment
                double audible = p.SongSeconds;
                var clock = p.Clock;
                if (clock != null) audible -= (clock.FramesSubmitted - clock.FramesPlayed) / (double)clock.WaveFormat.SampleRate;
                // a quiet passage (intro, breakdown, fade-out) stays still even where the beat grid runs through it
                _motor = audible >= 0 && beats.Due(audible) && _lastHeard >= Constants.HapticGate
                    ? Math.Max(_lastHeard, Constants.RumbleBeatFloor)
                    : _motor * Constants.HapticRelease;
            }
            // Otherwise the bass itself: up at once with a hit, down gradually after it, so a kick is a jolt not a click
            else if (heard >= 0) _motor = heard >= _motor ? heard : Math.Max(heard, _motor * Constants.HapticRelease);
            else _motor *= Constants.HapticRelease;   // nothing new played (paused, between songs): fade out
            if (_motor < 0.02) _motor = 0;

            _reportPeak = Math.Max(_reportPeak, _motor);
            if (unchecked(Environment.TickCount - _reportTick) >= 5000)
            {
                _log?.Debug($"[Rumble] last 5 s: peak {_reportPeak:0.00} on {(beats != null ? "analysed beats" : "the bass")}");
                _reportPeak = 0;
                _reportTick = Environment.TickCount;
            }
            Send(_motor * Math.Max(0, Math.Min(100, settings.VisualizerBeatRumbleStrength)) / 100.0);
        }

        // The song heard lives in the selected game's music folder (or below it)
        internal static bool IsGameMusic(string songPath, string gameMusicFolder)
        {
            if (string.IsNullOrEmpty(songPath) || string.IsNullOrEmpty(gameMusicFolder)) return false;
            string folder = gameMusicFolder.TrimEnd('\\', '/') + "\\";
            return songPath.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
        }

        // The playing song's analysed beats, once SongAnalysisCache knows them (the background analysis may take a few
        // seconds after a song starts: looked for again every second); null meanwhile
        private BeatTimeline BeatsFor(VisualizationDataProvider p)
        {
            if (p == null || string.IsNullOrEmpty(p.SongPath)) return null;
            if (p.SongId != _beatSong) { _beatSong = p.SongId; _beats = null; _beatCheckTick = Environment.TickCount; }
            if (_beats == null && unchecked(Environment.TickCount - _beatCheckTick) >= 0)
            {
                _beatCheckTick = Environment.TickCount + 1000;
                if (SongAnalysisCache.TryGetCached(p.SongPath, out var a) && a.Beats.Length > 0) _beats = new BeatTimeline(a.Beats);
                string mode = _beats != null ? "beats" : "bass";
                if (mode != _mode) { _mode = mode; _log?.Debug($"[Rumble] {System.IO.Path.GetFileName(p.SongPath)}: following {(_beats != null ? "its analysed beats" : "the bass")}"); }
            }
            return _beats;
        }

        private void Send(double strength)
        {
            if (Math.Abs(strength - _sent) < 0.02 && !(strength == 0 && _sent != 0)) return;
            XInputRumble.Set(strength, strength * 0.5);
            _sent = strength;
        }

        public void Dispose()
        {
            _timer.Stop();
            BassKickTap.Enabled = false;
            BassKickTap.Clear();
            Send(0);
        }
    }
}
