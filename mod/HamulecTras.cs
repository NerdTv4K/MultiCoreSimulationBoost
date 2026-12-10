using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Hamulec tras z gry (PathManager.SimulationStepImpl): gdy w którymś wątku tras czeka ≥ 100 zleceń, symulacja śpi
    // Thread.Sleep((max − 100) / 100 + 1) ms, żeby trasy nadążyły. Sleep(1) w Windows trwa zwykle 1–2 ms, nawet gdy kolejka
    // spadła po ułamku milisekundy. Tu: to samo „czekaj, aż trasy nadążą”, ale sprawdzane co ~50 µs i najwyżej tyle, ile gra.
    internal static class HamulecTras
    {
        internal static bool Wlaczone = true;
        static FieldInfo poleTras, poleKonca;
        internal static long StatCzekanie, StatRazy;

        internal static void Zastosuj(Harmony h)
        {
            if (!Wlaczone) return;
            poleTras = typeof(PathManager).GetField("m_pathfinds", BindingFlags.Instance | BindingFlags.NonPublic);
            poleKonca = typeof(PathManager).GetField("m_terminated", BindingFlags.Instance | BindingFlags.NonPublic);
            var m = AccessTools.Method(typeof(PathManager), "SimulationStepImpl");
            if (poleTras == null || poleKonca == null || m == null) { Debug.Log("[Watki] Hamulec tras: nieznana wersja gry – bez zmian."); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(HamulecTras), nameof(Prefix)));
        }

        static int MaksKolejka(PathFind[] p)
        {
            int n = 0;
            for (int i = 0; i < p.Length; i++) if (p[i] != null && p[i].m_queuedPathFindCount > n) n = p[i].m_queuedPathFindCount;
            return n;
        }

        static bool Prefix(PathManager __instance)
        {
            if (!Wlaczone) return true;
            var p = poleTras.GetValue(__instance) as PathFind[];
            if (p == null) return true;
            int maks = MaksKolejka(p);
            if (maks < 100 || (bool)poleKonca.GetValue(__instance)) return false;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            long limit = t0 + (long)(System.Diagnostics.Stopwatch.Frequency * (((maks - 100) / 100 + 1) / 1000.0));
            while (true)
            {
                Thread.Sleep(0);
                Thread.SpinWait(200);
                if (MaksKolejka(p) < 100) break;
                if (System.Diagnostics.Stopwatch.GetTimestamp() >= limit) break;
            }
            StatCzekanie += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            StatRazy++;
            return false;
        }
    }
}
