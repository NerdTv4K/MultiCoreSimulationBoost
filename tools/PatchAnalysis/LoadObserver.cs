using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Watki.PatchAnalysis
{
    // Experimental adapter, removed at the load barrier. A native host should
    // pass the materialized instruction pairs directly to PatchEvidence.
    internal static class LoadObserver
    {
        static readonly Harmony H = new Harmony("watki.diagnostics.capture");
        static MethodInfo callback;
        static FieldInfo target, stream;
        static volatile bool active;
        static readonly object gate = new object();
        internal static bool Install()
        {
            if (callback != null)
                return active;
            var assembly = typeof(Harmony).Assembly;
            if (assembly.ManifestModule.ModuleVersionId.ToString() != "5de708ea-59c8-4f69-a6f5-3f97631a387f")
                return false;
            var t = assembly.GetType("HarmonyLib.CodeTranspiler+<>c__DisplayClass12_0");
            if (t == null)
                return false;
            var m = AccessTools.DeclaredMethod(t, "<GetResult>b__0", new[] { typeof(MethodInfo) });
            target = AccessTools.DeclaredField(t, "method");
            stream = AccessTools.DeclaredField(t, "instructions");
            if (m == null || m.ReturnType != typeof(void) || target == null || stream == null
                || target.FieldType != typeof(MethodBase) || stream.FieldType != typeof(System.Collections.IEnumerable))
                return false;
            var existing = Harmony.GetPatchInfo(m);
            if (existing != null && existing.Owners.Count != 0)
                return false;
            callback = m;
            H.Patch(m, prefix: new HarmonyMethod(typeof(LoadObserver), "Before"), postfix: new HarmonyMethod(typeof(LoadObserver), "After"));
            active = true;
            return true;
        }

        internal static void Close()
        {
            lock (gate)
                active = false;
            if (callback != null)
                H.Unpatch(callback, HarmonyPatchType.All, H.Id);
            callback = null;
        }

        sealed class Seen
        {
            internal MethodBase Target;
            internal MethodInfo Patch;
            internal List<CodeInstruction> Input;
        }

        static void Before(object __instance, MethodInfo __0, out Seen __state)
        {
            __state = null;
            if (!active)
                return;
            try
            {
                var m = target.GetValue(__instance) as MethodBase;
                if (!PatchEvidence.Wanted(m) || __0 == null)
                    return;
                __state = new Seen
                {
                    Target = m,
                    Patch = __0,
                    Input = PatchEvidence.Copy(stream.GetValue(__instance))
                };
            }
            catch
            {
                PatchEvidence.Invalidate();
            }
        }

        static void After(object __instance, Seen __state)
        {
            if (!active || __state == null)
                return;
            try
            {
                lock (gate)
                    if (active)
                        PatchEvidence.Observe(__state.Target, __state.Patch, __state.Input, PatchEvidence.Copy(stream.GetValue(__instance)));
            }
            catch
            {
                PatchEvidence.Invalidate();
            }
        }
    }
}
