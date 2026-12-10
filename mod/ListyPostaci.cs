using System;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Listy postaci przy budynku (Building.m_sourceCitizens / m_targetCitizens – lista jednokierunkowa przez CitizenInstance).
    // Gra przy usuwaniu (Remove*Citizen) przechodzi listę od początku. Przy połączeniach z zewnątrz lista ma tysiące postaci:
    // pomiar 09.12 (1 Million 3.0, ×3) – ArriveAtDestination po nieudanej trasie 650–770 µs/szt., ~3/klatkę, pod wspólną
    // blokadą = 2–2,6 ms/klatkę na jednym wątku. Tu: zapamiętany poprzednik każdej postaci → usunięcie w jednym kroku.
    // Poprzednik zawsze sprawdzany (jego „następny” musi wskazywać na nas); przy niezgodności – odbudowa listy tego budynku,
    // a gdy postaci na liście nie ma – oryginał gry (ten sam komunikat błędu co dotąd). Wynik identyczny jak w grze.
    internal static class ListyPostaci
    {
        internal static bool Wlaczone = true;
        static ushort[] prevS, prevT;
        internal static long StatSzybkie, StatOdbudowy;

        internal static void Zastosuj(Harmony h)
        {
            if (!Wlaczone || h == null) return;
            var refCI = typeof(CitizenInstance).MakeByRefType();
            var arg = new[] { typeof(ushort), refCI };
            h.Patch(AccessTools.Method(typeof(Building), "AddSourceCitizen", arg), postfix: new HarmonyMethod(typeof(ListyPostaci), nameof(PoDodaniuS)));
            h.Patch(AccessTools.Method(typeof(Building), "AddTargetCitizen", arg), postfix: new HarmonyMethod(typeof(ListyPostaci), nameof(PoDodaniuT)));
            h.Patch(AccessTools.Method(typeof(Building), "RemoveSourceCitizen", arg), prefix: new HarmonyMethod(typeof(ListyPostaci), nameof(UsunS)) { priority = Priority.Last });
            h.Patch(AccessTools.Method(typeof(Building), "RemoveTargetCitizen", arg), prefix: new HarmonyMethod(typeof(ListyPostaci), nameof(UsunT)) { priority = Priority.Last });
            Debug.Log("[Watki] Listy postaci przy budynkach: usuwanie w jednym kroku.");
        }

        // Po wczytaniu miasta: poprzednicy dla wszystkich list.
        internal static void Odbuduj()
        {
            if (!Wlaczone) return;
            var ci = Singleton<CitizenManager>.instance.m_instances.m_buffer;
            prevS = new ushort[ci.Length]; prevT = new ushort[ci.Length];
            var b = Singleton<BuildingManager>.instance.m_buildings.m_buffer;
            for (int i = 1; i < b.Length; i++)
            {
                if (b[i].m_sourceCitizens != 0) Lista(b[i].m_sourceCitizens, ci, prevS, true);
                if (b[i].m_targetCitizens != 0) Lista(b[i].m_targetCitizens, ci, prevT, false);
            }
        }

        static void Lista(ushort glowa, CitizenInstance[] ci, ushort[] prev, bool zrodlo)
        {
            ushort p = 0, k = glowa; int n = 0;
            while (k != 0 && k < ci.Length && ++n <= 65536)
            {
                prev[k] = p; p = k;
                k = zrodlo ? ci[k].m_nextSourceInstance : ci[k].m_nextTargetInstance;
            }
        }

        static void PoDodaniuS(ushort instanceID, ref CitizenInstance data)
        {
            var prev = prevS; if (prev == null || instanceID >= prev.Length) return;
            prev[instanceID] = 0; ushort nx = data.m_nextSourceInstance; if (nx != 0 && nx < prev.Length) prev[nx] = instanceID;
        }
        static void PoDodaniuT(ushort instanceID, ref CitizenInstance data)
        {
            var prev = prevT; if (prev == null || instanceID >= prev.Length) return;
            prev[instanceID] = 0; ushort nx = data.m_nextTargetInstance; if (nx != 0 && nx < prev.Length) prev[nx] = instanceID;
        }

        static bool UsunS(ref Building __instance, ushort instanceID, ref CitizenInstance data)
        {
            var prev = prevS; var ci = Singleton<CitizenManager>.instance.m_instances.m_buffer;
            if (!Wlaczone || prev == null || prev.Length != ci.Length || instanceID == 0 || instanceID >= ci.Length) return true;
            ushort nx = data.m_nextSourceInstance;
            for (int proba = 0; proba < 2; proba++)
            {
                if (__instance.m_sourceCitizens == instanceID)
                {
                    __instance.m_sourceCitizens = nx; data.m_nextSourceInstance = 0;
                    if (nx != 0 && nx < prev.Length) prev[nx] = 0;
                    StatSzybkie++; return false;
                }
                ushort p = prev[instanceID];
                if (p != 0 && p < ci.Length && ci[p].m_nextSourceInstance == instanceID)
                {
                    ci[p].m_nextSourceInstance = nx; data.m_nextSourceInstance = 0;
                    if (nx != 0 && nx < prev.Length) prev[nx] = p;
                    StatSzybkie++; return false;
                }
                if (proba == 0) { StatOdbudowy++; if (__instance.m_sourceCitizens != 0) Lista(__instance.m_sourceCitizens, ci, prev, true); }
            }
            return true;   // nie ma jej na liście – gra zrobi swoje (komunikat „Citizen not found”)
        }

        static bool UsunT(ref Building __instance, ushort instanceID, ref CitizenInstance data)
        {
            var prev = prevT; var ci = Singleton<CitizenManager>.instance.m_instances.m_buffer;
            if (!Wlaczone || prev == null || prev.Length != ci.Length || instanceID == 0 || instanceID >= ci.Length) return true;
            ushort nx = data.m_nextTargetInstance;
            for (int proba = 0; proba < 2; proba++)
            {
                if (__instance.m_targetCitizens == instanceID)
                {
                    __instance.m_targetCitizens = nx; data.m_nextTargetInstance = 0;
                    if (nx != 0 && nx < prev.Length) prev[nx] = 0;
                    StatSzybkie++; return false;
                }
                ushort p = prev[instanceID];
                if (p != 0 && p < ci.Length && ci[p].m_nextTargetInstance == instanceID)
                {
                    ci[p].m_nextTargetInstance = nx; data.m_nextTargetInstance = 0;
                    if (nx != 0 && nx < prev.Length) prev[nx] = p;
                    StatSzybkie++; return false;
                }
                if (proba == 0) { StatOdbudowy++; if (__instance.m_targetCitizens != 0) Lista(__instance.m_targetCitizens, ci, prev, false); }
            }
            return true;
        }

        internal static string Statystyka()
        {
            string s = "listy postaci: usunięć w jednym kroku " + StatSzybkie + ", odbudów listy " + StatOdbudowy;
            StatSzybkie = StatOdbudowy = 0;
            return s;
        }
    }
}
