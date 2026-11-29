using System;
using System.Collections.Generic;
using System.IO;
using UniPlaySong.Common;

namespace UniPlaySong.Audio
{
    // A song's tempo and key, from its analysis
    internal struct TempoKey
    {
        public readonly double Bpm;
        public readonly int Root;     // 0-11, C = 0
        public readonly bool Minor;

        public TempoKey(double bpm, int root, bool minor) { Bpm = bpm; Root = root; Minor = minor; }
    }

    // Radio's next pick with "Match tempo and key" on: of candidates drawn at random as usual, the one that follows the
    // previous song best - closest in tempo (half and double time count as close) plus a penalty for a key that clashes
    // (same key, a fifth away, or the relative major/minor sit well). A song with no analysis scores a fixed middle
    // (NeutralScore), so analysed songs aren't systematically preferred or avoided; with nothing known about
    // the previous song the first candidate wins, exactly today's random pick. Pure.
    internal static class RadioMatch
    {
        // Tuning
        internal const int Candidates = 3;         // songs drawn per pick, the best kept (read by MusicPlaybackService)
        private const double KeyWeight = 0.3;      // a clashing key counts as this much tempo distance (octaves)
        private const double NeutralScore = 0.5;   // a song with no analysis scores as an average analysed one:
                                                   // mean tempo gap 0.25 + most key pairs clash (5/6 x 0.3)

        public static int Best(TempoKey? previous, IReadOnlyList<TempoKey?> candidates)
        {
            if (previous == null || candidates == null || candidates.Count < 2) return 0;
            int best = 0;
            double bestScore = double.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                double score = candidates[i] == null ? NeutralScore : Score(previous.Value, candidates[i].Value);
                if (score < bestScore) { bestScore = score; best = i; }
            }
            return best;
        }

        // Tempo distance in octaves, folded so half and double time are close (0-0.5), plus the key penalty
        internal static double Score(TempoKey a, TempoKey b)
        {
            double tempo = 0.5;
            if (a.Bpm > 0 && b.Bpm > 0)
            {
                double d = Math.Log(b.Bpm / a.Bpm, 2);
                tempo = Math.Abs(d - Math.Round(d));
            }
            return tempo + (KeysFit(a, b) ? 0 : KeyWeight);
        }

        private static bool KeysFit(TempoKey a, TempoKey b)
        {
            int up = ((b.Root - a.Root) % 12 + 12) % 12;
            if (a.Minor == b.Minor) return up == 0 || up == 5 || up == 7;
            return a.Minor ? up == 3 : up == 9;   // the relative major is 3 above a minor key; the relative minor 9 above a major
        }
    }

    // Tempo and key of every song with a current analysis, held in memory so radio can match without reading files on
    // the UI thread. Built once in the background at start from the game folders' VisualAnalysis files, then kept up to
    // date as songs are analysed (SongAnalysisCache.Load puts each one here).
    internal static class SongTempoIndex
    {
        private static readonly object _lock = new object();
        private static readonly Dictionary<string, TempoKey> _bySong = new Dictionary<string, TempoKey>(StringComparer.OrdinalIgnoreCase);

        public static bool TryGet(string songPath, out TempoKey tempoKey)
        {
            tempoKey = default(TempoKey);
            if (string.IsNullOrEmpty(songPath)) return false;
            lock (_lock) return _bySong.TryGetValue(songPath, out tempoKey);
        }

        public static void Remove(string songPath)
        {
            if (string.IsNullOrEmpty(songPath)) return;
            lock (_lock) _bySong.Remove(songPath);
        }

        public static void Put(string songPath, SongAnalysis a)
        {
            if (string.IsNullOrEmpty(songPath) || a == null) return;
            lock (_lock) _bySong[songPath] = new TempoKey(a.Bpm, a.KeyRoot, a.KeyMinor);
        }

        // Background: every game's VisualAnalysis\<song>.vab that is current for its song. Analyses of music outside the
        // game folders are named by a hash of the song's path, so those join only as they are analysed or played.
        public static void Build(string gamesFolder)
        {
            try
            {
                if (string.IsNullOrEmpty(gamesFolder) || !Directory.Exists(gamesFolder)) return;
                foreach (var gameDir in Directory.EnumerateDirectories(gamesFolder))
                {
                    string analyses = Path.Combine(gameDir, Constants.VisualAnalysisFolderName);
                    if (!Directory.Exists(analyses)) continue;
                    foreach (var vab in Directory.EnumerateFiles(analyses, "*.vab"))
                    {
                        try   // one bad file skips that song, not the rest of the library
                        {
                            string song = Path.Combine(gameDir, Path.GetFileNameWithoutExtension(vab));
                            var info = new FileInfo(song);
                            if (!info.Exists) continue;
                            Put(song, SongAnalysis.Read(vab, info.Length, info.LastWriteTimeUtc.ToFileTimeUtc()));
                        }
                        catch (Exception) { }
                    }
                }
            }
            catch (Exception) { /* an unreadable folder: those songs just aren't matched */ }
        }
    }
}
