using System;
using System.Threading;
using HarmonyLib;

namespace Watki
{
    // Przycinka 07.12: wątek symulacji w TerrainManager.SimulationStepImpl -> WaterSimulation.SimulationStep czekał,
    // aż wątek wody dojdzie do klatki symulacji - 1. Woda z kolei czeka na wątek obrazu (odświeżanie płatów), więc raz na
    // kilka sekund symulacja stała 60–200 ms, a ruch na ekranie zamierał. Pomiar (1 Million 3.0, x3): 2 takie postoje
    // na ok. 11 s. Poprawka: symulacja może wyprzedzić wodę o Zapas klatek (symulacja czyta zawsze ostatni
    // skończony bufor wody). Woda spóźnia się o ułamek sekundy - dla gracza niewidoczne.
    internal static class Woda
    {
        internal static bool Wlaczone = true;
        internal static uint Zapas = 16;
        static bool zalozone;

        static AccessTools.FieldRef<WaterSimulation, object> fLock;
        static AccessTools.FieldRef<WaterSimulation, uint> fSim, fWoda;
        static AccessTools.FieldRef<WaterSimulation, int> fTemp, fFinal;
        static AccessTools.FieldRef<WaterSimulation, WaterSimulation.Status> fStatus;

        internal static void Zaloz(Harmony h)
        {
            if (!Wlaczone || zalozone) return;
            zalozone = true;
            try
            {
                fLock = AccessTools.FieldRefAccess<WaterSimulation, object>("m_simulationBufferLock");
                fSim = AccessTools.FieldRefAccess<WaterSimulation, uint>("m_simulationFrameIndex");
                fWoda = AccessTools.FieldRefAccess<WaterSimulation, uint>("m_waterFrameIndex");
                fTemp = AccessTools.FieldRefAccess<WaterSimulation, int>("m_tempPollutionDisposeRate");
                fFinal = AccessTools.FieldRefAccess<WaterSimulation, int>("m_finalPollutionDisposeRate");
                fStatus = AccessTools.FieldRefAccess<WaterSimulation, WaterSimulation.Status>("m_simulationStatus");
                h.Patch(AccessTools.Method(typeof(WaterSimulation), "SimulationStep"),
                    prefix: new HarmonyMethod(typeof(Woda), nameof(KrokPrefix)) { priority = Priority.First });
                UnityEngine.Debug.Log("[Watki] Woda: symulacja może wyprzedzić wodę o " + Zapas + " klatek.");
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Woda: " + e.Message); }
        }

        // Kopia WaterSimulation.SimulationStep z luźniejszym warunkiem czekania.
        static bool KrokPrefix(WaterSimulation __instance, int subStep)
        {
            if (subStep == 1000) return false;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Krok(__instance, subStep); }
            finally
            {
                long d = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                CzekaSuma += d; if (d > CzekaMaks) CzekaMaks = d;
            }
            return false;
        }
        internal static long CzekaSuma, CzekaMaks;

        static void Krok(WaterSimulation __instance, int subStep)
        {
            object lk = fLock(__instance);
            while (!Monitor.TryEnter(lk, 0)) { }
            try
            {
                uint sim = SimulationManager.instance.m_currentFrameIndex;
                fSim(__instance) = sim;
                if (subStep != 0 && (sim & 0xFF) == 0)
                {
                    fFinal(__instance) = fTemp(__instance);
                    fTemp(__instance) = 1;
                }
                Monitor.PulseAll(lk);
                uint zapas = Zapas;
                while (fStatus(__instance) != WaterSimulation.Status.Terminated)
                {
                    uint w = fWoda(__instance);
                    if (sim <= w + 1) break;
                    if (sim <= w + zapas) break;
                    Monitor.Wait(lk, 1);
                    if (SimulationManager.instance.Terminated) break;
                }
            }
            finally { Monitor.Exit(lk); }
        }
    }
}
