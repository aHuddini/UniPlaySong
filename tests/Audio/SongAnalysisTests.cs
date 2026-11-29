using System;
using System.IO;
using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // What radio and rumble read from a song's .vab: tempo, beats and bar phase, where phrases start, the key
    [TestFixture]
    public class SongAnalysisTests
    {
        private string _dir;

        [SetUp] public void SetUp() { _dir = Path.Combine(Path.GetTempPath(), "ups_sa_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_dir); }
        [TearDown] public void TearDown() { try { Directory.Delete(_dir, true); } catch { } }

        private string WriteSample(long bytes = 100, long time = 200)
        {
            string path = Path.Combine(_dir, "song.mp3.vab");
            File.WriteAllBytes(path, VabWriter.Build(VabWriterTests.Sample(), bytes, time));
            return path;
        }

        [Test]
        public void Read_RoundTripsWhatVabWriterBuilt()
        {
            var a = SongAnalysis.Read(WriteSample(), 100, 200);
            Assert.AreEqual(120, a.Bpm);
            CollectionAssert.AreEqual(new[] { 0.5, 1.0, 1.5 }, a.Beats);
            Assert.AreEqual(1, a.BarPhase);
            CollectionAssert.AreEqual(new[] { 0.0 }, a.PhraseStarts);
            Assert.AreEqual(9, a.KeyRoot);
            Assert.IsTrue(a.KeyMinor);
        }

        [Test]
        public void Read_StaleOrOtherVersion_IsNull()
        {
            string path = WriteSample();
            Assert.IsNull(SongAnalysis.Read(path, 101, 200));          // the song file changed since
            var bytes = File.ReadAllBytes(path);
            bytes[4] = 99;                                               // another format version
            File.WriteAllBytes(path, bytes);
            Assert.IsNull(SongAnalysis.Read(path, 100, 200));
            Assert.IsNull(SongAnalysis.Read(Path.Combine(_dir, "missing.vab"), 100, 200));
        }

        // A damaged file (a count far past its chunk) reads as no analysis, never an exception
        [Test]
        public void Read_ACountPastTheChunk_IsNull()
        {
            string path = WriteSample();
            var bytes = File.ReadAllBytes(path);
            int beat = System.Text.Encoding.ASCII.GetString(bytes).IndexOf("BEAT");
            BitConverter.GetBytes(0xFFFFFFF0u).CopyTo(bytes, beat + 8 + 8 + 8 + 4);   // tag, length, bpm, period, phase -> count
            File.WriteAllBytes(path, bytes);
            Assert.IsNull(SongAnalysis.Read(path, 100, 200));
        }

        // The UI thread asks the cache only: a miss is "not known yet", never a disk read
        [Test]
        public void TryGetCached_MissIsFalse_WithoutReadingTheDisk()
        {
            Assert.IsFalse(SongAnalysisCache.TryGetCached(Path.Combine(_dir, "never-analysed.mp3"), out var a));
            Assert.IsNull(a);
        }
    }
}
