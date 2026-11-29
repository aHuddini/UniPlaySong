using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // Rumble on an analysed song: each beat fires once as it is heard; a jump forward doesn't fire the beats it skipped,
    // and a seek back plays them again
    [TestFixture]
    public class BeatTimelineTests
    {
        [Test]
        public void Due_EachBeatOnce()
        {
            var t = new BeatTimeline(new[] { 1.0, 1.5, 2.0 });
            Assert.IsFalse(t.Due(0.5));
            Assert.IsTrue(t.Due(1.0));
            Assert.IsFalse(t.Due(1.01));
            Assert.IsTrue(t.Due(1.5));
        }

        [Test]
        public void Due_SkipsLateBeats_AfterAJump()
        {
            var t = new BeatTimeline(new[] { 1.0, 2.0, 3.0, 4.0 });
            Assert.IsTrue(t.Due(1.0));
            Assert.IsFalse(t.Due(3.6));   // past 2.0 and 3.0: nothing late
            Assert.IsTrue(t.Due(4.0));
        }

        [Test]
        public void Due_SeekBackReplays()
        {
            var t = new BeatTimeline(new[] { 1.0, 2.0, 3.0, 4.0 });
            t.Due(1.0);
            t.Due(3.6);
            Assert.IsTrue(t.Due(1.0));
        }
    }
}
