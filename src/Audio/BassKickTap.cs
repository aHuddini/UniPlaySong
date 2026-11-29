using System;
using System.Collections.Concurrent;

namespace UniPlaySong.Audio
{
    // The bass of the song being played, for controller rumble. Each song's EffectsChain hands its audio over (Dry)
    // after its speed is set and before Live Effects colour it, so reverb, tremolo, filters and gain don't change what
    // rumbles. This keeps the bass (two one-pole low-passes), measures its energy per hop, finds the hits in it
    // (BassOnsets) and queues each hit's pulse with the output frame it lands on. BeatRumbleDriver applies a pulse
    // when the device has played that frame - when it is heard. Does nothing while Enabled is off. Audio thread for
    // Process; any thread for the rest.
    internal static class BassKickTap
    {
        private const double BassHz = 150;   // the bass band: below this
        private const int Hop = 480;   // song frames per energy step (10 ms at 48 kHz)
        private const int MaxQueued = 128;   // pulses: at most 10 a second, so far more than the device ever has queued

        public static volatile bool Enabled;

        // The song being played (its VisualizationDataProvider), the only one heard: the other song in a crossfade
        // would otherwise feed the hit detector too. Set by BeatRumbleDriver.
        public static volatile object Listen;

        private static readonly ConcurrentQueue<Level> _levels = new ConcurrentQueue<Level>();

        // audio-thread state, carried from song to song (a new format starts it over)
        private static int _channels, _rate;
        private static BassOnsets _onsets = new BassOnsets();
        private static double _low1, _low2, _energy;
        private static int _count;

        internal struct Level
        {
            public OutputClock Clock;
            public long Frame;
            public double Value;
        }

        // song: the source the audio is from; clock: the output it plays through. Called while the clock's device is
        // being handed a block (OutputClock counts it only once its source returns), so FramesSubmitted is where this
        // block starts in the output.
        public static void Process(object song, OutputClock clock, float[] buffer, int offset, int samples, int channels, int rate)
        {
            if (!Enabled || samples <= 0 || song == null || song != Listen || clock == null) return;
            if (channels != _channels || rate != _rate)
            {
                _channels = channels;
                _rate = rate;
                _onsets = new BassOnsets();
                _low1 = _low2 = _energy = 0;
                _count = 0;
            }
            long start = clock.FramesSubmitted;
            // ponytail: the mixer resamples a song that isn't at its rate, reading a little ahead - a few ms off for those
            double toOutput = clock.WaveFormat.SampleRate / (double)rate;
            double a = 1 - Math.Exp(-2 * Math.PI * BassHz / rate);
            int frames = samples / channels;
            for (int f = 0; f < frames; f++)
            {
                int i = offset + f * channels;
                double x = channels > 1 ? (buffer[i] + buffer[i + 1]) * 0.5 : buffer[i];
                _low1 += a * (x - _low1);
                _low2 += a * (_low1 - _low2);
                _energy += _low2 * _low2;
                if (++_count < Hop) continue;
                double pulse = _onsets.Feed(_energy / _count);
                // BassOnsets answers for the hop BassOnsets.LookaheadHops back: the pulse belongs to that hop's frame
                if (pulse > 0 && _levels.Count < MaxQueued)
                    _levels.Enqueue(new Level { Clock = clock, Frame = start + (long)((f - BassOnsets.LookaheadHops * Hop) * toOutput), Value = pulse });
                _energy = 0;
                _count = 0;
            }
        }

        // The pulse being heard now: the strongest one the device has played since the last call (give or take
        // leadSeconds), or -1 when none has come due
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
