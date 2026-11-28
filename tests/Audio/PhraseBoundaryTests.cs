using System.Linq;
using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // Where the True Crossfade starts on an analysed song: the latest phrase start in the 8 s before the usual point
    // (song end - crossfade - 2 s), else the latest bar start there, else the usual point
    [TestFixture]
    public class PhraseBoundaryTests
    {
        // 200 s song, 9 s crossfade: the usual point is 189 s, the window 181-189 s
        private static SongAnalysis Song(double[] phrases, double[] beats = null, int barPhase = 0) =>
            SongAnalysis.ForTests(beats ?? new double[0], barPhase, phrases);

        [Test]
        public void FirePoint_PicksTheLatestPhraseStartInTheWindow()
        {
            Assert.AreEqual(185, PhraseBoundary.FirePoint(Song(new double[] { 100, 182, 185, 190 }), 200, 9));
        }

        [Test]
        public void FirePoint_FallsBackToABarStart()
        {
            var beats = Enumerable.Range(0, 400).Select(i => i * 0.5).ToArray();   // bar starts where i % 4 == 1: 0.5, 2.5, ...
            Assert.AreEqual(188.5, PhraseBoundary.FirePoint(Song(new double[] { 100 }, beats, barPhase: 1), 200, 9));
        }

        [Test]
        public void FirePoint_NoneInWindow_IsNull()
        {
            Assert.IsNull(PhraseBoundary.FirePoint(Song(new double[] { 100, 175 }), 200, 9));
        }

        [Test]
        public void FirePoint_NeverAfterTheUsualPoint()
        {
            Assert.AreEqual(184, PhraseBoundary.FirePoint(Song(new double[] { 184, 189.5 }), 200, 9));
        }
    }
}
