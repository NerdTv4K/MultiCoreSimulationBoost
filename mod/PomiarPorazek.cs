using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Diagnostyka (tylko tryb dewelopera): co zjada czas w HumanAI.PathfindFailure.
    // Pomiar 09.12 (1 Million 3.0, ×3): PathfindFailure pod wspólną blokadą ~2,2 ms/klatkę, setki µs na wywołanie.
    internal static class PomiarPorazek
    {
        [ThreadStatic] static int gleb;
        static long nPF, tPF, nRelInst, tRelInst, nRelPath, tRelPath, nBud, tBud, nArr, tArr;
        static uint klatkaOd;

        internal static bool Aktywny => gleb > 0;

        internal static void Zastosuj(Harmony h)
        {
            var pre = new HarmonyMethod(typeof(PomiarPorazek), nameof(Przed));
            Patch(h, AccessTools.Method(typeof(CitizenManager), "ReleaseCitizenInstance"), nameof(PoRelInst));
            Patch(h, AccessTools.Method(typeof(PathManager), "ReleasePath"), nameof(PoRelPath));
            int bud = 0, arr = 0;
            var refB = typeof(Building).MakeByRefType(); var refCI = typeof(CitizenInstance).MakeByRefType();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] typy; try { typy = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { typy = e.Types; } catch { continue; }
                foreach (var t in typy)
                {
                    if (t == null || t.IsGenericTypeDefinition) continue;
                    if (typeof(BuildingAI).IsAssignableFrom(t))
                    {
                        var m = t.GetMethod("PathfindFailure", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null,
                            new[] { typeof(ushort), refB, typeof(BuildingAI.PathFindType) }, null);
                        if (m != null && !m.IsAbstract && Patch(h, m, nameof(PoBud))) bud++;
                    }
                    if (typeof(HumanAI).IsAssignableFrom(t))
                    {
                        var m = t.GetMethod("ArriveAtDestination", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null,
                            new[] { typeof(ushort), refCI, typeof(bool) }, null);
                        if (m != null && !m.IsAbstract && Patch(h, m, nameof(PoArr))) arr++;
                    }
                }
            }
            Debug.Log("[Watki] Pomiar PathfindFailure: założony (budynki " + bud + ", przybycie " + arr + ").");
        }

        static bool Patch(Harmony h, MethodInfo m, string po)
        {
            if (m == null) return false;
            try
            {
                h.Patch(m, prefix: new HarmonyMethod(typeof(PomiarPorazek), nameof(Przed)) { priority = Priority.First + 2 },
                    finalizer: new HarmonyMethod(typeof(PomiarPorazek), po));
                return true;
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Pomiar PathfindFailure " + m.Name + ": " + e.Message); return false; }
        }

        static void Przed(out long __state) { __state = gleb > 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : 0; }
        static void Dodaj(long st, ref long n, ref long t)
        {
            if (st == 0) return;
            Interlocked.Increment(ref n); Interlocked.Add(ref t, System.Diagnostics.Stopwatch.GetTimestamp() - st);
        }
        static Exception PoRelInst(Exception __exception, long __state) { Dodaj(__state, ref nRelInst, ref tRelInst); return __exception; }
        static Exception PoRelPath(Exception __exception, long __state) { Dodaj(__state, ref nRelPath, ref tRelPath); return __exception; }
        static Exception PoBud(Exception __exception, long __state) { Dodaj(__state, ref nBud, ref tBud); return __exception; }
        static Exception PoArr(Exception __exception, long __state) { Dodaj(__state, ref nArr, ref tArr); return __exception; }

        // Wołane przez PojazdyRownolegle.PorazkaHuman wokół oryginalnego PathfindFailure.
        internal static long Start() { gleb++; return System.Diagnostics.Stopwatch.GetTimestamp(); }
        internal static void Koniec(long t0) { gleb--; Interlocked.Increment(ref nPF); Interlocked.Add(ref tPF, System.Diagnostics.Stopwatch.GetTimestamp() - t0); }

        internal static string Statystyka()
        {
            uint kl = ColossalFramework.Singleton<SimulationManager>.instance.m_currentFrameIndex;
            double klatek = Math.Max(1, (double)(kl - klatkaOd)); klatkaOd = kl;
            double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Func<long, long, string> o = (n, t) => string.Format("{0:F2}/kl, {1:F3} ms/kl, {2:F0} µs/szt.", n / klatek, t * f / klatek, n == 0 ? 0 : t * f * 1000 / n);
            string s = "PathfindFailure (z czekaniem na blokadę): " + o(nPF, tPF) + " | w środku: budynki " + o(nBud, tBud)
                + " | przybycie " + o(nArr, tArr) + " | zwolnienie postaci " + o(nRelInst, tRelInst) + " | zwolnienie trasy " + o(nRelPath, tRelPath);
            nPF = tPF = nRelInst = tRelInst = nRelPath = tRelPath = nBud = tBud = nArr = tArr = 0;
            return s;
        }
    }
}
