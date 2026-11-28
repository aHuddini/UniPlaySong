using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // Controller rumble follows the song's bass as it is heard: a hit (a jump above the recent average) jolts the pad,
    // sustained bass is at most a faint hum, quiet is nothing
    [TestFixture]
    public class BassHapticsTests
    {
        private const double Hop = 0.01;   // seconds per energy value

        [Test]
        public void Silence_IsNothing()
        {
            var h = new BassHaptics();
            for (int i = 0; i < 300; i++) Assert.AreEqual(0, h.Feed(0, Hop));
        }

        [Test]
        public void SustainedBass_IsAtMostAFaintHum()
        {
            var h = new BassHaptics();
            double last = 0;
            for (int i = 0; i < 300; i++) last = h.Feed(1.0, Hop);
            Assert.LessOrEqual(last, 0.2);
        }

        [Test]
        public void AHit_JoltsThePad_ThenItSettles()
        {
            var h = new BassHaptics();
            for (int i = 0; i < 300; i++) h.Feed(1.0, Hop);
            Assert.GreaterOrEqual(h.Feed(6.0, Hop), 0.7);       // the kick
            double after = 0;
            for (int i = 0; i < 30; i++) after = h.Feed(1.0, Hop);
            Assert.LessOrEqual(after, 0.1);                      // back to quiet between hits
        }

        // A loud song and a quiet one feel alike: hits are measured against the song's own loud parts
        [Test]
        public void Loudness_IsRelativeToTheSong()
        {
            var quiet = new BassHaptics();
            var loud = new BassHaptics();
            for (int i = 0; i < 300; i++) { quiet.Feed(0.01, Hop); loud.Feed(1.0, Hop); }
            Assert.AreEqual(loud.Feed(6.0, Hop), quiet.Feed(0.06, Hop), 0.05);
        }
    }
}
