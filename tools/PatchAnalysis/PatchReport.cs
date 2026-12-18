using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Watki
{
    internal static partial class PojazdyRownolegle
    {
        // Only read the existing tables. No compatibility checks or locks
        // are run as a side effect of producing a diagnostic.
        internal static bool AlreadyReviewed(Patch patch)
        {
            if (Latki.Zgodni.Contains(patch.owner)) return true;
            var callback = patch.PatchMethod;
            var type = callback.DeclaringType.FullName;
            var name = type + "." + callback.Name;
            var owner = patch.owner + "|";
            return SprawdzoneObce.ContainsKey(owner + name)
                || SprawdzoneObce.ContainsKey("*|" + name)
                || SprawdzoneObce.ContainsKey(owner + type + ".*")
                || SprawdzoneObce.ContainsKey(owner + "*")
                || PomocnicyPodBlokada.ContainsKey(type);
        }
    }
}

namespace Watki.PatchAnalysis
{
    // Compiled only with -p:PatchReport=true. Analysis ends before normal
    // compatibility checks. Results never feed back into worker scheduling.
    internal static class PatchReport
    {
        const string Tag = "[Watki] PatchReport ";

        internal static void Begin()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-watkiObserveTranspilers") < 0) return;
            try
            {
                Debug.Log(Tag + "capture=" + LoadObserver.Install());
            }
            catch (Exception ex)
            {
                Stop();
                Debug.LogWarning(Tag + "capture unavailable " + ex.GetType().Name);
            }
        }

        internal static void Stop()
        {
            try { LoadObserver.Close(); }
            catch (Exception ex) { Debug.LogWarning(Tag + "observer cleanup " + ex.GetType().Name); }
            finally { PatchEvidence.Clear(); }
        }

        internal static void Finish(bool checkCompatibility)
        {
            try
            {
                LoadObserver.Close();
                if (!checkCompatibility) return;
                var timer = Stopwatch.StartNew();
                int candidates = 0, fallback = 0;
                AutoPlanner.Scan(PojazdyRownolegle.AlreadyReviewed, (entry, plan) =>
                {
                    if (plan.Mode == Effect.HostDefault) fallback++;
                    else candidates++;
                    var a = plan.Access;
                    Debug.Log(Tag + entry.Target.DeclaringType.FullName + "." + entry.Target.Name
                        + " callback=" + entry.Key + " suggestion=" + plan.Mode + " reason=" + plan.Why
                        + (plan.Names.Length == 0 ? "" : " helper=" + string.Join(",", plan.Names))
                        + (a == null ? "" : " methods=" + a.Calls + " reads=" + Fields(a.Reads)
                            + " writes=" + Fields(a.Writes) + " risks=" + Fields(a.Risks)));
                });
                Debug.Log(Tag + "candidates=" + candidates + " fallback=" + fallback
                    + " ms=" + timer.ElapsedMilliseconds);
            }
            catch (Exception ex) { Debug.LogWarning(Tag + "skipped " + ex.GetType().Name); }
            finally { Stop(); }
        }

        static string Fields(HashSet<string> items)
        {
            if (items.Count == 0) return "-";
            var names = new List<string>(items);
            names.Sort(StringComparer.Ordinal);
            return string.Join(",", names.ToArray());
        }
    }
}
