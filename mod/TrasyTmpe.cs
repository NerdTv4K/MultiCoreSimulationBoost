using System;
using System.Reflection;
using System.Threading;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Trasy i robotnicy symulacji dzielą jeden limit CPU (domyślnie 75%). Wątki tras pracują zrywami: przy wysypie wszystkie,
    // normalnie 1–3 z 10. Tu liczymy, ile ich średnio pracuje, a wolne miejsca w limicie dostają robotnicy symulacji:
    // trasy zajęte → tylu robotników co dotąd, trasy wolne → do LimitProcesora.ZapasRobotnikow więcej.
    // Do tego hamulec TM:PE (Thread.Sleep na wątku symulacji przy kolejce ≥ wątki × 50) włącza się dopiero przy 3× dłuższej
    // kolejce i kończy, gdy kolejka spadnie. Próba 10.12 z ograniczeniem TM:PE do 8 wątków naraz: kolejka urosła do 837
    // na wątek i TM:PE hamował symulację 1,36 s na 10 s – usunięte.
    internal static class TrasyTmpe
    {
        internal static bool Wlaczone = true;
        const int RazyProg = 3;
        static readonly object zamek = new object();
        static int aktywne; static long zajete, ostatnio;   // pracujące wątki tras; suma ich czasu pracy (ticki)
        static long spr, sprZajete;
        internal static volatile int LimitDynamiczny = 64;
        internal static double SredniaTras;
        static FieldInfo poleTras, poleProgu, poleKonca;

        internal static void Zastosuj(Harmony h)
        {
            if (PojazdyRownolegle.WatkiUzytkownika == 0) LimitDynamiczny = Math.Max(1, LimitProcesora.Symulacja - 1);
            if (!Wlaczone) return;
            const BindingFlags B = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var pre = new HarmonyMethod(typeof(TrasyTmpe), nameof(LiczPre)) { priority = Priority.First };
            var fin = new HarmonyMethod(typeof(TrasyTmpe), nameof(LiczFin));
            bool jest = false;
            var gra = typeof(PathFind).GetMethod("PathFindImplementation", B);
            if (gra != null) { h.Patch(gra, prefix: pre, finalizer: fin); jest = true; }
            Assembly tm = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) if (a.GetName().Name == "TrafficManager") { tm = a; break; }
            if (tm != null)
            {
                var szukanie = tm.GetType("TrafficManager.Custom.PathFinding.CustomPathFind")?.GetMethod("PathFindImplementation", B);
                // Nieznana wersja TM:PE: nie wiemy, ile pracują trasy – robotników tylu, co dotąd.
                if (szukanie == null) jest = false; else h.Patch(szukanie, prefix: pre, finalizer: fin);
                poleTras = typeof(PathManager).GetField("m_pathfinds", BindingFlags.Instance | BindingFlags.NonPublic);
                var menedzer = tm.GetType("TrafficManager.Custom.PathFinding.CustomPathManager");
                var krok = menedzer?.GetMethod("SimulationStepImpl", B);
                poleProgu = menedzer?.GetField("simSleepMultiplier_", B);
                poleKonca = menedzer?.GetField("terminated_", B);
                if (krok != null && poleTras != null && poleProgu != null && poleKonca != null)
                    h.Patch(krok, prefix: new HarmonyMethod(typeof(TrasyTmpe), nameof(HamulecPre)));
            }
            if (tm != null)
            {
                try { SzybkieWlacz(h); szybkie = true; } catch (Exception e) { Debug.LogError("[Watki] szybkie trasy TM:PE: " + e); }
            }
            if (jest && tm != null)
            {
                int ile = Mathf.Clamp(SystemInfo.processorCount / 2, 1, 10);   // tyle wątków tras tworzy TM:PE
                maskaTras = Priorytet.MaskaTras(ile);
                Debug.Log("[Watki] Trasy TM:PE: " + ile + " wątków, " + (maskaTras == 0 ? "bez przypinania" : "osobne rdzenie, maska 0x" + maskaTras.ToString("X")));
            }
            if (jest)
            {
                mierzone = true;
                Debug.Log("[Watki] Robotnicy: " + (LimitProcesora.Symulacja - 1) + ", przy wolnych wątkach tras do " + (LimitProcesora.Symulacja - 1 + LimitProcesora.ZapasRobotnikow));
            }
        }
        static bool mierzone, szybkie;
        // Osobne metody: typy TM:PE ładują się tylko wtedy, gdy gracz go ma.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void SzybkieWlacz(Harmony h) { SzybkieTrasy.Zastosuj(h); }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void SzybkieLoguj() { SzybkieTrasy.Loguj(); }
        internal static void Loguj() { if (szybkie) SzybkieLoguj(); }

        static void Zmien(int o)
        {
            lock (zamek)
            {
                long t = System.Diagnostics.Stopwatch.GetTimestamp();
                zajete += aktywne * (t - ostatnio);
                ostatnio = t; aktywne += o;
            }
        }
        // 10.12: pod TM:PE wątki tras liczą prawie bez przerwy (bez TM:PE zwykle czekają) i Windows sadza je obok wątków
        // symulacji, na tych samych rdzeniach P: krok pieszego 2,0 µs przy wolnych trasach, 3,0–3,3 µs przy zajętych.
        // Dlatego trasy TM:PE dostają własne rdzenie (E + najwyżej kilka P). Wynik tras bez zmian – tylko miejsce liczenia.
        // Próba 10.12 z osobnymi rdzeniami na stałe: krótko do 88%, ale rdzenie E liczą trasy za wolno – kolejka urosła do 2600
        // na wątek, 1500 pieszych czekało na trasę, hamulec 1,5 s na 10 s i prędkość 60%. Dlatego osobne rdzenie są tylko
        // przy krótkiej kolejce; gdy rośnie, trasy znów biorą wszystkie rdzenie.
        const int KOLEJKA_WSPOLNE = 80, KOLEJKA_OSOBNO = 20;
        static volatile bool osobno = true;
        static ulong maskaTras;
        [ThreadStatic] static ulong maskaWatku;

        static void LiczPre(out bool __state)
        {
            ulong chce = Wlaczone && osobno ? maskaTras : 0;
            if (maskaWatku != chce)
            {
                maskaWatku = chce;
                try { Priorytet.PrzypnijTen(chce); } catch { }
            }
            __state = true; Zmien(1);
        }
        static void LiczFin(bool __state) { if (__state) Zmien(-1); }

        // Wątek symulacji, raz na krok: co 0,5 s nowy limit robotników.
        internal static void Odswiez()
        {
            if (!mierzone) return;
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            if (t - spr < System.Diagnostics.Stopwatch.Frequency / 2) return;
            Zmien(0);
            long z; lock (zamek) z = zajete;
            double sr = spr == 0 ? 99 : (z - sprZajete) / (double)(t - spr);
            spr = t; sprZajete = z;
            SredniaTras += (sr - SredniaTras) * 0.5;
            int baza = LimitProcesora.Symulacja - 1;
            LimitDynamiczny = PojazdyRownolegle.WatkiUzytkownika > 0 ? 64
                : Mathf.Clamp(LimitProcesora.WolnePoTrasach(SredniaTras), baza, baza + LimitProcesora.ZapasRobotnikow);
        }

        static int Maks(PathFind[] p)
        {
            int n = 0;
            for (int i = 0; i < p.Length; i++) if (!ReferenceEquals(p[i], null) && p[i].m_queuedPathFindCount > n) n = p[i].m_queuedPathFindCount;
            return n;
        }

        // TM:PE: if (max ≥ próg) Thread.Sleep((max − próg) / próg + 1). Tu: próg ×3 i nie dłużej, niż trzeba.
        static bool HamulecPre(PathManager __instance)
        {
            if (!Wlaczone) return true;
            var p = poleTras.GetValue(__instance) as PathFind[];
            if (p == null) return true;
            int prog = (int)poleProgu.GetValue(__instance) * RazyProg, maks = Maks(p);
            if (maks > KOLEJKA_WSPOLNE) osobno = false; else if (maks < KOLEJKA_OSOBNO) osobno = true;
            if (prog <= 0) return true;
            if (maks < prog || (bool)poleKonca.GetValue(__instance)) return false;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            long limit = t0 + (long)(System.Diagnostics.Stopwatch.Frequency * (((maks - prog) / prog + 1) / 1000.0));
            do { Thread.Sleep(0); Thread.SpinWait(200); }
            while (Maks(p) >= prog && System.Diagnostics.Stopwatch.GetTimestamp() < limit);
            HamulecTras.StatCzekanie += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            HamulecTras.StatRazy++;
            return false;
        }
    }
}