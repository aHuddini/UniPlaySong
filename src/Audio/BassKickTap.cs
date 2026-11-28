using System;
using System.Collections.Concurrent;
using UniPlaySong.Common;

namespace UniPlaySong.Audio
{
    // The bass of what UniPlaySong is about to play, for controller rumble. OutputClock hands every block it gives the
    // device; this keeps the bass (two one-pole low-passes), measures its energy per hop, turns it into a rumble level
    // (BassHaptics) and queues it with the device frame it lands on. BeatRumbleDriver applies each level when the
    // device has played that frame - when it is heard. Does nothing while Enabled is off. Audio thread for Process; any
    // thread for the rest.
    internal static class BassKickTap
    {
        private const int Hop = 480;   // frames per level (10 ms at 48 kHz)
        private const int MaxQueued = 128;   // ~1.3 s of levels: more than the device ever has queued

        public static volatile bool Enabled;

        private static readonly ConcurrentQueue<Level> _levels = new ConcurrentQueue<Level>();

        // audio-thread state, for the one clock currently playing
        private static OutputClock _clock;
        private static BassHaptics _haptics = new BassHaptics();
        private static double _low1, _low2, _energy;
        private static int _count;

        internal struct Level
        {
            public OutputClock Clock;
            public long Frame;
            public double Value;
        }

        public static void Process(OutputClock clock, long startFrame, float[] buffer, int offset, int samples)
        {
            if (!Enabled || samples <= 0) return;
            int channels = clock.WaveFormat.Channels, rate = clock.WaveFormat.SampleRate;
            if (clock != _clock)
            {
                _clock = clock;
                _haptics = new BassHaptics();
                _low1 = _low2 = _energy = 0;
                _count = 0;
            }
            double a = 1 - Math.Exp(-2 * Math.PI * Constants.HapticBassHz / rate);
            int frames = samples / channels;
            for (int f = 0; f < frames; f++)
            {
                int i = offset + f * channels;
                double x = channels > 1 ? (buffer[i] + buffer[i + 1]) * 0.5 : buffer[i];
                _low1 += a * (x - _low1);
                _low2 += a * (_low1 - _low2);
                _energy += _low2 * _low2;
                if (++_count < Hop) continue;
                double value = _haptics.Feed(_energy / _count, _count / (double)rate);
                if (_levels.Count < MaxQueued) _levels.Enqueue(new Level { Clock = clock, Frame = startFrame + f, Value = value });
                _energy = 0;
                _count = 0;
            }
        }

        // The level being heard now: the latest one the device has played (give or take leadSeconds), or -1 when none
        // has come due since the last call
        public static double TakeHeard(double leadSeconds)
        {
            double heard = -1;
            while (_levels.TryPeek(out var level))
            {
                if (level.Frame > level.Clock.FramesPlayed + (long)(leadSeconds * level.Clock.WaveFormat.SampleRate)) break;
                _levels.TryDequeue(out _);
                heard = Math.Max(heard, level.Value);
            }
            return heard;
        }

        public static void Clear()
        {
            while (_levels.TryDequeue(out _)) { }
        }
    }
}
