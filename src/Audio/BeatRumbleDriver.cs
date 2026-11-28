using System;
using System.Windows.Threading;
using UniPlaySong.Common;

namespace UniPlaySong.Audio
{
    // Fullscreen controller rumble that follows the music's bass as it is heard, wherever music plays (library, details,
    // any page; game songs, Spotify through Live Effects, chiptunes alike). Each tick applies the bass level now being
    // heard (BassKickTap); the motor jumps up with a hit and eases off after it. Xbox-type pads (XInputRumble). Quiet
    // when the setting is off or Playnite isn't the active window; silence is quiet by itself.
    // A timer ticks every 15 ms while the setting is on, every 500 ms (to notice it turning on) while it is off.
    internal sealed class BeatRumbleDriver : IDisposable
    {
        private readonly Func<UniPlaySongSettings> _settings;
        private readonly Func<bool> _active;
        private readonly FileLogger _log;
        private readonly DispatcherTimer _timer;
        private double _motor;      // the level the motor is at (0-1, before the strength setting)
        private double _sent = -1;  // what XInput was last given
        private string _idle = "off";
        private int _reportTick;
        private double _reportPeak;

        // active: one of Playnite's windows is the active one
        public BeatRumbleDriver(Func<UniPlaySongSettings> settings, Func<bool> active, FileLogger log = null)
        {
            _settings = settings;
            _active = active;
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
            string idle = !on ? null : _active?.Invoke() != true ? "Playnite not active" : null;
            if (on && idle != _idle) { _idle = idle; _log?.Debug($"[Rumble] {idle ?? "listening"}"); }
            if (!on || idle != null)
            {
                BassKickTap.Clear();
                _motor = 0;
                Send(0);
                return;
            }

            // Up at once with a hit, down gradually after it, so a kick is a jolt rather than a click
            double heard = BassKickTap.TakeHeard(Constants.RumbleLeadSeconds);
            if (heard >= 0) _motor = heard >= _motor ? heard : Math.Max(heard, _motor * Constants.HapticRelease);
            else _motor *= Constants.HapticRelease;   // nothing new played (paused, between songs): fade out
            if (_motor < 0.02) _motor = 0;

            _reportPeak = Math.Max(_reportPeak, _motor);
            if (unchecked(Environment.TickCount - _reportTick) >= 5000)
            {
                _log?.Debug($"[Rumble] last 5 s: peak {_reportPeak:0.00}");
                _reportPeak = 0;
                _reportTick = Environment.TickCount;
            }
            Send(_motor * Math.Max(0, Math.Min(100, settings.VisualizerBeatRumbleStrength)) / 100.0);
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
