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
            Assert.AreEqual("a.mp3", SongAnalysisPlan.Next("a.mp3", "b.mp3", p => true, None));
            Assert.AreEqual("b.mp3", SongAnalysisPlan.Next("a.mp3", "b.mp3", p => p != "a.mp3", None));
        }

        [Test]
        public void Next_SkipsFailedAndMissing()
        {
            Assert.AreEqual("b.mp3", SongAnalysisPlan.Next("a.mp3", "b.mp3", p => true, new HashSet<string> { "a.mp3" }));
            Assert.AreEqual("b.mp3", SongAnalysisPlan.Next(null, "b.mp3", p => true, None));
        }

        [Test]
        public void Next_NothingWanted_IsNull()
        {
            Assert.IsNull(SongAnalysisPlan.Next("a.mp3", "b.mp3", p => false, None));
            Assert.IsNull(SongAnalysisPlan.Next(null, null, p => true, None));
        }
    }
}
