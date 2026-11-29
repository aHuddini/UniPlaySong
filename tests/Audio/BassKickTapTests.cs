using System;
using NAudio.Wave;
using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // Rumble hears only the song being played, before Live Effects: during a crossfade the other song (here a steady
    // loud bass line) goes through the same output, and must not reach the hit detector between the playing song's
    // blocks - every join would look like a hit
    [TestFixture]
    public class BassKickTapTests
    {
        private const int Rate = 48000;

        // A song as its effects chain hands it on: generated audio, given to the tap the way EffectsChain.Dry does
        private class Song : ISampleProvider
        {
            private readonly bool _kicks;
            private long _frame;
            public OutputClock Clock;
            public Song(bool kicks) { _kicks = kicks; }
            public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1);
            public int Read(float[] buffer, int offset, int count)
            {
                for (int i = 0; i < count; i++, _frame++)
                {
                    // a quiet 60 Hz bed with a loud 60 Hz kick (40 ms) every half second
                    bool kick = _kicks && _frame % (Rate / 2) < Rate / 25;
                    buffer[offset + i] = _kicks ? (float)((kick ? 0.8 : 0.02) * Math.Sin(2 * Math.PI * 60 * _frame / Rate))
                                                : (float)(0.5 * Math.Sin(2 * Math.PI * 50 * _frame / Rate));
                }
                BassKickTap.Process(this, Clock, buffer, offset, count, 1, Rate);
                return count;
            }
        }

        // Both songs into one output, as the mixer does mid-crossfade
        private class Crossfade : ISampleProvider
        {
            private readonly ISampleProvider _a, _b;
            private float[] _scratch = new float[0];
            public Crossfade(ISampleProvider a, ISampleProvider b) { _a = a; _b = b; }
            public WaveFormat WaveFormat => _a.WaveFormat;
            public int Read(float[] buffer, int offset, int count)
            {
                if (_scratch.Length < count) _scratch = new float[count];
                _a.Read(buffer, offset, count);
                _b.Read(_scratch, 0, count);
                for (int i = 0; i < count; i++) buffer[offset + i] += _scratch[i];
                return count;
            }
        }

        [TearDown]
        public void Off()
        {
            BassKickTap.Enabled = false;
            BassKickTap.Listen = null;
            BassKickTap.Clear();
        }

        [Test]
        public void TheOtherSongInACrossfade_DoesNotDrownThePlayingSongsHits()
        {
            var clock = new OutputClock(WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1));
            var playing = new Song(true) { Clock = clock };
            var leaving = new Song(false) { Clock = clock };
            clock.Attach(new Crossfade(playing, leaving), null);   // no device: all submitted counts as played
            BassKickTap.Enabled = true;
            BassKickTap.Listen = playing;

            var block = new float[Rate / 10];
            int hits = 0;
            for (int i = 0; i < 50; i++)   // 5 s
            {
                clock.Read(block, 0, block.Length);
                if (BassKickTap.TakeHeard(0) > 0) hits++;
            }
            // the 7 kicks from 1.5 s (the detector's warm-up) on, and nothing else - not the joins between the songs' blocks
            Assert.That(hits, Is.InRange(6, 8));
        }
    }
}
