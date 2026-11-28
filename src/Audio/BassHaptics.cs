using System;
using UniPlaySong.Common;

namespace UniPlaySong.Audio
{
    // How hard the controller should rumble for the bass right now, from its energy hop by hop: mostly the HIT - how far
    // the bass jumps above its recent average, so a kick jolts the pad and sustained bass doesn't - plus a little of the
    // level itself, all measured against the song's own recent peak so loud and quiet songs feel alike. Quiet is
    // nothing. Pure: an energy and the hop's length in, 0-1 out.
    internal sealed class BassHaptics
    {
        private double _average = -1;
        private double _peak;

        public double Feed(double energy, double hopSeconds)
        {
            if (_average < 0) { _average = energy; _peak = energy; }
            _peak = Math.Max(energy, _peak * Math.Exp(-hopSeconds / Constants.HapticPeakSeconds));
            double scale = Math.Max(_peak, Constants.HapticEnergyFloor);
            double hit = Math.Max(0, energy - _average * Constants.HapticHitMargin) / scale;
            double level = energy / scale;
            _average += (energy - _average) * (1 - Math.Exp(-hopSeconds / Constants.HapticAverageSeconds));

            if (energy < Constants.HapticEnergyFloor) return 0;
            double v = Constants.HapticHitWeight * Math.Min(1, hit * Constants.HapticHitGain)
                     + (1 - Constants.HapticHitWeight) * level;
            return v < Constants.HapticGate ? 0 : Math.Min(1, v);
        }
    }
}
