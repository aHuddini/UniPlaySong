using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // The visualizer's per-song analysis file, written from the renderer's --analyze JSON: the layout of
    // native/visualizer/analysis.h Save, so the visualizer reads what UniPlaySong analysed in the background
    [TestFixture]
    public class VabWriterTests
    {
        internal static SongAnalysisJson Sample() => new SongAnalysisJson
        {
            Map = new SongAnalysisJson.MapPart
            {
                Fr = 46.875, Beat = 0.5, Offset = 0.25, Bpm = 120,
                Section = new double[] { 0, 1 }, Tension = new double[] { 0.5 },   // tension short: padded to 2
                Drops = new double[] { 12.5 }
            },
            Beats = new SongAnalysisJson.BeatsPart
            {
                Bpm = 120, Period = 0.5, BarPhase = 1,
                Beats = new[] { 0.5, 1.0, 1.5 }, Strength = new[] { 0.9, 0.4, 1.1 }
            },
            Layers = new SongAnalysisJson.LayersPart
            {
                Fr = 23.4375,
                Pad = new double[] { 0.1, 0.2 }, MelF = new double[] { 220, 330 }, MelS = new double[] { 0.3, 0.4 },
                Harm = new double[] { 0.6 }, Clarity = new double[] { 0.7 },
                SecStart = new[] { 0.0 }, SecEnd = new[] { 30.0 }, SecLabel = new double[] { 2 },
                Chord = new double[] { 3, -1 }, ChordAng = new double[] { 0.1, 0.2 }, Mode = new double[] { 1, 0 }, Away = new double[] { 0, 0.5 },
                BassNote = new double[] { 40, -1 }, BassConf = new double[] { 0.8, 0 },
                KeyRoot = 9, KeyMinor = 1, BassHome = 45
            }
        };

        [Test]
        public void Build_LaysOutHeaderAndChunksInSaveOrder()
        {
            var bytes = VabWriter.Build(Sample(), 100, 200);
            using (var r = new BinaryReader(new MemoryStream(bytes)))
            {
                Assert.AreEqual(0x31415655u, r.ReadUInt32());
                Assert.AreEqual((uint)VisualizerSongAnalysis.AnalysisVersion, r.ReadUInt32());
                Assert.AreEqual(100L, r.ReadInt64());
                Assert.AreEqual(200L, r.ReadInt64());

                var tags = new List<string>();
                var bodies = new Dictionary<string, byte[]>();
                while (r.BaseStream.Position < r.BaseStream.Length)
                {
                    string tag = Encoding.ASCII.GetString(r.ReadBytes(4));
                    uint len = r.ReadUInt32();
                    tags.Add(tag);
                    bodies[tag] = r.ReadBytes((int)len);
                    Assert.AreEqual((int)len, bodies[tag].Length, tag);
                }
                CollectionAssert.AreEqual(new[] { "MAP ", "BEAT", "LAYR", "CHRD", "BASS" }, tags);

                // MAP: 4 doubles, then 2 sections and 2 tensions (the short one padded with 0), then 1 drop
                Assert.AreEqual(4 * 8 + 4 + 2 * 4 + 2 * 4 + 4 + 8, bodies["MAP "].Length);

                using (var b = new BinaryReader(new MemoryStream(bodies["BEAT"])))
                {
                    Assert.AreEqual(120.0, b.ReadDouble());
                    Assert.AreEqual(0.5, b.ReadDouble());
                    Assert.AreEqual(1, b.ReadInt32());
                    Assert.AreEqual(3u, b.ReadUInt32());
                    CollectionAssert.AreEqual(new[] { 0.5, 1.0, 1.5 }, new[] { b.ReadDouble(), b.ReadDouble(), b.ReadDouble() });
                    CollectionAssert.AreEqual(new[] { 0.9, 0.4, 1.1 }, new[] { b.ReadDouble(), b.ReadDouble(), b.ReadDouble() });
                }
                using (var c = new BinaryReader(new MemoryStream(bodies["CHRD"])))
                {
                    Assert.AreEqual(2u, c.ReadUInt32());
                    Assert.AreEqual((sbyte)3, c.ReadSByte());
                    Assert.AreEqual((sbyte)-1, c.ReadSByte());
                    c.BaseStream.Position += 3 * 2 * 4;   // chordAng, mode, away
                    Assert.AreEqual(9, c.ReadInt32());
                    Assert.AreEqual(1, c.ReadInt32());
                    Assert.AreEqual(c.BaseStream.Length, c.BaseStream.Position);
                }
            }
        }

        [Test]
        public void Build_RefusesMismatchedSiblingCounts()
        {
            var a = Sample();
            a.Layers.MelF = new double[] { 220 };   // pad has 2
            Assert.IsNull(VabWriter.Build(a, 100, 200));
        }

        [Test]
        public void Write_GoesThroughATempFile_AndLeavesNoneBehind()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ups_vab_" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "song.mp3.vab");
            try
            {
                Assert.IsTrue(VabWriter.Write(path, Sample(), 100, 200));
                CollectionAssert.AreEqual(VabWriter.Build(Sample(), 100, 200), File.ReadAllBytes(path));
                Assert.IsFalse(File.Exists(path + ".tmp"));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        // The visualizer writes the same song's file through "<file>.tmp" at the same moment; ours must not collide
        [Test]
        public void Write_SucceedsWhileTheVisualizersTempFileIsInUse()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ups_vab_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "song.mp3.vab");
            try
            {
                using (new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
                    Assert.IsTrue(VabWriter.Write(path, Sample(), 100, 200));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Test]
        public void Parse_ReadsTheRenderersJson()
        {
            const string json = "{\"map\":{\"frames\":3,\"fr\":46.875,\"beat\":0.5,\"offset\":0.25,\"bpm\":120,\n"
                + "\"section\":[0,1],\n\"tension\":[0.5,0.25],\n\"drops\":[12.5]\n},"
                + "\"beats\":{\"bpm\":121,\"fr\":93.75,\"period\":0.49,\"barPhase\":2,\n\"beats\":[0.5],\n\"strength\":[0.9],\n\"env\":[1,2]\n},"
                + "\"layers\":{\"fr\":23.4375,\n\"pad\":[0.1],\n\"melF\":[220],\n\"melS\":[0.3],\n\"harm\":[0.6],\n\"clarity\":[0.7],\n"
                + "\"secStart\":[0],\n\"secEnd\":[30],\n\"secLabel\":[2],\n\"chord\":[3],\n\"chordConf\":[0.5],\n\"chordAng\":[0.1],\n"
                + "\"mode\":[1],\n\"away\":[0],\n\"bassNote\":[40],\n\"bassConf\":[0.8],\n\"keyRoot\":9,\"keyMinor\":1,\"bassHome\":45\n}}\n";
            var a = SongAnalysisJson.Parse(json);
            Assert.AreEqual(121, a.Beats.Bpm);
            Assert.AreEqual(2, a.Beats.BarPhase);
            Assert.AreEqual(9, a.Layers.KeyRoot);
            Assert.AreEqual(1, a.Layers.KeyMinor);
            CollectionAssert.AreEqual(new[] { 0.5, 0.25 }, a.Map.Tension);
        }
    }
}
