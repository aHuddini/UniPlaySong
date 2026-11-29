using System;
using System.Collections.Generic;
using System.Linq;
using UniPlaySong.Common;

namespace UniPlaySong.Audio
{
    // The bass hits - kicks, timpani, bass notes - for controller rumble, from the bass energy hop by hop (~10 ms). A hit
    // is a rise in dB that is the biggest around it (OnsetLookbackHops before, OnsetLookaheadHops after), clearly above
    // the rises of the last OnsetHistoryHops, and not in a quiet passage. Its pulse is sized against this song's recent
    // strong hits, so a typical strong kick is full and lighter hits are lighter. The look-ahead is free: the output
    // queue plays a block well after BassKickTap sees it. Pure: one energy in, the pulse for the hop
    // OnsetLookaheadHops back out (0 = none).
    internal sealed class BassOnsets
    {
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
            _peak = Math.Max(energy, _peak * Math.Exp(-1.0 / Constants.OnsetPeakHops));

            long c = n - Constants.OnsetLookaheadHops;
            if (c < Constants.OnsetHistoryHops) return 0;
            double rise = _rise[c % Ring];
            if (rise < Constants.OnsetMinRiseDb || c - _lastHit < Constants.OnsetMinGapHops) return 0;
            for (long j = c - Constants.OnsetLookbackHops; j <= n; j++) if (j != c && _rise[j % Ring] > rise) return 0;

            double loud = 0;
            for (long j = c; j <= n; j++) loud = Math.Max(loud, _energy[j % Ring]);
            if (loud < Constants.HapticEnergyFloor || loud < _peak * Constants.OnsetQuietRatio) return 0;

            double mean = 0, spread = 0;
            for (long j = c - Constants.OnsetHistoryHops; j < c; j++) mean += _rise[j % Ring];
            mean /= Constants.OnsetHistoryHops;
            for (long j = c - Constants.OnsetHistoryHops; j < c; j++) spread += (_rise[j % Ring] - mean) * (_rise[j % Ring] - mean);
            spread = Math.Sqrt(spread / Constants.OnsetHistoryHops);
            if (rise <= mean + Constants.OnsetSpread * spread) return 0;

            _lastHit = c;
            double strong = _strong.Count == 0 ? rise : _strong.OrderBy(v => v).ElementAt((int)(_strong.Count * Constants.OnsetStrongPercentile));
            _strong.Add(rise);
            if (_strong.Count > Constants.OnsetStrongCount) _strong.RemoveAt(0);
            return Constants.RumblePulseFloor + (1 - Constants.RumblePulseFloor) * Math.Min(1, rise / strong);
        }
    }
}
