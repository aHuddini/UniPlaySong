using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace UniPlaySong.Audio
{
    // Writes a song's analysis file exactly as native/visualizer/analysis.h Save does, from the renderer's --analyze
    // JSON, so an analysis made in the background is one the visualizer reads as its own. Header: magic, version, the
    // song file's size and last write; then chunks, each tag + uint32 length + body. Arrays written without a count
    // borrow a sibling's (melF/melS: pad's; clarity: harm's; chordAng/mode/away: chord's; bassConf: bassNote's), so the
    // counts must agree - otherwise nothing is written. Types as the native structs: float, double, int32, int8.
    internal static class VabWriter
    {
        // The file's bytes, or null when the analysis is incomplete or its counts disagree
        public static byte[] Build(SongAnalysisJson a, long sourceBytes, long sourceTime)
        {
            var m = a?.Map; var b = a?.Beats; var l = a?.Layers;
            if (m == null || b == null || l == null) return null;
            int pad = Len(l.Pad), harm = Len(l.Harm), chord = Len(l.Chord), bass = Len(l.BassNote), sec = Len(l.SecStart);
            if (Len(l.MelF) != pad || Len(l.MelS) != pad || Len(l.Clarity) != harm
                || Len(l.ChordAng) != chord || Len(l.Mode) != chord || Len(l.Away) != chord
                || Len(l.BassConf) != bass || Len(l.SecEnd) != sec || Len(l.SecLabel) != sec) return null;

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(VisualizerSongAnalysis.FileMagic);
                w.Write((uint)VisualizerSongAnalysis.AnalysisVersion);
                w.Write(sourceBytes);
                w.Write(sourceTime);

                Chunk(w, "MAP ", c =>
                {
                    c.Write(m.Fr); c.Write(m.Beat); c.Write(m.Offset); c.Write(m.Bpm);
                    int n = Len(m.Section);
                    c.Write((uint)n); Floats(c, m.Section, n);
                    Floats(c, m.Tension, n);                  // resized to the section count, as Save does
                    c.Write((uint)Len(m.Drops)); Doubles(c, m.Drops, Len(m.Drops));
                });
                Chunk(w, "BEAT", c =>
                {
                    c.Write(b.Bpm); c.Write(b.Period); c.Write(b.BarPhase);
                    int n = Len(b.Beats);
                    c.Write((uint)n); Doubles(c, b.Beats, n);
                    Doubles(c, b.Strength, n);                // resized to the beat count, as Save does
                });
                Chunk(w, "LAYR", c =>
                {
                    c.Write(l.Fr);
                    c.Write((uint)pad); Floats(c, l.Pad, pad); Floats(c, l.MelF, pad); Floats(c, l.MelS, pad);
                    c.Write((uint)harm); Floats(c, l.Harm, harm); Floats(c, l.Clarity, harm);
                    c.Write((uint)sec);
                    for (int i = 0; i < sec; i++) { c.Write(l.SecStart[i]); c.Write(l.SecEnd[i]); c.Write((int)l.SecLabel[i]); }
                });
                Chunk(w, "CHRD", c =>
                {
                    c.Write((uint)chord); Bytes(c, l.Chord, chord);
                    Floats(c, l.ChordAng, chord); Floats(c, l.Mode, chord); Floats(c, l.Away, chord);
                    c.Write(l.KeyRoot); c.Write(l.KeyMinor);
                });
                Chunk(w, "BASS", c =>
                {
                    c.Write((uint)bass); Bytes(c, l.BassNote, bass);
                    Floats(c, l.BassConf, bass);
                    c.Write(l.BassHome);
                });
                w.Flush();
                return ms.ToArray();
            }
        }

        // Through a temp file and an atomic replace, so the visualizer (which may be writing the same song's file) never
        // reads half of one. False on any failure; nothing is left behind.
        public static bool Write(string path, SongAnalysisJson a, long sourceBytes, long sourceTime)
        {
            var bytes = Build(a, sourceBytes, sourceTime);
            if (bytes == null) return false;
            string tmp = path + ".bg.tmp";   // not the visualizer's "<file>.tmp": both may write the same song at once
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(tmp, bytes);
                if (!MoveFileEx(tmp, path, MoveFileReplaceExisting | MoveFileWriteThrough)) throw new IOException("replace failed");
                return true;
            }
            catch (Exception)
            {
                try { File.Delete(tmp); } catch { }
                return false;
            }
        }

        private static int Len(double[] v) => v?.Length ?? 0;

        private static void Chunk(BinaryWriter w, string tag, Action<BinaryWriter> body)
        {
            using (var ms = new MemoryStream())
            using (var c = new BinaryWriter(ms))
            {
                body(c);
                c.Flush();
                w.Write(Encoding.ASCII.GetBytes(tag));
                w.Write((uint)ms.Length);
                w.Write(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }

        // n values, as float; a short source is padded with 0
        private static void Floats(BinaryWriter w, double[] v, int n)
        {
            for (int i = 0; i < n; i++) w.Write(v != null && i < v.Length ? (float)v[i] : 0f);
        }

        private static void Doubles(BinaryWriter w, double[] v, int n)
        {
            for (int i = 0; i < n; i++) w.Write(v != null && i < v.Length ? v[i] : 0.0);
        }

        private static void Bytes(BinaryWriter w, double[] v, int n)
        {
            for (int i = 0; i < n; i++) w.Write((sbyte)v[i]);
        }

        private const int MoveFileReplaceExisting = 0x1, MoveFileWriteThrough = 0x8;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existing, string replacement, int flags);
    }
}
