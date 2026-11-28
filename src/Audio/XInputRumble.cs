using System;
using System.Runtime.InteropServices;

namespace UniPlaySong.Audio
{
    // Sets the rumble motors of every connected Xbox-type controller (XInput). Other pads (a DualSense) rumble only
    // through a layer that presents them as XInput, such as Steam Input or DS4Windows. A missing XInput DLL or an
    // empty slot is ignored. Separate from Playnite's own controller input: this only writes vibration.
    internal static class XInputRumble
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_VIBRATION
        {
            public ushort LeftMotorSpeed;   // the heavy, low-frequency motor
            public ushort RightMotorSpeed;  // the light, high-frequency one
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
        private static extern uint SetState14(uint userIndex, ref XINPUT_VIBRATION vibration);

        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputSetState")]
        private static extern uint SetState910(uint userIndex, ref XINPUT_VIBRATION vibration);

        private static bool _use910;
        private static bool _unavailable;

        // low, high: 0-1
        public static void Set(double low, double high)
        {
            if (_unavailable) return;
            var v = new XINPUT_VIBRATION { LeftMotorSpeed = Speed(low), RightMotorSpeed = Speed(high) };
            for (uint user = 0; user < 4; user++)
            {
                try
                {
                    if (_use910) SetState910(user, ref v); else SetState14(user, ref v);
                }
                catch (DllNotFoundException)
                {
                    if (_use910) { _unavailable = true; return; }
                    _use910 = true;
                    user--;   // retry this slot on the older DLL
                }
                catch (EntryPointNotFoundException) { _unavailable = true; return; }
            }
        }

        private static ushort Speed(double x) => (ushort)(Math.Max(0, Math.Min(1, x)) * ushort.MaxValue);
    }
}
