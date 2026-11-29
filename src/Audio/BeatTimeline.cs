using System;
using UniPlaySong.Common;

namespace UniPlaySong.Audio
{
    // An analysed song's beats, fired once each as they are heard (for controller rumble), a little early so the
    // motor's spin-up lands on the beat. A beat noticed later than RumbleLateSeconds is skipped rather than fired late;
    // a seek - back, or a jump forward - re-finds the place instead of firing every beat it passed. Pure.
    internal sealed class BeatTimeline
    {
        private readonly double[] _beats;
        private int _next;
        private double _last = double.NaN;

        public BeatTimeline(double[] beats) { _beats = beats ?? new double[0]; }

        public bool Due(double audible)
        {
            if (double.IsNaN(_last) || audible < _last - Constants.RumbleSeekBackSeconds || audible > _last + Constants.RumbleJumpSeconds)
            {
                int i = Array.BinarySearch(_beats, audible - Constants.RumbleLateSeconds);
                _next = i >= 0 ? i : ~i;
            }
            _last = audible;

            bool due = false;
            while (_next < _beats.Length && _beats[_next] <= audible + Constants.RumbleLeadSeconds)
            {
                if (audible - _beats[_next] <= Constants.RumbleLateSeconds) due = true;
                _next++;
            }
            return due;
        }
    }
}
