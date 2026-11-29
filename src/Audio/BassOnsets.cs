using System;
using System.Collections.Generic;
using System.Linq;

namespace UniPlaySong.Audio
{
    // The bass hits - kicks, timpani, bass notes - for controller rumble, from the bass energy hop by hop (~10 ms). A hit
    // is a rise in dB that is the biggest around it (LookbackHops before, LookaheadHops after), clearly above
    // the rises of the last HistoryHops, and not in a quiet passage. Its pulse is sized against this song's recent
    // strong hits, so a typical strong kick is full and lighter hits are lighter. The look-ahead is free: the output
    // queue plays a block well after BassKickTap sees it. Pure: one energy in, the pulse for the hop
    // LookaheadHops back out (0 = none).
    internal sealed class BassOnsets
    {
        // Tuning. Hops are BassKickTap's ~10 ms energy steps. Tuned offline against bass onsets found from whole songs:
        // precision ~0.97, recall ~0.89 across 8 library songs, against ~0.65 / ~0.10 for the analysed beat grid.
        internal const int LookaheadHops = 3;          // a hit must be the biggest rise this far after it...
        private const int LookbackHops = 6;            // ...and this far before it
        private const int HistoryHops = 150;           // and clearly above the rises of the last 1.5 s:
        private const double Spread = 1.5;             // their mean + this many standard deviations
        private const double MinRiseDb = 2;            // and at least this big
        private const int MinGapHops = 10;             // hits closer than 100 ms are one hit
        private const double EnergyFloor = 1e-6;       // quieter than this is silence
        private const int PeakHops = 1000;             // the song's loud bass fades over ~10 s, for...
        private const double QuietRatio = 1e-3;        // ...a quiet passage: 30 dB below it, no hits
        private const int StrongCount = 32;            // a hit's pulse is sized against the last this many hits':
        private const double StrongPercentile = 0.8;   // this percentile is a full pulse
        internal const double PulseFloor = 0.3;        // the lightest pulse a hit gives

        private const int Ring = 256;   // hops kept: more than history + look-around
        private readonly double[] _db = new double[Ring], _rise = new double[Ring], _energy = new double[Ring];
        private readonly List<double> _strong = new List<double>();   // recent hits' rises
        private long _n;
        private long _lastHit = long.MinValue / 2;
        private double _peak;

        public double Feed(double energy)
        {
            long n = _n++;
            int at = (int)(n % Ring);
            double db = 10 * Math.Log10(energy + 1e-10);
            double before = n == 0 ? db : double.MinValue;   // the rise: above the loudest of the last 3 hops
            for (long k = Math.Max(0, n - 3); k < n; k++) before = Math.Max(before, _db[k % Ring]);
            _db[at] = db;
            _energy[at] = energy;
            _rise[at] = Math.Max(0, db - before);
            _peak = Math.Max(energy, _peak * Math.Exp(-1.0 / PeakHops));

            long c = n - LookaheadHops;
            if (c < HistoryHops) return 0;
            double rise = _rise[c % Ring];
            if (rise < MinRiseDb || c - _lastHit < MinGapHops) return 0;
            for (long j = c - LookbackHops; j <= n; j++) if (j != c && _rise[j % Ring] > rise) return 0;

            double loud = 0;
            for (long j = c; j <= n; j++) loud = Math.Max(loud, _energy[j % Ring]);
            if (loud < EnergyFloor || loud < _peak * QuietRatio) return 0;

            double mean = 0, spread = 0;
            for (long j = c - HistoryHops; j < c; j++) mean += _rise[j % Ring];
            mean /= HistoryHops;
            for (long j = c - HistoryHops; j < c; j++) spread += (_rise[j % Ring] - mean) * (_rise[j % Ring] - mean);
            spread = Math.Sqrt(spread / HistoryHops);
            if (rise <= mean + Spread * spread) return 0;

            _lastHit = c;
            double strong = _strong.Count == 0 ? rise : _strong.OrderBy(v => v).ElementAt((int)(_strong.Count * StrongPercentile));
            _strong.Add(rise);
            if (_strong.Count > StrongCount) _strong.RemoveAt(0);
            return PulseFloor + (1 - PulseFloor) * Math.Min(1, rise / strong);
        }
    }
}
