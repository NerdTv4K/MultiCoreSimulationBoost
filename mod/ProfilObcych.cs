using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;

namespace Watki
{
    // Diagnostyka dewelopera: czas KAŻDEJ łatki (prefiks/postfiks/finalizer) innych modów, na wszystkich wątkach.
    // Ranking w logu co okres: ms na klatkę symulacji (suma ze wszystkich wątków) i liczba wywołań.
    // Cel: konkret, która łatka którego moda wydłuża krok symulacji (np. Real Time 2.8).
    internal static class ProfilObcych
    {
        const string ID = "pl.nerdtv.watki.profilobcych";
        internal static bool Wlaczony = false;
        static Harmony h;
        static readonly Dictionary<MethodBase, int> indeks = new Dictionary<MethodBase, int>();
        static readonly List<string> nazwy = new List<string>();
        static long[] czas = new long[0], ile = new long[0];
        [ThreadStatic] static long[] stos;
        [ThreadStatic] static int glebokosc;
        static uint klatkaStart;
        static readonly double msNaTik = 1000.0 / Stopwatch.Frequency;

        internal static void Wlacz()
        {
            if (h != null) return;
            h = new Harmony(ID);
            var przed = new HarmonyMethod(typeof(ProfilObcych), nameof(Przed)) { priority = Priority.First };
            var po = new HarmonyMethod(typeof(ProfilObcych), nameof(Po)) { priority = Priority.Last };
            var latki = new List<MethodInfo>();
            foreach (var m in Harmony.GetAllPatchedMethods())
            {
                Patches info;
                try { info = Harmony.GetPatchInfo(m); } catch { continue; }
                if (info == null) continue;
                foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Finalizers })
                    if (lista != null)
                        foreach (var p in lista)
                        {
                            if (p.PatchMethod == null || p.owner.StartsWith("pl.nerdtv")) continue;
                            if (!latki.Contains(p.PatchMethod)) latki.Add(p.PatchMethod);
                        }
            }
            int n = 0;
            foreach (var pm in latki)
            {
                try
                {
                    indeks[pm] = nazwy.Count;
                    nazwy.Add(pm.DeclaringType.FullName + "." + pm.Name);
                    h.Patch(pm, prefix: przed, finalizer: po);
                    n++;
                }
                catch { }
            }
            czas = new long[nazwy.Count]; ile = new long[nazwy.Count];
            klatkaStart = ColossalFramework.Singleton<SimulationManager>.instance.m_currentFrameIndex;
            UnityEngine.Debug.Log("[Watki] Profil łatek innych modów: mierzonych " + n + " z " + latki.Count);
        }

        static void Przed(MethodBase __originalMethod, out long __state)
        {
            __state = Stopwatch.GetTimestamp();
        }

        static Exception Po(MethodBase __originalMethod, long __state, Exception __exception)
        {
            long dt = Stopwatch.GetTimestamp() - __state;
            if (__originalMethod != null && indeks.TryGetValue(__originalMethod, out int i))
            {
                Interlocked.Add(ref czas[i], dt);
                Interlocked.Increment(ref ile[i]);
            }
            return __exception;
        }

        internal static void Loguj()
        {
            if (h == null || czas.Length == 0) return;
            uint teraz = ColossalFramework.Singleton<SimulationManager>.instance.m_currentFrameIndex;
            uint klatek = teraz - klatkaStart; klatkaStart = teraz;
            if (klatek == 0) return;
            var kolejnosc = new List<int>();
            for (int i = 0; i < czas.Length; i++) if (ile[i] > 0) kolejnosc.Add(i);
            kolejnosc.Sort((a, b) => czas[b].CompareTo(czas[a]));
            var sb = new StringBuilder("[Watki] Profil łatek (ms na klatkę symulacji, suma wątków; wywołań/klatkę), klatek " + klatek + ": ");
            double suma = 0;
            foreach (int i in kolejnosc) suma += czas[i] * msNaTik;
            sb.Append("RAZEM ").Append((suma / klatek).ToString("F2")).Append(" ms | ");
            for (int k = 0; k < Math.Min(25, kolejnosc.Count); k++)
            {
                int i = kolejnosc[k];
                sb.Append(nazwy[i]).Append('=').Append((czas[i] * msNaTik / klatek).ToString("F2"))
                  .Append(" (").Append((ile[i] / (double)klatek).ToString("F0")).Append("); ");
            }
            Array.Clear(czas, 0, czas.Length); Array.Clear(ile, 0, ile.Length);
            UnityEngine.Debug.Log(sb.ToString());
        }
    }
}
