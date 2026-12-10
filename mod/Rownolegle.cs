using System;
using System.Reflection;
using System.Threading;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Etap B: mapy wpływów (ImmaterialResourceManager) liczone na osobnym wątku równolegle z pojazdami.
    // Pojazdy (VehicleAI i pochodne) nie korzystają z map wpływów, więc te dwie części nie dzielą danych.
    // Krok map wpływów jest przesuwany w obrębie klatki: z własnego miejsca w kolejce managerów na początek kroku pojazdów;
    // gra czeka na jego koniec po pojazdach (i awaryjnie na końcu klatki/ticku), więc kolejność między klatkami się nie zmienia.
    // Klatka statystyk (co 256.) i krok zerowy liczą się jak w grze – na wątku symulacji.
    internal static class Rownolegle
    {
        internal static volatile bool Wlaczone = true;

        private static Action<int> krokZasobow;      // wywołanie (załatanej) metody ImmaterialResourceManager.SimulationStepImpl
        private static Thread pomocnik;
        private static readonly AutoResetEvent start = new AutoResetEvent(false);
        private static readonly ManualResetEvent koniec = new ManualResetEvent(true);
        private static volatile int odroczonyKrok = -1;   // subStep czekający na uruchomienie
        private static volatile bool trwa;
        private static int zadanyKrok;
        [ThreadStatic] private static bool naPomocniku;
        internal static uint WatekPomocnika;
        private static long bledy;

        internal static void Zastosuj(Harmony h)
        {
            var metoda = AccessTools.Method(typeof(ImmaterialResourceManager), "SimulationStepImpl");
            h.Patch(metoda, prefix: new HarmonyMethod(typeof(Rownolegle), nameof(ZasobyPrefix)) { priority = Priority.First });
            var vm = AccessTools.Method(typeof(VehicleManager), "SimulationStepImpl");
            h.Patch(vm, prefix: new HarmonyMethod(typeof(Rownolegle), nameof(PojazdyPrefix)) { priority = Priority.VeryHigh },
                        postfix: new HarmonyMethod(typeof(Rownolegle), nameof(Dokoncz)) { priority = Priority.Last });
            h.Patch(AccessTools.Method(typeof(ThreadingWrapper), "OnAfterSimulationFrame"),
                prefix: new HarmonyMethod(typeof(Rownolegle), nameof(Dokoncz)) { priority = Priority.First });
            h.Patch(AccessTools.Method(typeof(SimulationManager), "SimulationStep"),
                postfix: new HarmonyMethod(typeof(Rownolegle), nameof(Dokoncz)) { priority = Priority.First });
        }

        // Po wczytaniu: delegat do kroku map wpływów i wątek pomocniczy.
        internal static void Przygotuj()
        {
            var irm = Singleton<ImmaterialResourceManager>.instance;
            var metoda = typeof(ImmaterialResourceManager).GetMethod("SimulationStepImpl", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(int) }, null);
            krokZasobow = (Action<int>)Delegate.CreateDelegate(typeof(Action<int>), irm, metoda);
            if (pomocnik == null)
            {
                pomocnik = new Thread(Petla) { IsBackground = true, Name = "Watki: mapy wplywow", Priority = LimitProcesora.PriorytetPomocnikow };
                pomocnik.Start();
            }
        }

        // Na swoim miejscu w kolejce: odrocz krok (zostanie uruchomiony razem z pojazdami).
        private static bool ZasobyPrefix(int subStep)
        {
            if (naPomocniku || !Wlaczone || krokZasobow == null || subStep == 0 || subStep == 1000 || PojazdyRownolegle.Przejscie) return true;
            if ((Singleton<SimulationManager>.instance.m_currentFrameIndex & 0xFF) == 255) return true;   // klatka statystyk – jak w grze
            Dokoncz();   // poprzedni krok (gdyby jeszcze trwał) musi się skończyć
            odroczonyKrok = subStep;
            return false;
        }

        // Początek kroku pojazdów: uruchom odroczone mapy wpływów na wątku pomocniczym.
        private static void PojazdyPrefix()
        {
            int krok = odroczonyKrok;
            if (krok < 0) return;
            odroczonyKrok = -1;
            zadanyKrok = krok;
            trwa = true;
            koniec.Reset();
            start.Set();
        }

        // Koniec kroku pojazdów / klatki / ticku: poczekaj na pomocnika, a krok nieuruchomiony wykonaj tutaj.
        internal static void Dokoncz()
        {
            if (trwa)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                koniec.WaitOne();
                PojazdyRownolegle.StatCzekMapy += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                trwa = false;
            }
            int krok = odroczonyKrok;
            if (krok >= 0)
            {
                odroczonyKrok = -1;
                naPomocniku = true;   // bez ponownego odraczania
                try { krokZasobow(krok); } finally { naPomocniku = false; }
            }
        }

        private static void Petla()
        {
            naPomocniku = true;
            WatekPomocnika = Podglad.GetCurrentThreadId();
            while (true)
            {
                start.WaitOne();
                Podglad.RdzenPomocnika = (int)Podglad.GetCurrentProcessorNumber() + 1;
                try { krokZasobow(zadanyKrok); }
                catch (Exception e)
                {
                    if (Interlocked.Increment(ref bledy) <= 5) Debug.LogError("[Watki] Błąd map wpływów na wątku pomocniczym: " + e);
                    if (bledy > 50) { Wlaczone = false; Debug.LogError("[Watki] Etap B wyłączony po powtarzających się błędach."); }
                }
                finally { koniec.Set(); }
            }
        }
    }
}
