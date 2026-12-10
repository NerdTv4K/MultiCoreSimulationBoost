using System;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Szybsze wersje popularnych modów, które co klatkę robią dużo pracy na wątku symulacji.
    // Działanie identyczne z oryginałem (te same warunki, ta sama kolejność losowań), tylko bez zbędnych kosztów.
    internal static class SzybkieObce
    {
        internal static bool Wlaczone = true;

        internal static void Zastosuj(Harmony h)
        {
            if (!Wlaczone) return;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.GetName().Name != "FillTheHouses") continue;
                try
                {
                    var t = asm.GetType("FillTheHouses.threadingManager");
                    var m = t == null ? null : AccessTools.Method(t, "OnAfterSimulationFrame");
                    if (m == null) { Debug.Log("[Watki] Fill The Houses: nieznana wersja – bez zmian."); return; }
                    h.Patch(m, prefix: new HarmonyMethod(typeof(SzybkieObce), nameof(FillPrefix)));
                    Debug.Log("[Watki] Fill The Houses: szybka wersja kroku (to samo działanie).");
                }
                catch (Exception e) { Debug.LogWarning("[Watki] Fill The Houses: " + e.Message); }
                return;
            }
        }

        // Oryginał: dla każdego ze 128 budynków kopiuje całą strukturę dzielnicy 0, sprawdza typ AI refleksją
        // i liczy pełne zachowanie mieszkańców, choć używa tylko „ile mieszkań, ile pustych”. Oferta powstaje tylko
        // przy bezrobociu < 20 – wtedy (i tylko wtedy) liczymy budynki, w tej samej kolejności i z tymi samymi losowaniami.
        static bool FillPrefix()
        {
            try { Fill(); }
            catch (Exception e) { Wlaczone = false; Debug.LogError("[Watki] Fill The Houses (szybka wersja): " + e); return true; }
            return false;
        }

        static void Fill()
        {
            District[] d = Singleton<DistrictManager>.instance.m_districts.m_buffer;
            int bezrobocie = d[0].GetUnemployment();
            if (bezrobocie >= 20) return;
            int szczescie = d[0].m_finalHappiness;
            Building[] b = Singleton<BuildingManager>.instance.m_buildings.m_buffer;
            CitizenUnit[] u = Singleton<CitizenManager>.instance.m_units.m_buffer;
            var sm = Singleton<SimulationManager>.instance;
            int num = (int)(sm.m_currentFrameIndex % 384);
            int od = num * 128, doo = Math.Min((num + 1) * 128 - 1, b.Length - 1);
            for (int i = od; i <= doo; i++)
            {
                if ((b[i].m_flags & Building.Flags.Created) == 0) continue;
                BuildingInfo info = b[i].Info;
                if ((object)info == null || !(info.m_buildingAI is ResidentialBuildingAI ai)) continue;
                if ((b[i].m_problems & Notification.Problem1.MajorProblem) != Notification.Problem1.None) continue;
                int domow = 0, pustych = 0, n = 0;
                uint j = b[i].m_citizenUnits;
                while (j != 0)
                {
                    if ((u[j].m_flags & CitizenUnit.Flags.Home) != 0)
                    {
                        if (u[j].m_citizen0 == 0 && u[j].m_citizen1 == 0 && u[j].m_citizen2 == 0 && u[j].m_citizen3 == 0 && u[j].m_citizen4 == 0) pustych++;
                        domow++;
                    }
                    j = u[j].m_nextUnit;
                    if (++n > 524288) { CODebugBase<LogChannel>.Error(LogChannel.Core, "Invalid list detected!\n" + Environment.StackTrace); break; }
                }
                if (pustych == 0 || domow == 0) continue;
                var powod = Powod(ai, ref sm.m_randomizer);
                if (powod == TransferManager.TransferReason.None) continue;
                var oferta = new TransferManager.TransferOffer
                {
                    Priority = Mathf.Min(8, Mathf.Max(1, 1 + pustych * 8 * (domow / 4 + (5 - bezrobocie / 2) * 2 + (szczescie - 70) / 5) / domow)),
                    Building = (ushort)i,
                    Position = b[i].m_position,
                    Amount = pustych
                };
                Singleton<TransferManager>.instance.AddIncomingOffer(powod, oferta);
            }
        }

        static TransferManager.TransferReason Powod(ResidentialBuildingAI ai, ref ColossalFramework.Math.Randomizer r)
        {
            var lvl = ai.m_info.m_class.m_level;
            if (ai.m_info.m_class.m_subService == ItemClass.SubService.ResidentialLow == (r.Int32(10u) != 0))
                switch (lvl)
                {
                    case ItemClass.Level.Level2: return TransferManager.TransferReason.Family1;
                    case ItemClass.Level.Level3: return TransferManager.TransferReason.Family2;
                    case ItemClass.Level.Level4:
                    case ItemClass.Level.Level5: return TransferManager.TransferReason.Family3;
                    default: return TransferManager.TransferReason.Family0;
                }
            if (r.Int32(2u) == 0)
                switch (lvl)
                {
                    case ItemClass.Level.Level2: return TransferManager.TransferReason.Single1;
                    case ItemClass.Level.Level3: return TransferManager.TransferReason.Single2;
                    case ItemClass.Level.Level4:
                    case ItemClass.Level.Level5: return TransferManager.TransferReason.Single3;
                    default: return TransferManager.TransferReason.Single0;
                }
            switch (lvl)
            {
                case ItemClass.Level.Level2: return TransferManager.TransferReason.Single1B;
                case ItemClass.Level.Level3: return TransferManager.TransferReason.Single2B;
                case ItemClass.Level.Level4:
                case ItemClass.Level.Level5: return TransferManager.TransferReason.Single3B;
                default: return TransferManager.TransferReason.Single0B;
            }
        }
    }
}
