using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // Radio's next pick, with tempo matching on: of the candidates drawn at random, the one closest in tempo (half and
    // double time count as close) with a compatible key. Unknown songs score neutral, so analysed ones aren't favoured.
    [TestFixture]
    public class RadioMatchTests
    {
        private static TempoKey? T(double bpm, int root = 0, bool minor = false) => new TempoKey(bpm, root, minor);

        [Test]
        public void Best_ClosestTempoWins()
        {
            Assert.AreEqual(1, RadioMatch.Best(T(120), new[] { T(90), T(118), T(160) }));
        }

        [Test]
        public void Best_HalfAndDoubleTimeCountAsClose()
        {
            Assert.AreEqual(1, RadioMatch.Best(T(120), new[] { T(100), T(241) }));
        }

        [Test]
        public void Best_IncompatibleKeyLoses_AtEqualTempo()
        {
            // from C major: F# major is far, G major is a fifth away
            Assert.AreEqual(1, RadioMatch.Best(T(120, 0), new[] { T(120, 6), T(120, 7) }));
            // A minor is C major's relative
            Assert.AreEqual(1, RadioMatch.Best(T(120, 0), new[] { T(120, 1), T(120, 9, minor: true) }));
        }

        // Most of the library isn't analysed yet: with nothing known about the song before, it is today's random pick
        [Test]
        public void Best_PreviousUnknown_IsTheFirstCandidate()
        {
            Assert.AreEqual(0, RadioMatch.Best(null, new[] { T(90), T(120), T(121) }));
        }

        [Test]
        public void Best_UnknownCandidate_IsNeutral()
        {
            // the unknown one scores as an average analysed song: it loses to a close in-key one, beats a far clashing one
            Assert.AreEqual(2, RadioMatch.Best(T(120), new[] { T(90), null, T(121) }));
            Assert.AreEqual(1, RadioMatch.Best(T(120), new TempoKey?[] { T(85, 6), null }));
        }

        // Neutral means an average analysed song: an in-key song a third of an octave off beats an unknown one, an
        // off-key one at that tempo doesn't (an unknown song would otherwise win most mixed draws)
        [Test]
        public void Best_UnknownScoresLikeAnAverageAnalysedSong()
        {
            Assert.AreEqual(1, RadioMatch.Best(T(120), new[] { null, T(148) }));
            Assert.AreEqual(0, RadioMatch.Best(T(120), new[] { null, T(148, 6) }));
        }
    }
}
