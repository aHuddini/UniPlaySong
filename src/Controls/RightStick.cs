using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using Playnite.SDK;
using Playnite.SDK.Events;

namespace UniPlaySong.Controls
{
    // The right stick's analog position, for seeking. Playnite SDK 6.18 added GetConnectedControllers2() with analog
    // values; UPS builds against an older SDK so it keeps loading on older Playnite, so this finds the method at run
    // time. On a Playnite without it, TryCreate returns null and seeking is mouse-only.
    internal sealed class RightStick
    {
        private readonly IPlayniteAPI _api;
        private readonly MethodInfo _getControllers;
        private readonly PropertyInfo _analogState;
        private readonly ControllerInput _x, _y;
        private readonly Action<string> _log;
        private readonly List<(short X, short Y)> _sticks = new List<(short X, short Y)>(); // reused: read every 16 ms
        private int _loggedPads = -1, _loggedSticks = -1;
        private string _loggedError;

        private RightStick(IPlayniteAPI api, MethodInfo getControllers, PropertyInfo analogState, ControllerInput x, ControllerInput y, Action<string> log)
        {
            _api = api; _getControllers = getControllers; _analogState = analogState; _x = x; _y = y; _log = log;
        }

        // Looked up on the interface, not the API object's class: an explicit interface implementation has no public
        // method of that name on the class. `why` says what's missing when it returns null; `log` hears how many
        // controllers are found, each time that changes.
        public static RightStick TryCreate(IPlayniteAPI api, out string why, Action<string> log = null)
        {
            why = null;
            try
            {
                var method = typeof(IPlayniteAPI).GetMethod("GetConnectedControllers2", Type.EmptyTypes);
                if (api == null) { why = "no API"; return null; }
                if (method == null) { why = "this Playnite has no GetConnectedControllers2 (SDK before 6.18)"; return null; }
                var gamepad = method.ReturnType.IsGenericType ? method.ReturnType.GetGenericArguments()[0] : null;
                var analog = gamepad?.GetProperty("AnalogInputState");
                if (analog == null) { why = "controllers report no AnalogInputState"; return null; }
                if (!Enum.IsDefined(typeof(ControllerInput), "RightStickX") || !Enum.IsDefined(typeof(ControllerInput), "RightStickY"))
                {
                    why = "no RightStickX/Y inputs";
                    return null;
                }
                return new RightStick(api, method, analog,
                    (ControllerInput)Enum.Parse(typeof(ControllerInput), "RightStickX"),
                    (ControllerInput)Enum.Parse(typeof(ControllerInput), "RightStickY"), log);
            }
            catch (Exception ex) { why = ex.Message; return null; }
        }

        // -1..1 per axis, from the controller whose stick is pushed furthest; y grows downwards. False while no Playnite
        // window is active: with a game in front, the stick belongs to the game, not to the music.
        public bool TryRead(out double x, out double y)
        {
            x = y = 0;
            if (Application.Current?.Windows.Cast<Window>().Any(w => w.IsActive) != true) return false;
            try
            {
                if (!(_getControllers.Invoke(_api, null) is IEnumerable pads)) return false;
                int count = 0;
                _sticks.Clear();
                foreach (var pad in pads)
                {
                    count++;
                    if (!(_analogState.GetValue(pad) is IReadOnlyDictionary<ControllerInput, short> state)) continue;
                    if (!state.TryGetValue(_x, out short rx) || !state.TryGetValue(_y, out short ry)) continue;
                    _sticks.Add((rx, ry));
                }
                LogCounts(count, _sticks.Count);
                return TryFurthest(_sticks, out x, out y);
            }
            catch (Exception ex)
            {
                var error = (ex.InnerException ?? ex).Message; // Invoke wraps what Playnite threw
                if (error != _loggedError) { _loggedError = error; _log?.Invoke($"Controllers can't be read: {error}"); }
            }
            return false;
        }

        // Not the first one listed: a stream's virtual controller can sit behind a real one lying idle.
        internal static bool TryFurthest(IReadOnlyList<(short X, short Y)> sticks, out double x, out double y)
        {
            x = y = 0;
            double furthest = -1;
            foreach (var stick in sticks)
            {
                double sx = stick.X / 32768.0, sy = stick.Y / 32768.0, tilt = sx * sx + sy * sy;
                if (tilt <= furthest) continue;
                furthest = tilt; x = sx; y = sy;
            }
            return sticks.Count > 0;
        }

        private void LogCounts(int pads, int sticks)
        {
            if (pads == _loggedPads && sticks == _loggedSticks) return;
            _loggedPads = pads; _loggedSticks = sticks;
            _log?.Invoke($"Controllers found: {pads}, right sticks readable: {sticks}");
        }
    }
}
