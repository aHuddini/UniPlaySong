using System.Collections.Generic;
using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // Which song the background analysis takes next: the one playing, then radio's next, skipping songs already
    // analysed and ones that failed this session
    [TestFixture]
    public class SongAnalysisPlanTests
    {
        private static readonly HashSet<string> None = new HashSet<string>();

        [Test]
        public void Next_PlayingFirst_ThenUpNext()
        {
            Assert.AreEqual("a.mp3", SongAnalysisPlan.Next("a.mp3", new[] { "b.mp3" }, p => true, None));
            Assert.AreEqual("b.mp3", SongAnalysisPlan.Next("a.mp3", new[] { "b.mp3" }, p => p != "a.mp3", None));
        }

        [Test]
        public void Next_SkipsFailedAndMissing()
        {
            Assert.AreEqual("b.mp3", SongAnalysisPlan.Next("a.mp3", new[] { "b.mp3" }, p => true, new HashSet<string> { "a.mp3" }));
            Assert.AreEqual("b.mp3", SongAnalysisPlan.Next(null, new[] { "b.mp3" }, p => true, None));
        }

        // The whole Up Next queue, in order: radio matches each queued song to the one before it, so all need tempos
        [Test]
        public void Next_WalksTheWholeUpNextQueueInOrder()
        {
            var upNext = new[] { "b.mp3", "c.mp3", "d.mp3" };
            Assert.AreEqual("c.mp3", SongAnalysisPlan.Next("a.mp3", upNext, p => p == "c.mp3" || p == "d.mp3", None));
        }

        [Test]
        public void Next_NothingWanted_IsNull()
        {
            Assert.IsNull(SongAnalysisPlan.Next("a.mp3", new[] { "b.mp3" }, p => false, None));
            Assert.IsNull(SongAnalysisPlan.Next(null, new string[0], p => true, None));
        }
    }
}
