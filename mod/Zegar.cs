using System;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Płynność ruchu: gra rysuje pojazdy/ludzi według „zegara obrazu” (SimulationManager.m_referenceFrameIndex + m_referenceTimer),
    // który w Update biegnie z prędkością CELU (×3 = 240 kl/s) i jest tylko miękko (atan) przytrzymywany do 14 klatek przed
    // symulacją. Symulacja idzie skokami po 4 klatki (jeden krok na ×3), a gdy nie nadąża za celem, zegar ucieka do przodu
    // i hamuje na zmianę – ruch na ekranie przyspiesza i zwalnia co chwilę (zgłoszenie użytkownika 08.12).
    // Tu: zegar obrazu biegnie równo z ZMIERZONĄ prędkością symulacji (średnia ~1 s), kilka klatek ZA symulacją
    // (dane do rysowania zawsze gotowe), z łagodną korektą. Zegar tylko zwalniamy względem gry, nigdy nie przyspieszamy.
    // Symulacja (m_currentFrameIndex, kroki) – bez zmian; zmienia się wyłącznie to, w którym miejscu między klatkami rysujemy.
    internal static class Zegar
    {
        internal static bool Wlaczone = true;
        internal static bool Proba = false;          // A/B: co ~10 s na zmianę wł./wył. (diagnostyka – wyłączyć przed wydaniem)
        internal static bool Aktywne = true;
        const double ZaSymulacja = -12.0;             // ile klatek za symulacją rysujemy (cel regulacji) – zapas ~60 ms na dłuższy krok symulacji (do 50 ms), żeby obraz go nie dogonił
        const double Wzmocnienie = 1.0;              // korekta pozycji na sekundę (P)
        const double Calkowanie = 0.6;               // jak szybko równe tempo dopasowuje się do możliwości (I, na sekundę)
        internal const int MaksWyprzedzenie = 13;   // gra trzyma historię ruchu na krótki odcinek – dalej auta „teleportowały się” (08.12)    // symulacja czeka, gdy jest tyle klatek przed obrazem

        // Równe tempo: zegar obrazu biegnie stałym tempem R (kl/s), które powoli dostraja się do tego, co procesor utrzyma;
        // symulacja nie wyrywa do przodu (czeka w SimulationStep, gdy ma > MaksWyprzedzenie klatek zapasu). Bez tego
        // symulacja na ×3 szła „ile da radę” (46–73% celu w próbkach co 0,5 s) i całe miasto przyspieszało i zwalniało.
        static double rowneTempo = -1, czasOdZmiany, najblizej = -99; static long czekalaOd;
        static double okno1; static long czekanie1; static bool szybkiWzrost;
        static double tempoWolne = -1, celTempa = -1, czekWolne;   // średnia symulacji z ~5 s; tempo, do którego zegar płynnie dochodzi
        static long pozObrazu100 = -1;               // pozycja obrazu ×100 dla wątku symulacji (Interlocked)
        internal static long StatCzekanie, StatCzekan;
        static long czekanieRazem;                   // jak StatCzekanie, ale NIGDY nie zerowane – do wyliczania tempa (10.12)
        static double wzrost = 1.10;                 // o ile na sekundę rośnie tempo przy rozpędzaniu

        static double wolnoOd, tempoPrzed = -1, odCiecia;   // 10.12: jak długo symulacja jest za wolna; tempo sprzed cięcia; czas od cięcia

        static double tempo = -1, poprzPoz = double.NaN;
        static uint poprzKlatka;
        static float poprzPredkosc;
        // statystyki okna
        static double sumV, sumV2, sumWyp, sumAnim; static double minWyp = 1e9, maxWyp = -1e9; static int n; static float okno;

        // Łatki zakładane zawsze – przełącznik w opcjach działa od razu (Wlaczone sprawdzane w każdym wywołaniu).
        internal static void Zastosuj(Harmony h)
        {
            // Łatka na SimulationManager.Update (metoda Unity) nie była wołana – Unity woła ją z pominięciem łatki.
            // ThreadingWrapper.OnUpdate gra woła na samym końcu SimulationManager.Update, po wyliczeniu zegara obrazu.
            var m = AccessTools.Method(typeof(ThreadingWrapper), "OnUpdate");
            if (m == null) { Debug.Log("[Watki] Zegar obrazu: nieznana wersja gry – bez zmian."); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(Zegar), nameof(Przed)) { priority = Priority.First });
            var krok = AccessTools.Method(typeof(SimulationManager), "SimulationStep");
            if (krok != null) h.Patch(krok, prefix: new HarmonyMethod(typeof(Zegar), nameof(Hamulec)) { priority = Priority.First });
        }

        // Wątek symulacji: nie uciekaj obrazowi o więcej niż MaksWyprzedzenie klatek (najwyżej 50 ms czekania na krok).
        static void Hamulec()
        {
            if (!Wlaczone || !Aktywne) return;
            long p = System.Threading.Interlocked.Read(ref pozObrazu100);
            if (p < 0) return;
            var sm = ColossalFramework.Singleton<SimulationManager>.instance;
            if (sm.FinalSimulationSpeed == 0) return;
            long t0 = 0;
            while ((long)sm.m_currentFrameIndex * 100 - System.Threading.Interlocked.Read(ref pozObrazu100) > MaksWyprzedzenie * 100)
            {
                if (t0 == 0) t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                else if (System.Diagnostics.Stopwatch.GetTimestamp() - t0 > System.Diagnostics.Stopwatch.Frequency / 20) break;
                System.Threading.Thread.Sleep(1);
            }
            if (t0 != 0) { long d = System.Diagnostics.Stopwatch.GetTimestamp() - t0; StatCzekanie += d; czekanieRazem += d; StatCzekan++; }
        }

        // Wartość przekazana modom (OnUpdate innych modów) też ma być z naszego zegara – gra podała swoją, złą.
        static void Przed(ref float simulationTimeDelta)
        {
            var sm = ColossalFramework.Singleton<SimulationManager>.instance;
            Po(sm);
            simulationTimeDelta = sm.m_simulationTimeDelta;
        }

        static void Po(SimulationManager __instance)
        {
            if (!Wlaczone || !ColossalFramework.Singleton<LoadingManager>.instance.m_loadingComplete)
            {
                // Wyłączone (albo wczytywanie): zegar gry bez zmian; po ponownym włączeniu start od zera (bez starej pozycji).
                poprzPoz = double.NaN;
                System.Threading.Interlocked.Exchange(ref pozObrazu100, -1);
                return;
            }
            float dt = Time.deltaTime;
            int predkosc = __instance.FinalSimulationSpeed;
            uint kl = __instance.m_currentFrameIndex;
            double poz = __instance.m_referenceFrameIndex + (double)__instance.m_referenceTimer;   // pozycja wg gry
            if (predkosc == 0 || dt <= 0f || dt > 0.25f || double.IsNaN(poprzPoz) || predkosc != poprzPredkosc || kl < poprzKlatka)
            {
                tempo = predkosc / Time.fixedDeltaTime; poprzPoz = poz; poprzKlatka = kl; poprzPredkosc = predkosc;
                wolnoOd = 0; tempoPrzed = -1; odCiecia = 999; rowneTempo = -1; celTempa = -1; tempoWolne = -1; czekWolne = 0; czasOdZmiany = 0; System.Threading.Interlocked.Exchange(ref pozObrazu100, -1); return;
            }
            double cel = predkosc / Time.fixedDeltaTime;
            double chwilowe = (kl - poprzKlatka) / (double)dt;
            tempo += (chwilowe - tempo) * Math.Min(1.0, dt / 1.0);
            tempoWolne = tempoWolne <= 0 ? tempo : tempoWolne + (tempo - tempoWolne) * Math.Min(1.0, dt / 5.0);
            poprzKlatka = kl;

            double nowa = poz;
            if (Aktywne)
            {
                double wzgl = poprzPoz - kl;                              // gdzie byliśmy względem symulacji
                // STAŁE tempo (zgłoszenie 08.12: płynna korekta ±kilka % była widoczna jako zwalnianie/przyspieszanie).
                // Tempo trochę PONIŻEJ możliwości: symulacja stoi zwykle na pełnym zapasie (MaksWyprzedzenie), więc pojedynczy
                // długi krok (do ~70 ms) nie zjada zapasu i ruch na ekranie się nie zatrzymuje. Zmiany tempa tylko skokowe i rzadkie:
                // zapas się kończy → −5% na stałe (najwyżej co 3 s); 10 s z pełnym zapasem i czekającą symulacją → +1%.
                if (rowneTempo < 0) rowneTempo = Math.Min(cel, tempo * 0.9);
                if (celTempa < 0) celTempa = rowneTempo;
                double v = rowneTempo;
                czasOdZmiany += dt;
                if (wzgl > najblizej) najblizej = wzgl;
                // Symulacja dużo wolniejsza niż równe tempo (słaby procesor, ogromne miasto, start po wczytaniu): od razu do 90%
                // zmierzonej prędkości – samo −5% co 3 s schodziło z 49 do 11 kl/s ponad minutę i przez ten czas obraz szarpał
                // (pomiar 08.12, 4 wątki CPU: wahanie 150–160%).
                // Wygładzanie fal (08.12, test 2): reguły zmieniają tylko CEL tempa, a zegar dochodzi do niego płynnie (~2 s).
                // Pułap wzrostu = 97% średniej prędkości symulacji z ~5 s: tempo nie wyprzedza symulacji, więc nie trzeba go
                // potem ścinać o 5% (w teście 1: 175 → 204 → 175 kl/s widoczne jako „raz szybciej, raz wolniej”).
                // Możliwości symulacji = zmierzona prędkość / część czasu, w której nie czekała na hamulcu.
                double pulap = tempoWolne > 0 ? Math.Min(cel, tempoWolne / (1.0 - czekWolne) * 0.97) : cel;
                // 10.12: cięcie dopiero, gdy symulacja jest za wolna przez 1,5 s bez przerwy. Wcześniej wystarczyło jedno zacięcie
                // 0,4 s (wysyp tras w TM:PE): tempo spadało ze 152 do ~110 kl/s i symulacja czekała potem na obraz jeszcze ~8 s.
                bool zaWolno = wzgl > -4.0 && tempo > 0 && tempo < rowneTempo * 0.8;
                wolnoOd = zaWolno ? wolnoOd + dt : 0;
                odCiecia += dt;
                if (zaWolno && wolnoOd > 1.5) { if (odCiecia > 15 || rowneTempo > tempoPrzed) tempoPrzed = rowneTempo; odCiecia = 0; wolnoOd = 0; rowneTempo = celTempa = tempo * 0.9; czasOdZmiany = 0; najblizej = -99; czekalaOd = StatCzekan; }
                else if (wzgl > -4.0 && czasOdZmiany > 3.0) { celTempa = Math.Min(celTempa, rowneTempo) * 0.97; czasOdZmiany = 0; najblizej = -99; czekalaOd = StatCzekan; }
                else if (czasOdZmiany > 10.0)
                {
                    if (najblizej < -8.0 && StatCzekan > czekalaOd && celTempa < pulap) celTempa = Math.Min(pulap, celTempa * 1.01);
                    czasOdZmiany = 0; najblizej = -99; czekalaOd = StatCzekan;
                }
                // 08.12 (1,4 mln, ×3): po wczytaniu tempo spadło do 85 kl/s i wracało +1% co 10 s (~12 min do 170), a symulacja
                // czekała na hamulcu 53% czasu. Gdy w ostatniej sekundzie czekała > 15% czasu i ma pełny zapas – tempo rośnie
                // płynnie 5% na sekundę (85 → 170 w ~15 s), bez skoków widocznych na ekranie.
                okno1 += dt;
                if (okno1 >= 1.0)
                {
                    // 10.12: wcześniej z StatCzekanie, zerowanego co 10 s przy logu – różnica wychodziła wtedy ujemna (do −6 s), średnia
                    // „czekWolne” spadała głęboko poniżej zera i na wiele sekund zaniżała pułap tempa. Po spadku prędkości (fala
                    // zgonów, przebudowa) symulacja stała bezczynnie 40–65% czasu, a prędkość wracała ~45 s.
                    long cz = czekanieRazem;
                    double frac = (cz - czekanie1) / (double)System.Diagnostics.Stopwatch.Frequency / okno1;
                    // Próg 5% (był 15%): w teście 08.12 symulacja czekała 4–16% i rozpęd trwał ~60 s.
                    szybkiWzrost = frac > 0.05;
                    wzrost = frac > 0.25 || (odCiecia < 15 && celTempa < tempoPrzed * 0.95) ? 1.25 : 1.10;   // po cięciu szybko wracamy do tempa sprzed niego;   // dużo bezczynnego czasu = szybszy powrót; pułap i tak pilnuje możliwości
                    czekWolne += (Math.Max(0.0, Math.Min(0.9, frac)) - czekWolne) * 0.3;   // średnia z kilku sekund
                    czekanie1 = cz; okno1 = 0;
                }
                if (szybkiWzrost && wzgl < -8.0 && celTempa < pulap) celTempa = Math.Min(pulap, celTempa * Math.Pow(wzrost, dt));   // +10%/s (było 5%) – pełna prędkość w ~15–20 s
                if (celTempa > cel) celTempa = cel; if (celTempa < cel * 0.1) celTempa = cel * 0.1;
                rowneTempo += (celTempa - rowneTempo) * Math.Min(1.0, dt / 2.0);   // płynne dojście do celu
                if (rowneTempo > cel) rowneTempo = cel; if (rowneTempo < cel * 0.1) rowneTempo = cel * 0.1;
                // Krok ruchu = tempo × RZECZYWISTY czas klatki. Próba z uśrednionym czasem klatki (08.12) była błędem:
                // po długiej klatce auta przesuwały się za mało, po krótkiej za dużo – ruch na ekranie falował mocniej (wahanie 11–24% zamiast ~0%).
                double moja = poprzPoz + v * dt;
                if (moja > kl - 1) moja = kl - 1;                         // nigdy przed symulacją
                if (moja < nowa) nowa = moja;                             // tylko wolniej niż gra
                if (nowa < poprzPoz) nowa = poprzPoz;                     // nigdy wstecz
                uint calk = (uint)Math.Floor(nowa);
                float reszta = (float)(nowa - Math.Floor(nowa));
                if (calk != __instance.m_referenceFrameIndex || Math.Abs(reszta - __instance.m_referenceTimer) > 1e-4f)
                {
                    __instance.m_referenceFrameIndex = calk;
                    __instance.m_referenceTimer = reszta;
                }
                // Czas animacji (fale wody, chmury, dym, efekty): gra w Update – PRZED tą łatką – dodała już swój przyrost
                // do m_simulationTimer/m_simulationTimer2, liczony z m_referenceTimer, który my przestawiamy, a wątek
                // symulacji co krok zmniejsza. Przyrost gry był przez to zły: fale wody na ×3 szły jak na ×1, a na ×1
                // jak na ×3 (zgłoszenie 09.12). Podmieniamy przyrost na ten z naszego zegara: (ruch obrazu w klatkach) × 1/60 s.
                float stary = __instance.m_simulationTimeDelta;
                float nowyDelta = (float)((nowa - poprzPoz) * Time.fixedDeltaTime);
                __instance.m_simulationTimeDelta = nowyDelta;
                // 10.12: gra policzyła też z tego złego przyrostu m_simulationTimeSpeed (tempo cząsteczek ognia/dymu i nóg przechodniów).
                // Było kilka razy za duże: płomienie gasły zaraz po powstaniu (wtost: „brak ognia”), nogi ludzi biegły w miejscu.
                // Minimum > 0, bo przy zerze gra pauzuje wszystkie cząsteczki.
                __instance.m_simulationTimeSpeed = Math.Max(0.001f, nowyDelta / dt);
                __instance.m_simulationTimer += nowyDelta - stary;
                __instance.m_simulationTimer2 += nowyDelta - stary;
                if (__instance.m_simulationTimer >= 60f) __instance.m_simulationTimer -= 60f; else if (__instance.m_simulationTimer < 0f) __instance.m_simulationTimer += 60f;
                if (__instance.m_simulationTimer2 >= 3600f) __instance.m_simulationTimer2 -= 3600f; else if (__instance.m_simulationTimer2 < 0f) __instance.m_simulationTimer2 += 3600f;
                // Gra wysłała czas do shaderów (woda, drzewa, światła) tuż przed tą poprawką – wysyłamy poprawny.
                float c1 = __instance.m_simulationTimer, c2 = __instance.m_simulationTimer2;
                Shader.SetGlobalVector("_SimulationTime", new Vector4(c1, c1 * (1f / 60f), c1 * ((float)Math.PI * 2f), c1 * ((float)Math.PI / 30f)));
                Shader.SetGlobalVector("_SimulationTime2", new Vector4(c2, c2 * 0.00027777778f, c2 * ((float)Math.PI * 2f), c2 * 0.0017453294f));
            }
            // statystyki: prędkość ruchu na ekranie (kl/s) i jej wahanie, wyprzedzenie względem symulacji
            double vis = (nowa - poprzPoz) / dt, wyp = nowa - kl;
            sumV += vis; sumV2 += vis * vis; sumWyp += wyp; n++;
            if (wyp < minWyp) minWyp = wyp; if (wyp > maxWyp) maxWyp = wyp;
            poprzPoz = nowa;
            System.Threading.Interlocked.Exchange(ref pozObrazu100, Aktywne ? (long)(nowa * 100) : -1);
            sumAnim += __instance.m_simulationTimeDelta;
            okno += dt;
            if (okno >= 10f)
            {
                double sr = sumV / n, odch = Math.Sqrt(Math.Max(0, sumV2 / n - sr * sr));
                if (Scinki.TrybDewelopera) Debug.Log(string.Format("[Watki] zegar obrazu: wygładzanie {0}, ruch na ekranie śr. {1:F0} kl/s (symulacja {2:F0}, cel {3:F0}), wahanie między klatkami obrazu {4:F0}%, położenie względem symulacji śr. {5:F1} (min {6:F1}, max {7:F1})",
                    Aktywne ? "WŁ" : "wył", sr, tempo, cel, sr > 0 ? odch / sr * 100 : 0, sumWyp / n, minWyp, maxWyp)
                    + string.Format("; równe tempo {0:F0} kl/s, symulacja czekała {1} razy, razem {2:F0} ms, czas animacji {3:F2} s/s (powinno: ruch/60 = {4:F2})", rowneTempo, StatCzekan, StatCzekanie * 1000.0 / System.Diagnostics.Stopwatch.Frequency, sumAnim / okno, sr * Time.fixedDeltaTime));
                StatCzekan = 0; StatCzekanie = 0; czekalaOd = 0;
                sumV = sumV2 = sumWyp = sumAnim = 0; n = 0; minWyp = 1e9; maxWyp = -1e9; okno = 0;
                if (Proba) Aktywne = !Aktywne;
            }
        }
    }
}
