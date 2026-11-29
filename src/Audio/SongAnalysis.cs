using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace UniPlaySong.Audio
{
    // What radio and rumble need from a song's analysis file (.vab, native/visualizer/analysis.h): tempo, the beats and
    // which beat of each four is the bar's first, where phrases (layer sections) start, and the key. Read once per song
    // off the UI thread and kept in SongAnalysisCache.
    internal sealed class SongAnalysis
    {
        public double Bpm { get; private set; }
        public double[] Beats { get; private set; } = new double[0];
        public int BarPhase { get; private set; }
        public double[] PhraseStarts { get; private set; } = new double[0];   // ascending, seconds
        public int KeyRoot { get; private set; }                               // 0-11, C = 0
        public bool KeyMinor { get; private set; }

        internal static SongAnalysis ForTests(double[] beats, int barPhase, double[] phraseStarts, double bpm = 120, int keyRoot = 0, bool keyMinor = false)
            => new SongAnalysis { Beats = beats, BarPhase = barPhase, PhraseStarts = phraseStarts, Bpm = bpm, KeyRoot = keyRoot, KeyMinor = keyMinor };

        // Null when the file is missing, from another version, for another state of the song, or malformed
        public static SongAnalysis Read(string vabPath, long sourceBytes, long sourceTime)
        {
            try
            {
                if (!File.Exists(vabPath)) return null;
                using (var r = new BinaryReader(File.OpenRead(vabPath)))
                {
                    var s = r.BaseStream;
                    if (s.Length < 24 || r.ReadUInt32() != VisualizerSongAnalysis.FileMagic
                        || r.ReadUInt32() != VisualizerSongAnalysis.AnalysisVersion
                        || r.ReadInt64() != sourceBytes || r.ReadInt64() != sourceTime) return null;
                    var a = new SongAnalysis();
                    bool beats = false;
                    while (s.Position + 8 <= s.Length)
                    {
                        string tag = Encoding.ASCII.GetString(r.ReadBytes(4));
                        long end = s.Position + 4 + r.ReadUInt32();
                        if (end > s.Length) return null;
                        switch (tag)
                        {
                            case "BEAT":
                                a.Bpm = r.ReadDouble(); r.ReadDouble(); a.BarPhase = ((r.ReadInt32() % 4) + 4) % 4;
                                uint beatCount = r.ReadUInt32();
                                if (beatCount > (end - s.Position) / 16) return null;   // times + strengths must fit
                                a.Beats = Doubles(r, (int)beatCount);
                                beats = true;
                                break;
                            case "LAYR":
                                r.ReadDouble();
                                long pad = r.ReadUInt32(); s.Position += 3L * pad * 4;        // pad, melF, melS
                                long harm = r.ReadUInt32(); s.Position += 2L * harm * 4;      // harm, clarity
                                long sections = r.ReadUInt32();
                                if (s.Position > end || sections > (end - s.Position) / 20) return null;
                                var starts = new List<double>((int)sections);
                                for (long i = 0; i < sections; i++) { starts.Add(r.ReadDouble()); r.ReadDouble(); r.ReadInt32(); }
                                starts.Sort();
                                a.PhraseStarts = starts.ToArray();
                                break;
                            case "CHRD":
                                long chords = r.ReadUInt32(); s.Position += chords + 3L * chords * 4;   // chord, chordAng/mode/away
                                if (s.Position + 8 > end) return null;
                                a.KeyRoot = ((r.ReadInt32() % 12) + 12) % 12;
                                a.KeyMinor = r.ReadInt32() != 0;
                                break;
                        }
                        s.Position = end;
                    }
                    return beats ? a : null;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }   // a malformed count
            catch (OverflowException) { }
            return null;
        }

        private static double[] Doubles(BinaryReader r, int n)
        {
            var v = new double[n];
            for (int i = 0; i < n; i++) v[i] = r.ReadDouble();
            return v;
        }
    }

    // The analyses of the songs that matter now (the playing one, the next ones), so the UI thread can ask without
    // touching the disk. Filled off the UI thread by SongAnalysisQueue (Load); read anywhere (TryGetCached).
    internal static class SongAnalysisCache
    {
        private const int Capacity = 16;   // analyses kept in memory (the playing song and those queued)
        private static readonly object _lock = new object();
        private static readonly Dictionary<string, SongAnalysis> _byPath = new Dictionary<string, SongAnalysis>(StringComparer.OrdinalIgnoreCase);
        private static Queue<string> _order = new Queue<string>();

        // Where analyses of music outside the game folders live (VisualizerSongAnalysis.AnalysisPath). Set at start.
        public static string OtherMusicFolder { get; set; }

        // No disk access: false when this song's analysis isn't known (yet)
        public static bool TryGetCached(string songPath, out SongAnalysis analysis)
        {
            analysis = null;
            if (string.IsNullOrEmpty(songPath)) return false;
            lock (_lock) return _byPath.TryGetValue(songPath, out analysis);
        }

        // Off the UI thread: reads the song's current analysis, if any, and keeps it. Null when there is none: then any
        // analysis kept from before the song changed is dropped too, and one written later is picked up.
        public static SongAnalysis Load(string songPath)
        {
            try
            {
                var info = new FileInfo(songPath);
                if (!info.Exists) return null;
                var a = SongAnalysis.Read(VisualizerSongAnalysis.AnalysisPath(songPath, OtherMusicFolder ?? string.Empty),
                    info.Length, info.LastWriteTimeUtc.ToFileTimeUtc());
                if (a == null) { Forget(songPath); return null; }
                SongTempoIndex.Put(songPath, a);
                lock (_lock)
                {
                    if (!_byPath.ContainsKey(songPath)) _order.Enqueue(songPath);
                    _byPath[songPath] = a;
                    while (_order.Count > Capacity) _byPath.Remove(_order.Dequeue());
                }
                return a;
            }
            catch (Exception) { return null; }
        }

        // The song changed since its analysis: its old beats, phrases and tempo no longer fit it
        public static void Forget(string songPath)
        {
            if (string.IsNullOrEmpty(songPath)) return;
            SongTempoIndex.Remove(songPath);
            lock (_lock)
            {
                if (!_byPath.Remove(songPath)) return;
                _order = new Queue<string>(_order.Where(p => !string.Equals(p, songPath, StringComparison.OrdinalIgnoreCase)));
            }
        }
    }
}
