using UniPlaySong.Common;

namespace UniPlaySong.Audio
{
    // Where the True Crossfade should start on an analysed song, so it begins as a phrase ends instead of mid-phrase.
    // The usual point is the last moment a crossfade still fits (song end - crossfade - CrossfadeMarginSeconds); this
    // looks back up to PhraseWindowSeconds from there for the latest phrase start, else the latest bar start (the beat
    // the bar begins on). Null: nothing in the window, use the usual point. Pure.
    internal static class PhraseBoundary
    {
        public static double? FirePoint(SongAnalysis a, double songSeconds, double crossfadeSeconds)
        {
            if (a == null) return null;
            double latest = songSeconds - crossfadeSeconds - Constants.CrossfadeMarginSeconds;
            double earliest = latest - Constants.PhraseWindowSeconds;
            if (latest <= 0) return null;

            double? best = null;
            foreach (var t in a.PhraseStarts)
                if (t >= earliest && t <= latest) best = t;   // ascending: the last match is the latest
            if (best != null) return best;

            for (int i = a.Beats.Length - 1; i >= 0; i--)
            {
                double t = a.Beats[i];
                if (t < earliest) break;
                if (t <= latest && i % 4 == a.BarPhase) return t;
            }
            return null;
        }
    }
}
