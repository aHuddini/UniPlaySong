using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace UniPlaySong.Common
{
    // Lists the Harmony patches other plugins have put on UniPlaySong's own methods, for the debug log: a theme plugin
    // that patches UPS changes its behaviour, and a bug report should show that. Reflection only - UPS does not
    // reference Harmony; every loaded 0Harmony (plugins can ship different 2.x versions) is asked.
    public static class HarmonyPatchReport
    {
        private static readonly (string Field, string Kind)[] PatchKinds =
        {
            ("Prefixes", "prefix"), ("Postfixes", "postfix"), ("Transpilers", "transpiler"), ("Finalizers", "finalizer"),
        };

        // One line per patch: "UniPlaySong.Common.PlayniteThemeHelper.FindActiveThemeUpsAudioFile <- postfix
        // PS5Core.UpsMusicPatch.Postfix (owner: ps5core)". Empty when nothing patches the assembly.
        public static List<string> PatchesOn(Assembly target)
        {
            var lines = new List<string>();
            foreach (var harmonyAssembly in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "0Harmony"))
            {
                try
                {
                    var harmony = harmonyAssembly.GetType("HarmonyLib.Harmony");
                    var getAll = harmony?.GetMethod("GetAllPatchedMethods", BindingFlags.Public | BindingFlags.Static);
                    var getInfo = harmony?.GetMethod("GetPatchInfo", BindingFlags.Public | BindingFlags.Static);
                    if (getAll == null || getInfo == null) continue; // Harmony 1.x: different API, not reported

                    foreach (MethodBase method in (IEnumerable)getAll.Invoke(null, null))
                    {
                        if (method.DeclaringType?.Assembly != target) continue;
                        var info = getInfo.Invoke(null, new object[] { method });
                        foreach (var (field, kind) in PatchKinds)
                        {
                            var patches = info?.GetType().GetField(field)?.GetValue(info) as IEnumerable;
                            if (patches == null) continue;
                            foreach (var patch in patches)
                            {
                                var owner = patch.GetType().GetField("owner")?.GetValue(patch);
                                var by = patch.GetType().GetProperty("PatchMethod")?.GetValue(patch) as MethodInfo;
                                lines.Add($"{method.DeclaringType.FullName}.{method.Name} <- {kind} " +
                                          $"{by?.DeclaringType?.FullName}.{by?.Name} (owner: {owner}, Harmony {harmonyAssembly.GetName().Version})");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    lines.Add($"(could not read Harmony {harmonyAssembly.GetName().Version}: {ex.GetBaseException().Message})");
                }
            }
            return lines;
        }
    }
}
