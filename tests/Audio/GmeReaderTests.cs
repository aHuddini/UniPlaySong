using System.Collections.Generic;
using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // A multi-track HES plays its M3U tracks as one stream. Users can't seek it, but Resume still seeks back to the
    // paused position, which has to land in the right track; seeking only inside the current one put 3:00 into
    // track 1's tail.
    [TestFixture]
    public class GmeReaderTests
    {
        private static readonly List<HesTrackEntry> Tracks = new List<HesTrackEntry>
        {
            new HesTrackEntry { TrackIndex = 0, DurationMs = 10000 },
            new HesTrackEntry { TrackIndex = 5, DurationMs = null }, // no length in the M3U: 2.5 min default
            new HesTrackEntry { TrackIndex = 9, DurationMs = 20000 },
        };

        [TestCase(0, 0, 0)]
        [TestCase(9999, 0, 0)]
        [TestCase(10000, 1, 10000)]
        [TestCase(159999, 1, 10000)]
        [TestCase(160000, 2, 160000)]
        [TestCase(999999, 2, 160000)]
        public void HesTrackAt_FindsTheTrackHoldingThePosition(int ms, int expectedIndex, int expectedPriorMs)
        {
            Assert.That(GmeReader.HesTrackAt(Tracks, ms, out int priorMs), Is.EqualTo(expectedIndex));
            Assert.That(priorMs, Is.EqualTo(expectedPriorMs));
        }
    }
}
