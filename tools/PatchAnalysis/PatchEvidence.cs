using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Watki.PatchAnalysis
{
    static class PatchEvidence
    {
        internal sealed class Pair
        {
            internal List<CodeInstruction> Before, After;
            internal Pair Previous;
            internal int Seen;
        }

        static readonly Dictionary<MethodBase, Dictionary<MethodInfo, Pair>> entries = new Dictionary<MethodBase, Dictionary<MethodInfo, Pair>>();
        static int count;
        static volatile bool invalid;
        internal static bool Wanted(MethodBase m)
        {
            return m != null && (m.Name == "SimulationStep" || m.Name == "GetColor" || m.Name == "SimulationStepActive");
        }

        internal static void Invalidate()
        {
            invalid = true;
        }

        internal static void Clear()
        {
            lock (entries)
            {
                entries.Clear();
                invalid = false;
                count = 0;
            }
        }

        // Never call GetEnumerator on an unknown stream. Never invoke a patch
        // to reconstruct an observation. Clone labels and switch targets.
        internal static List<CodeInstruction> Copy(object source)
        {
            if (source == null || (source.GetType() != typeof(List<CodeInstruction>)
                && source.GetType() != typeof(CodeInstruction[])))
                return null;
            var code = (IList<CodeInstruction>)source;
            if (code.Count > 8192)
                return null;
            var result = new List<CodeInstruction>(code.Count);
            for (int i = 0; i < code.Count; i++)
            {
                var c = new CodeInstruction(code[i]);
                if (c.operand is Array)
                {
                    var a = (Array)c.operand;
                    if (!(a is System.Reflection.Emit.Label[]) || a.Length > 4096)
                        return null;
                    c.operand = a.Clone();
                }

                result.Add(c);
            }

            return result;
        }

        internal static void Observe(MethodBase target, MethodInfo patch, List<CodeInstruction> before, List<CodeInstruction> after)
        {
            lock (entries)
            {
                if (invalid)
                    return;
                Dictionary<MethodInfo, Pair> group;
                if (!entries.TryGetValue(target, out group))
                    entries.Add(target, group = new Dictionary<MethodInfo, Pair>());
                Pair pair;
                group.TryGetValue(patch, out pair);
                count += (before == null ? 0 : before.Count) + (after == null ? 0 : after.Count);
                if (count > 300000 || entries.Count > 1024 || (pair != null && pair.Seen >= 16))
                {
                    invalid = true;
                    entries.Clear();
                    return;
                }

                group[patch] = new Pair
                {
                    Previous = pair,
                    Before = before,
                    After = after,
                    Seen = pair == null ? 1 : pair.Seen + 1
                };
            }
        }

        internal static Pair Get(MethodBase target, MethodInfo patch)
        {
            lock (entries)
            {
                Dictionary<MethodInfo, Pair> group;
                Pair p;
                return !invalid && entries.TryGetValue(target, out group) && group.TryGetValue(patch, out p) ? p : null;
            }
        }
    }
}
