using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Prąd i woda w tym samym czasie. Pomiar 09.12 (1 Million 3.0, ×3, watki117): ElectricityManager 0,38 ms + WaterManager
    // 0,37 ms na krok (z 81 Tiles 2 liczą je Expanded*Manager), jeden po drugim na wątku symulacji.
    // Każdy pracuje na własnej siatce i własnych impulsach; sieci (węzły/odcinki) tylko czyta, woda zapisuje jedynie
    // m_waterPollution budynku-ujęcia, którego prąd nie dotyka. Działa tylko, gdy w kolejce gry stoją bezpośrednio
    // po sobie (nic pomiędzy nie czyta ich siatek): pierwszy startuje na osobnym wątku, drugi liczy się na wątku symulacji,
    // potem czekamy na pierwszy – dalej wszystko jak w grze. Łatki innych modów (np. 81 Tiles) wykonują się normalnie,
    // na tym wątku, który liczy dany manager.
    internal static class PradWoda
    {
        internal const string Wlasciciel = "pl.nerdtv.watki.pradwoda";
        static Type pierwszy, drugi;
        internal static bool Wlacz = false;
        static volatile bool wlaczone;
        [ThreadStatic] static bool naPomocniku;
        static Thread pomocnik;
        static readonly AutoResetEvent start = new AutoResetEvent(false), koniec = new AutoResetEvent(false);
        static ISimulationManager zadanie;
        static Exception blad;
        static bool trwa;
        static bool zalozone;

        internal static void Zastosuj(Harmony h)
        {
            wlaczone = false;
            var lista = ListaManagerow();
            int ie = -1, iw = -1;
            for (int i = 0; i < lista.Count; i++)
            {
                if (lista[i] is ElectricityManager) ie = i;
                if (lista[i] is WaterManager) iw = i;
            }
            if (ie < 0 || iw < 0 || Math.Abs(ie - iw) != 1)
            {
                Debug.Log("[Watki] Prąd i woda równolegle: wyłączone (kolejność managerów: prąd " + ie + ", woda " + iw + ").");
                return;
            }
            pierwszy = ie < iw ? typeof(ElectricityManager) : typeof(WaterManager);
            drugi = ie < iw ? typeof(WaterManager) : typeof(ElectricityManager);
            if (!zalozone)
            {
                var p1 = new HarmonyMethod(typeof(PradWoda), nameof(PrzedPierwszym)) { priority = Priority.First };
                var p2 = new HarmonyMethod(typeof(PradWoda), nameof(PoDrugim)) { priority = Priority.Last };
                h.Patch(AccessTools.Method(pierwszy, "SimulationStepImpl"), prefix: p1);
                // Czekanie w finalizerze drugiego – po jego pracy (również gdy łatka innego moda zastąpi oryginał).
                h.Patch(AccessTools.Method(drugi, "SimulationStepImpl"), finalizer: p2);
                zalozone = true;
            }
            if (pomocnik == null)
            {
                pomocnik = new Thread(Petla) { IsBackground = true, Name = "Watki prad/woda", Priority = System.Threading.ThreadPriority.AboveNormal };
                pomocnik.Start();
            }
            wlaczone = true;
            Debug.Log("[Watki] Prąd i woda równolegle: włączone (" + pierwszy.Name + " na osobnym wątku, potem " + drugi.Name + ").");
        }

        static List<ISimulationManager> ListaManagerow()
        {
            var wynik = new List<ISimulationManager>();
            var pole = typeof(SimulationManager).GetField("m_managers", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            var fl = pole != null ? pole.GetValue(null) as FastList<ISimulationManager> : null;
            if (fl != null) for (int i = 0; i < fl.m_size; i++) wynik.Add(fl.m_buffer[i]);
            return wynik;
        }

        static int krok;
        static bool PrzedPierwszym(object __instance, int subStep)
        {
            if (naPomocniku || !wlaczone || trwa) return true;
            if (!(__instance is ISimulationManager)) return true;
            krok = subStep;
            zadanie = (ISimulationManager)__instance;
            blad = null;
            trwa = true;
            start.Set();
            return false;
        }

        static Exception PoDrugim(Exception __exception)
        {
            if (trwa)
            {
                koniec.WaitOne();
                trwa = false;
                if (blad != null) { var b = blad; blad = null; Debug.LogException(b); }
            }
            return __exception;
        }

        static readonly MethodInfo[] metody = new MethodInfo[1];
        static void Petla()
        {
            naPomocniku = true;
            while (true)
            {
                start.WaitOne();
                try
                {
                    if (metody[0] == null || metody[0].DeclaringType != pierwszy) metody[0] = AccessTools.Method(pierwszy, "SimulationStepImpl");
                    metody[0].Invoke(zadanie, new object[] { krok });
                }
                catch (TargetInvocationException e) { blad = e.InnerException ?? e; }
                catch (Exception e) { blad = e; }
                koniec.Set();
            }
        }
    }
}
