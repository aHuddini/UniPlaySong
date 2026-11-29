using System;
using System.Windows.Threading;
using UniPlaySong.Common;

namespace UniPlaySong.Audio
{
    // Fullscreen controller rumble for the selected game's own music: a pulse on each bass hit (kick, timpani, bass
    // note) as it is heard, sized against the song's recent strong hits (BassOnsets via BassKickTap, which hears the
    // song before Live Effects); the motor jumps up with a hit and eases off after it. Xbox-type pads (XInputRumble).
    // Quiet when the setting is off, Playnite isn't the active window, or what plays isn't the selected game's music
    // (radio's pick from another game, default music, Spotify, no game selected); silence and quiet passages are quiet
    // by themselves.
    // A timer ticks every 15 ms while the setting is on, every 500 ms (to notice it turning on) while it is off.
    internal sealed class BeatRumbleDriver : IDisposable
    {
        // Tuning
        private const double Release = 0.75;       // per 15 ms tick: how fast the motor eases off after a hit
        private const double LeadSeconds = 0.02;   // apply a pulse this early: the motor takes a moment to spin up

        private readonly Func<UniPlaySongSettings> _settings;
        private readonly Func<bool> _active;
        private readonly Func<string> _gameMusicFolder;
        private readonly FileLogger _log;
        private readonly DispatcherTimer _timer;
        private double _motor;      // the level the motor is at (0-1, before the strength setting)
        private double _sent = -1;  // what XInput was last given
        private string _idle = "off";
        private int _reportTick, _reportHits;
        private double _reportPeak;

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
            var playing = VisualizationDataProvider.Current;
            BassKickTap.Enabled = on;
            BassKickTap.Listen = playing;   // the song being played, not the other one in a crossfade
            _timer.Interval = TimeSpan.FromMilliseconds(on ? 15 : 500);
            string idle = !on ? null
                : _active?.Invoke() != true ? "Playnite not active"
                : !IsGameMusic(playing?.SongPath, _gameMusicFolder?.Invoke()) ? "not the selected game's music"
                : null;
            if (on && idle != _idle) { _idle = idle; _log?.Debug($"[Rumble] {idle ?? "listening"}"); }
            if (!on || idle != null)
            {
                BassKickTap.Clear();
                _motor = 0;
                Send(0);
                return;
            }

            // up at once with a hit, down gradually after it, so a kick is a jolt not a click
            double hit = BassKickTap.TakeHeard(LeadSeconds);
            if (hit > 0) _reportHits++;
            _motor = hit > _motor ? hit : _motor * Release;
            if (_motor < 0.02) _motor = 0;

            _reportPeak = Math.Max(_reportPeak, _motor);
            if (unchecked(Environment.TickCount - _reportTick) >= 5000)
            {
                _log?.Debug($"[Rumble] last 5 s: {_reportHits} hits, peak {_reportPeak:0.00}");
                _reportPeak = 0;
                _reportHits = 0;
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
