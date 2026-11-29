using System.Collections.Generic;
using NUnit.Framework;
using UniPlaySong.Audio;
using UniPlaySong.Common;

namespace UniPlaySong.Tests.Audio
{
    // Controller rumble pulses on the bass hits - kicks, timpani, bass notes - found as they are about to be heard: a
    // pulse per hit, sized against the song's recent strong hits, none for sustained bass or in a quiet passage
    [TestFixture]
    public class BassOnsetsTests
    {
        // Feeds energies hop by hop; the pulses by the hop they belong to (Feed answers OnsetLookaheadHops later)
        private static Dictionary<int, double> Pulses(IList<double> energies)
        {
            var o = new BassOnsets();
            var pulses = new Dictionary<int, double>();
            for (int i = 0; i < energies.Count; i++)
            {
                double v = o.Feed(energies[i]);
                if (v > 0) pulses[i - Constants.OnsetLookaheadHops] = v;
            }
            return pulses;
        }

        // A bass bed of 1 with a hit (kick x size for 3 hops) every 50 hops from hop 200
        private static List<double> Song(int hops, System.Func<int, double> kick)
        {
            var e = new List<double>();
            for (int i = 0; i < hops; i++)
            {
                int beat = (i - 200) / 50, inBeat = (i - 200) % 50;
                e.Add(i >= 200 && inBeat < 3 ? kick(beat) : 1.0);
            }
            return e;
        }

        [Test]
        public void Silence_AndSustainedBass_NoPulse()
        {
            Assert.IsEmpty(Pulses(new double[600]));
            var steady = new List<double>(); for (int i = 0; i < 600; i++) steady.Add(1.0);
            Assert.IsEmpty(Pulses(steady));
        }

        [Test]
        public void EachKick_OnePulse_OnItsHop()
        {
            var pulses = Pulses(Song(700, beat => 10.0));
            for (int hop = 200; hop < 690; hop += 50) Assert.IsTrue(pulses.ContainsKey(hop), $"no pulse for the kick at hop {hop}");
            Assert.AreEqual(10, pulses.Count);
        }

        // Pulses vary with the hit: a soft kick among strong ones is a lighter pulse, not another full one
        [Test]
        public void ASoftKick_ALighterPulse()
        {
            var pulses = Pulses(Song(1000, beat => beat == 12 ? 3.0 : 30.0));
            Assert.AreEqual(1.0, pulses[200 + 11 * 50], 1e-9);
            Assert.Less(pulses[200 + 12 * 50], 0.8);
            Assert.GreaterOrEqual(pulses[200 + 12 * 50], Constants.RumblePulseFloor);
        }

        // A faint rise far below the song's recent loud bass (an intro, a breakdown) stays still
        [Test]
        public void QuietPassage_NoPulse()
        {
            var e = Song(500, beat => 100.0);
            for (int i = 0; i < 300; i++) e.Add(i % 50 < 3 ? 0.002 : 0.0001);   // 40+ dB below the kicks
            var pulses = Pulses(e);
            foreach (var hop in pulses.Keys) Assert.Less(hop, 500, $"pulse at hop {hop}, in the quiet passage");
        }
    }
}
