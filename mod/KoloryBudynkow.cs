using System;
using System.Threading;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Kolory budynków na mapie kolorów (co klatkę, wątek obrazu).
    // Gra zapamiętuje zmienione budynki jako JEDEN zakres min..max. Kilka zmian w różnych częściach dużego miasta
    // = prawie cała tablica (49 tys. budynków), dla każdego GetColor + SetPixel w każdej klatce.
    // Pomiar 09.12 (1,4 mln, Real Time 2.8 łata GetColor): RenderManager.UpdateColorMap 60–74 ms na klatkę → 12 FPS.
    // Tu: pojedyncze zmiany (zakres ≤ 64 budynki, np. budynek z podbudynkami) zapisujemy w mapie bitów i przeliczamy
    // tylko te budynki. Pełne odświeżenie (zmiana trybu informacji itp.) – dalej zakresem gry. Wygląd bez zmian.
    internal static class KoloryBudynkow
    {
        internal static bool Wlaczone = true;
        static int[] bity;            // 1 bit = 1 budynek
        static volatile bool cosJest;
        static int przeliczone, wywolan;

        internal static void Zastosuj(Harmony h)
        {
            if (!Wlaczone || h == null) return;
            if (bity != null) { Array.Clear(bity, 0, bity.Length); return; }   // ponowne wczytanie miasta – łatki już są
            int n = Singleton<BuildingManager>.instance.m_buildings.m_buffer.Length;
            bity = new int[(n + 31) >> 5];
            var zakres = AccessTools.Method(typeof(BuildingManager), "UpdateBuildingColors", new[] { typeof(ushort), typeof(ushort) });
            var mapa = AccessTools.Method(typeof(BuildingManager), "UpdateColorMap", new[] { typeof(Texture2D) });
            h.Patch(zakres, prefix: new HarmonyMethod(typeof(KoloryBudynkow), nameof(ZakresPrefix)) { priority = Priority.First + 1 });
            h.Patch(mapa, prefix: new HarmonyMethod(typeof(KoloryBudynkow), nameof(MapaPrefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(KoloryBudynkow), nameof(MapaPostfix)) { priority = Priority.Last });
            Debug.Log("[Watki] Kolory budynków: przeliczane tylko zmienione budynki (" + n + ").");
        }

        static bool ZakresPrefix(ushort min, ushort max)
        {
            if (!Wlaczone || bity == null || max < min || max - min > 64 || (max >> 5) >= bity.Length) return true;
            for (int i = min; i <= max; i++)
            {
                int w = i >> 5, b = 1 << (i & 31);
                int stary;
                do { stary = bity[w]; if ((stary & b) != 0) break; }
                while (Interlocked.CompareExchange(ref bity[w], stary | b, stary) != stary);
            }
            cosJest = true;
            return false;   // nie poszerzamy zakresu gry
        }

        static void MapaPrefix(Texture2D colorMap, out bool __state)
        {
            __state = false;
            if (!cosJest || bity == null) return;
            if (Singleton<CoverageManager>.instance.WaitingForIt()) return;   // jak gra: poczekaj, bity zostają
            cosJest = false;
            var bm = Singleton<BuildingManager>.instance;
            var bufor = bm.m_buildings.m_buffer;
            var tryb = Singleton<InfoManager>.instance.CurrentMode;
            var podtryb = Singleton<InfoManager>.instance.CurrentSubMode;
            for (int w = 0; w < bity.Length; w++)
            {
                if (bity[w] == 0) continue;
                int slowo = Interlocked.Exchange(ref bity[w], 0);
                while (slowo != 0)
                {
                    int b = 0; while ((slowo & (1 << b)) == 0) b++;
                    slowo &= ~(1 << b);
                    int i = (w << 5) | b;
                    if (bufor[i].m_flags == Building.Flags.None) continue;
                    var info = bufor[i].Info;
                    if (info == null || info.m_buildingAI == null) continue;
                    RenderManager.GetColorLocation((uint)i, out int x, out int y);
                    colorMap.SetPixel(x, y, info.m_buildingAI.GetColor((ushort)i, ref bufor[i], tryb, podtryb));
                    przeliczone++;
                    __state = true;
                }
            }
            wywolan++;
        }

        static void MapaPostfix(ref bool __result, bool __state)
        {
            if (__state) __result = true;   // RenderManager wywoła colorMap.Apply()
        }

        internal static string Statystyka()
        {
            string s = "kolory budynków: przeliczonych " + przeliczone + " w " + wywolan + " klatkach";
            przeliczone = wywolan = 0;
            return s;
        }
    }
}
