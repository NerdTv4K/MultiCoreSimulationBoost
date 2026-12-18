using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ColossalFramework.UI;
using CitiesHarmony.API;
using HarmonyLib;
using ICities;
using UnityEngine;

namespace Watki
{
    public sealed class Mod : IUserMod
    {
        internal const string Nazwa = "Multi-Core Simulation Boost";
        internal const string Wersja = "1.3.3 TEST";
        public string Name => Nazwa + " " + Wersja;
        public string Description => T("Szybsza symulacja dużych miast: wiele rdzeni procesora i mniej ścinek.",
                                       "Faster simulation of big cities: many CPU cores and fewer stutters.");

        // Język ustawiony w grze (2 litery: pl, en, de, es, fr, ko, pt, ru, zh) – tylko odczyt, mod nigdy go nie zmienia.
        internal static string Jezyk
        {
            get
            {
                try
                {
                    // Tylko gdy gra SAMA utworzyła LocaleManager – wczesne .instance (lista modów przy starcie) potrafi przestawić język gry (lekcja z Limit Changer).
                    if (!ColossalFramework.Globalization.LocaleManager.exists) return "en";
                    var j = ColossalFramework.Globalization.LocaleManager.instance.language;
                    return string.IsNullOrEmpty(j) ? "en" : j.Substring(0, Math.Min(2, j.Length)).ToLowerInvariant();
                }
                catch { return "en"; }
            }
        }
        internal static bool PL => Jezyk == "pl";
        // PL i EN w kodzie; pozostałe języki gry z Tlumaczenia.cs (klucz = tekst angielski), brak → angielski.
        internal static string T(string pl, string en) { var j = Jezyk; return j == "pl" ? pl : j == "en" ? en : Tlumaczenia.Daj(en, j); }

        public Mod() { Ustawienia.Wczytaj(); }

        public void OnEnabled()
        {
            Ustawienia.Wczytaj();
            HarmonyHelper.DoOnHarmonyReady(Latki.Zastosuj);
            Powitanie.PokazWMenu();
        }

        public void OnDisabled()
        {
            Powitanie.Usun();
            if (HarmonyHelper.IsHarmonyInstalled) Latki.Cofnij();
        }

        public void OnSettingsUI(UIHelperBase helper)
        {
            try { OpcjeNerdTV(helper); return; }
            catch (Exception e) { Debug.LogError("[Watki] opcje NerdTV – zwykłe opcje gry: " + e); }
            OpcjeGry(helper);
        }

        // Strona opcji w zielonym stylu NerdTV (_ModWspolne\WspolneOpcje.cs), układ liczony ręcznie.
        // Te same teksty co w OpcjeGry; długi tekst pola dzielony na napis przełącznika i opis pod nim.
        static void OpcjeNerdTV(UIHelperBase helper)
        {
            var s = new NerdTVWspolne.StronaOpcji(helper);
            int cpu = SystemInfo.processorCount;
            s.Grupa(string.Format(T("Symulacja na wielu rdzeniach (procesor: {0} wątków)", "Simulation on many cores (CPU: {0} threads)"), cpu));
            // 08.12: bez suwaków wątków i limitu – mod sam dobiera wątki z 75% procesora (ręcznie tylko w Watki.txt).
            s.Opis(OpisAuto(), false);
            Ustawienia.Pole(s, "stream", T(TekstStreamuPL, TekstStreamuEN));
            Ustawienia.Pole(s, "pojazdy_watki", T(
                "Pojazdy na wielu wątkach – ruch samochodów, autobusów, pociągów liczony równolegle w kafelkach miasta. Działa z TM:PE; wyłącza się sam przy innych modach zmieniających ruch pojazdów.",
                "Vehicles on many threads – cars, buses and trains are simulated in parallel, tile by tile. Works with TM:PE; turns itself off with other mods that change vehicle movement."));
            Ustawienia.Pole(s, "postacie_watki", T(
                "Piesi i zwierzęta na wielu wątkach – ruch postaci liczony równolegle tak samo jak pojazdy.",
                "Pedestrians and animals on many threads – movement of citizens is simulated in parallel like vehicles."));
            Ustawienia.Pole(s, "budynki_watki", T(
                "Budynki na wielu wątkach – produkcja, zatrudnienie i usługi budynków liczone równolegle.",
                "Buildings on many threads – production, jobs and services of buildings are simulated in parallel."));
            Ustawienia.Pole(s, "mieszkancy_watki", T(TekstMieszkancowPL, TekstMieszkancowEN));
            Ustawienia.Pole(s, "mapy_wplywow", T(
                "Mapy wpływów (hałas, wartość terenu, zasięg usług) na osobnym wątku, równolegle z pojazdami.",
                "Influence maps (noise, land value, service coverage) on a separate thread, alongside vehicles."));
            Ustawienia.Pole(s, "trasy", string.Format(T(
                "Więcej wątków wyszukiwania tras ({0} zamiast 4) – mniej czekania pojazdów na trasę. Działa po wczytaniu miasta.",
                "More pathfinding threads ({0} instead of 4) – vehicles wait less for a route. Applies when a city is loaded."), Sciezki.Docelowo));
            Ustawienia.Pole(s, "petle_pojazdow", T(
                "Szybsze pętle pojazdów – gra przegląda tylko istniejące pojazdy zamiast całej tablicy.",
                "Faster vehicle loops – the game visits only existing vehicles instead of the whole array."));

            s.Grupa(T("Płynność (mniej ścinek)", "Smoothness (fewer stutters)"));
            Ustawienia.Pole(s, "interfejs", T(
                "Interfejs bez śmieci w pamięci – naprawia wyciek buforów rysowania i zbędne tworzenie danych w interfejsie gry. Wygląd bez zmian. Działa po ponownym uruchomieniu gry.",
                "Garbage-free interface – fixes a leak of draw buffers and needless allocations in the game UI. Looks the same. Applies after restarting the game."));
            Ustawienia.Pole(s, "balast", string.Format(T(
                "Rzadsze odśmiecanie pamięci – rezerwa do {0} MB RAM (zależnie od wolnej pamięci), więc gra rzadziej zatrzymuje się na sprzątanie pamięci.",
                "Less frequent garbage collection – a reserve of up to {0} MB RAM (depending on free memory), so the game pauses to clean memory less often."), Balast.Rozmiar()));
            Ustawienia.Pole(s, "priorytet", T(
                "Podwyższony priorytet gry – programy w tle nie zabierają rdzeni symulacji. Działa po wczytaniu miasta.",
                "Higher game priority – background programs don't steal cores from the simulation. Applies when a city is loaded."));
            Ustawienia.Pole(s, "komunikat", T(
                "Wycisz powtarzany komunikat „Vehicle not found” w logu gry (mniej śmieci w pamięci).",
                "Silence the repeated \"Vehicle not found\" message in the game log (less garbage in memory)."));
            Ustawienia.Pole(s, "rowne_tempo", T(TekstTempaPL, TekstTempaEN));
            Ustawienia.Pole(s, "drzewa", T(TekstDrzewPL, TekstDrzewEN));

            s.Grupa(T("Podgląd", "Overlay"));
            s.Checkbox(T("Pokaż podgląd wątków (skrót: Alt+W)", "Show thread overlay (shortcut: Alt+W)"), Podglad.Widoczny, v => Podglad.Widoczny = v);
            if (Scinki.Wlaczone || Scinki.TrybDewelopera)
                s.Checkbox("Rejestrator scinek w output_log (diagnostyka dewelopera)", Scinki.Wlaczone, v => { Scinki.Wlaczone = v; if (!v) try { Scinki.Wylacz(); } catch { } });
            s.Zakoncz();
        }

        // Etap F – ten sam tekst na obu stronach opcji (klucz tłumaczeń = tekst angielski).
        const string TekstMieszkancowPL = "Mieszkańcy na wielu wątkach – starzenie, zdrowie, praca, szkoła i rodziny mieszkańców liczone równolegle, wg kafelka domu. Turyści i mieszkańcy zmienieni przez inne mody liczą się po staremu.";
        const string TekstMieszkancowEN = "Residents on many threads – ageing, health, jobs, school and families of residents are simulated in parallel, grouped by home tile. Tourists and residents changed by other mods use the normal path.";

        const string TekstTempaPL = "Równe tempo ruchu – auta i ludzie na ekranie jadą stałym tempem zamiast przyspieszać i zwalniać, gdy symulacja nie nadąża za wybraną prędkością gry.";
        const string TekstTempaEN = "Even motion pace – cars and people on screen move at a steady pace instead of speeding up and slowing down when the simulation can't keep up with the chosen game speed.";
        const string TekstDrzewPL = "Szybsze drzewa – obraz dalekich drzew przerysowywany dopiero po wyraźnym ruchu słońca albo kamery (wygląd bez zmian, mniej spadków FPS).";
        const string TekstDrzewEN = "Faster trees – distant tree images are redrawn only after a noticeable sun or camera movement (looks the same, fewer FPS drops).";

        const string TekstStreamuPL = "Tryb streamu – mod oddaje część procesora programowi do streamowania lub nagrywania (OBS, Streamlabs itp.). Symulacja zwalnia trochę, ale obraz gry i stream zostają płynne. Działa od razu.";
        const string TekstStreamuEN = "Streaming mode – the mod leaves part of the CPU to your streaming or recording software (OBS, Streamlabs, etc.). The simulation slows down a little, but the game picture and the stream stay smooth. Applies immediately.";

        static string OpisAuto() => string.Format(T(
            "Mod sam dobiera liczbę wątków do procesora: teraz {0} wątków symulacji i {1} wątków tras. Używa najwyżej 75% procesora – reszta zostaje na obraz, system i inne programy, więc komputer się nie przycina.",
            "The mod picks the number of threads for your CPU by itself: now {0} simulation threads and {1} pathfinding threads. It uses at most 75% of the CPU – the rest is left for the picture, the system and other programs, so the computer doesn't stutter."),
            PojazdyRownolegle.WatkiAuto, LimitProcesora.Trasy);

        static string ProcentTekst(int v) => v + "%" + (v == LimitProcesora.Domyslnie ? " – " + T("zalecane", "recommended")
            : v >= LimitProcesora.Max ? " – " + T("maksimum", "maximum") : "");
        const string TekstPelnyPL = "Najwyżej 80%: zawsze zostaje zapas procesora na obraz, system i inne programy – przy 100% przycinałby się cały komputer.";
        const string TekstPelnyEN = "At most 80%: there is always CPU headroom left for the picture, the system and other programs – at 100% the whole computer would stutter.";

        static string OpisLimitu() => string.Format(T(
            "Mod uruchamia najwyżej tyle wątków (symulacja + trasy), ile mieści się w tej części procesora – reszta zostaje dla systemu i innych programów. Teraz: {0} wątków symulacji, {1} wątków tras. Zmiana działa po ponownym uruchomieniu gry.",
            "The mod runs at most as many threads (simulation + pathfinding) as fit in this share of the CPU – the rest is left for the system and other programs. Now: {0} simulation threads, {1} pathfinding threads. Change applies after restarting the game."),
            PojazdyRownolegle.WatkiAuto, LimitProcesora.Trasy) + " " + T(TekstPelnyPL, TekstPelnyEN);

        // Zapasowe zwykłe opcje gry – gdy strona NerdTV się nie zbuduje.
        static void OpcjeGry(UIHelperBase helper)
        {
            int cpu = SystemInfo.processorCount;
            var r = helper.AddGroup(string.Format(T("Symulacja na wielu rdzeniach (procesor: {0} wątków)", "Simulation on many cores (CPU: {0} threads)"), cpu));
            r.AddGroup(OpisAuto());
            Ustawienia.Pole(r, "stream", T(TekstStreamuPL, TekstStreamuEN));
            Ustawienia.Pole(r, "pojazdy_watki", T(
                "Pojazdy na wielu wątkach – ruch samochodów, autobusów, pociągów liczony równolegle w kafelkach miasta. Działa z TM:PE; wyłącza się sam przy innych modach zmieniających ruch pojazdów.",
                "Vehicles on many threads – cars, buses and trains are simulated in parallel, tile by tile. Works with TM:PE; turns itself off with other mods that change vehicle movement."));
            Ustawienia.Pole(r, "postacie_watki", T(
                "Piesi i zwierzęta na wielu wątkach – ruch postaci liczony równolegle tak samo jak pojazdy.",
                "Pedestrians and animals on many threads – movement of citizens is simulated in parallel like vehicles."));
            Ustawienia.Pole(r, "budynki_watki", T(
                "Budynki na wielu wątkach – produkcja, zatrudnienie i usługi budynków liczone równolegle.",
                "Buildings on many threads – production, jobs and services of buildings are simulated in parallel."));
            Ustawienia.Pole(r, "mieszkancy_watki", T(TekstMieszkancowPL, TekstMieszkancowEN));
            Ustawienia.Pole(r, "mapy_wplywow", T(
                "Mapy wpływów (hałas, wartość terenu, zasięg usług) na osobnym wątku, równolegle z pojazdami.",
                "Influence maps (noise, land value, service coverage) on a separate thread, alongside vehicles."));
            Ustawienia.Pole(r, "trasy", string.Format(T(
                "Więcej wątków wyszukiwania tras ({0} zamiast 4) – mniej czekania pojazdów na trasę. Działa po wczytaniu miasta.",
                "More pathfinding threads ({0} instead of 4) – vehicles wait less for a route. Applies when a city is loaded."), Sciezki.Docelowo));
            Ustawienia.Pole(r, "petle_pojazdow", T(
                "Szybsze pętle pojazdów – gra przegląda tylko istniejące pojazdy zamiast całej tablicy.",
                "Faster vehicle loops – the game visits only existing vehicles instead of the whole array."));

            var p = helper.AddGroup(T("Płynność (mniej ścinek)", "Smoothness (fewer stutters)"));
            Ustawienia.Pole(p, "interfejs", T(
                "Interfejs bez śmieci w pamięci – naprawia wyciek buforów rysowania i zbędne tworzenie danych w interfejsie gry. Wygląd bez zmian. Działa po ponownym uruchomieniu gry.",
                "Garbage-free interface – fixes a leak of draw buffers and needless allocations in the game UI. Looks the same. Applies after restarting the game."));
            Ustawienia.Pole(p, "balast", string.Format(T(
                "Rzadsze odśmiecanie pamięci – rezerwa do {0} MB RAM (zależnie od wolnej pamięci), więc gra rzadziej zatrzymuje się na sprzątanie pamięci.",
                "Less frequent garbage collection – a reserve of up to {0} MB RAM (depending on free memory), so the game pauses to clean memory less often."), Balast.Rozmiar()));
            Ustawienia.Pole(p, "priorytet", T(
                "Podwyższony priorytet gry – programy w tle nie zabierają rdzeni symulacji. Działa po wczytaniu miasta.",
                "Higher game priority – background programs don't steal cores from the simulation. Applies when a city is loaded."));
            Ustawienia.Pole(p, "komunikat", T(
                "Wycisz powtarzany komunikat „Vehicle not found” w logu gry (mniej śmieci w pamięci).",
                "Silence the repeated \"Vehicle not found\" message in the game log (less garbage in memory)."));
            Ustawienia.Pole(p, "rowne_tempo", T(TekstTempaPL, TekstTempaEN));
            Ustawienia.Pole(p, "drzewa", T(TekstDrzewPL, TekstDrzewEN));

            var i2 = helper.AddGroup(T("Podgląd", "Overlay"));
            i2.AddCheckbox(T("Pokaż podgląd wątków (skrót: Alt+W)", "Show thread overlay (shortcut: Alt+W)"), Podglad.Widoczny, v => Podglad.Widoczny = v);
            if (Scinki.Wlaczone || Scinki.TrybDewelopera)
                i2.AddCheckbox("Rejestrator scinek w output_log (diagnostyka dewelopera)", Scinki.Wlaczone, v => { Scinki.Wlaczone = v; if (!v) try { Scinki.Wylacz(); } catch { } });
        }
    }

    public sealed class Ladowanie : LoadingExtensionBase
    {
        public override void OnCreated(ILoading loading) { if (!Latki.Niezgodny) Utworzono(); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Utworzono() => Pojazdy.Brudne = true;

        private GameObject podglad;
        private static bool listyZalozone;

        // Ciało w osobnych metodach (NoInlining): gdy DLL nie pasuje do typów gry, już samo skompilowanie metody
        // odwołującej się do pól gry rzuca wyjątek – sprawdzenie musi stać w metodzie, która ich nie dotyka.
        public override void OnLevelLoaded(LoadMode mode)
        {
            if (Latki.Niezgodny) { Komunikat(); return; }
            Wczytano();
        }

        private static void Komunikat()
        {
            try
            {
                var okno = UIView.library.ShowModal<ExceptionPanel>("ExceptionPanel");
                okno.SetMessage("Multi-Core Simulation Boost",
                    Mod.T("Mod jest wyłączony w tej sesji: Limit Changer (pełny tryb) nie przerobił jego pliku – zwykle po awaryjnym zamknięciu gry. "
                        + "Zamknij grę normalnie i uruchom ją ponownie, a mod zadziała. Miasto działa dalej bez przyspieszenia.",
                        "The mod is disabled this session: Limit Changer (full mode) did not convert its file – usually after the game was closed abnormally. "
                        + "Close the game normally and start it again, and the mod will work. The city keeps running without the speed-up.")
                        + "\n\n" + Latki.PowodNiezgodnosci, false);
            }
            catch (Exception e) { Debug.LogError("[Watki] Komunikat niezgodności: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Wczytano()
        {
            Pojazdy.Brudne = true;
            Petle.Reset();
            // 07.12: NIE przypinać głównego wątku Unity do rdzeni P – tam pracują robotnicy z wyższym priorytetem, wątek obrazu
            // czekał na rdzeń w trakcie faz → spadek FPS i ścinki (zgłoszenie użytkownika). Przypięty zostaje tylko wątek symulacji.
            if (Scinki.TrybDewelopera) Kroki.Zaloz();   // pomiar menedżerów – tylko u dewelopera
            Teren.Zaloz();
            Woda.Zaloz(new HarmonyLib.Harmony(Latki.ID));
            // 09.12: sprawdzenie łatek innych modów dopiero po OnLevelLoaded WSZYSTKICH modów (PrzejsciePost) – Real Time
            // zakłada swoje 27 łatek we własnym OnLevelLoaded, ~2 s po naszym, i wcześniej w ogóle ich nie widzieliśmy.
            PojazdyRownolegle.ZgodnoscPoWczytaniu = true;
            try { Sciezki.Dodaj(); }
            catch (System.Exception e) { Debug.LogError("[Watki] Wątki tras: " + e); }
            try { Rownolegle.Przygotuj(); }
            catch (System.Exception e) { Rownolegle.Wlaczone = false; Debug.LogError("[Watki] Etap B nieaktywny: " + e); }
            if (podglad == null)
            {
                podglad = new GameObject("WatkiPodglad");
                podglad.AddComponent<Podglad>();
                if (Scinki.Wlaczone)
                {
                    try { Scinki.Wlacz(); podglad.AddComponent<Rejestrator>(); }
                    catch (System.Exception e) { Debug.LogError("[Watki] Rejestrator ścinek: " + e); }
                }
            }
            Priorytet.Wlacz();
            if (Scinki.TrybDewelopera && !PojazdyRownolegle.pomiarPorazek)
                try { PomiarPorazek.Zastosuj(new HarmonyLib.Harmony("pl.nerdtv.watki.pomiarpf")); PojazdyRownolegle.pomiarPorazek = true; }
                catch (System.Exception e) { Debug.LogError("[Watki] Pomiar PathfindFailure: " + e); }
            // Pomiar aut bardzo spowalnia grę (14 kl/s) – włączać ręcznie tylko do diagnozy.
            if (PomiarAut.Wlacz && !PomiarAut.Aktywny)
                try { PomiarAut.Zastosuj(new HarmonyLib.Harmony(PomiarAut.Wlasciciel)); }
                catch (System.Exception e) { Debug.LogError("[Watki] Pomiar aut: " + e); }
            try { SzybkieWyjazdy.Zastosuj(new HarmonyLib.Harmony(SzybkieWyjazdy.Wlasciciel), Latki.Zgodni); }
            catch (System.Exception e) { Debug.LogError("[Watki] Szybkie wyjazdy: " + e); }
            // Prąd i woda równolegle: test 09.12 bez mierzalnego zysku (167–182 vs 170–180 kl/s) – wyłączone.
            if (PradWoda.Wlacz) try { PradWoda.Zastosuj(new HarmonyLib.Harmony(PradWoda.Wlasciciel)); }
            catch (System.Exception e) { Debug.LogError("[Watki] Prąd i woda równolegle: " + e); }
            try
            {
                if (!listyZalozone) { ListyPostaci.Zastosuj(new HarmonyLib.Harmony("pl.nerdtv.watki.listy")); listyZalozone = true; }
                ListyPostaci.Odbuduj();
            }
            catch (System.Exception e) { ListyPostaci.Wlaczone = false; Debug.LogError("[Watki] Listy postaci: " + e); }
            try { KoloryBudynkow.Zastosuj(new HarmonyLib.Harmony("pl.nerdtv.watki.kolory")); }
            catch (System.Exception e) { KoloryBudynkow.Wlaczone = false; Debug.LogError("[Watki] Kolory budynków: " + e); }
            try { Balast.Wlacz(); }
            catch (System.Exception e) { Debug.LogError("[Watki] Balast pamięci: " + e); }
        }

        public override void OnLevelUnloading()
        {
            if (Latki.Niezgodny) return;
            Rozladowano();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Rozladowano()
        {
            Pojazdy.Aktywne = false;
            try { Scinki.Wylacz(); } catch { }
            Balast.Wylacz();
            Priorytet.Wylacz();
            if (podglad != null) UnityEngine.Object.Destroy(podglad);
            podglad = null;
        }
    }

    internal static class Latki
    {
        internal const string ID = "pl.watki.symulacja";

        // Właściciele łatek na VehicleManager.SimulationStepImpl, z którymi zamiennik jest zgodny:
        // Limit Changer tylko podmienia stałe rozmiaru (zamiennik liczy je z m_size), profiler tylko mierzy czas,
        // Multi-Core Loading Boost („nerdtv.wczytywanie.krok”) też tylko mierzy czas pierwszego kroku po wczytaniu
        // (prefiks/postfiks ze stoperem, nic nie zmienia) – wcześniej wyłączał przez to pętle pojazdów na całą grę.
        internal static readonly HashSet<string> Zgodni = new HashSet<string> { ID, "pl.citygiant.limitybezgranic", "pl.watki.profiler", "nerdtv.wczytywanie.krok",
            "nerdtv.watki.scinki", PomiarAut.Wlasciciel, SzybkieWyjazdy.Wlasciciel, PradWoda.Wlasciciel };   // nasz pomiar ścinek (tylko odczyt czasu) – od 09.12 widoczny, bo sprawdzamy po OnLevelLoaded wszystkich

        private static Harmony harmony;

        // Limit Changer w pełnym trybie zmienia typy tablic gry (Array16 → Array32) i przerabia DLL innych modów, także nasz.
        // Gdy nasz DLL nie został przerobiony (np. po awaryjnym zamknięciu gry), każde odwołanie do tych pól rzuca
        // MissingFieldException – wcześniej co klatkę, a pojazdy przestawały się poruszać. Wtedy nie zakładamy żadnych łatek.
        internal static bool Niezgodny;
        internal static string PowodNiezgodnosci;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ProbaPol(VehicleManager v, CitizenManager c, BuildingManager b, NetManager n)
        {
            object x = v.m_vehicles; x = v.m_parkedVehicles; x = c.m_instances; x = b.m_buildings; x = n.m_segments; x = n.m_nodes;
        }

        internal static bool SprawdzTypyGry()
        {
            try { ProbaPol(null, null, null, null); }
            catch (NullReferenceException) { }
            catch (Exception e)
            {
                if (!(e is MissingFieldException || e is MissingMethodException || e is TypeLoadException)) return true;
                Niezgodny = true;
                PowodNiezgodnosci = e.Message;
                Debug.LogError("[Watki] Ten plik moda nie pasuje do typów gry (Limit Changer, pełny tryb: DLL nieprzerobiony) – "
                    + "mod wyłączony do następnego uruchomienia gry. " + e.Message);
            }
            return !Niezgodny;
        }

        internal static void Zastosuj()
        {
            if (harmony != null) return;
            if (!SprawdzTypyGry()) return;
            harmony = new Harmony(ID);
#if WATKI_PATCH_REPORT
            PatchAnalysis.PatchReport.Begin();
#endif
            try
            {
                harmony.Patch(AccessTools.Method(typeof(VehicleManager), "SimulationStepImpl"),
                    prefix: new HarmonyMethod(typeof(Pojazdy), nameof(Pojazdy.KrokPrefix)));
                // Postfix z numerem nowego pojazdu – wersja zgodna z typem parametru w grze (ushort albo uint po przeróbce).
                var utworz = AccessTools.Method(typeof(VehicleManager), "CreateVehicle");
                var typNumeru = utworz.GetParameters()[0].ParameterType.GetElementType();
                MethodInfo postfixUtworz = null;
                foreach (var kandydat in new[] { nameof(Pojazdy.UtworzonoPostfix16), nameof(Pojazdy.UtworzonoPostfix32) })
                {
                    var m = typeof(Pojazdy).GetMethod(kandydat, BindingFlags.Static | BindingFlags.NonPublic);
                    if (m != null && m.GetParameters()[1].ParameterType.GetElementType() == typNumeru) postfixUtworz = m;
                }
                if (postfixUtworz == null) throw new Exception("nieznany typ numeru pojazdu w CreateVehicle: " + typNumeru);
                harmony.Patch(utworz, postfix: new HarmonyMethod(postfixUtworz));
                Debug.Log("[Watki] CreateVehicle: numer pojazdu typu " + typNumeru.Name);
                harmony.Patch(AccessTools.Method(typeof(SimulationManager), "SimulationStep"),
                    prefix: new HarmonyMethod(typeof(Podglad), nameof(Podglad.SymulacjaPrefix)),
                    postfix: new HarmonyMethod(typeof(Podglad), nameof(Podglad.SymulacjaPostfix)));
                var sciezka = AccessTools.Method(typeof(PathFind), "PathFindImplementation");
                if (sciezka != null) harmony.Patch(sciezka, prefix: new HarmonyMethod(typeof(Podglad), nameof(Podglad.SciezkaPrefix)));
                // TM:PE liczy trasy własną klasą CustomPathFind (osobne wątki) – bez tego panel nie pokazywał wierszy „Trasy”
                // przy włączonym TM:PE (08.12). Tylko podgląd: prefiks zapisuje numer wątku i rdzeń, nic nie zmienia w trasowaniu.
                try
                {
                    foreach (var a in System.AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (a.GetName().Name != "TrafficManager") continue;
                        System.Type typ = null;
                        try { typ = System.Linq.Enumerable.FirstOrDefault(a.GetTypes(), t => t.Name == "CustomPathFind"); }
                        catch (ReflectionTypeLoadException e) { typ = System.Linq.Enumerable.FirstOrDefault(e.Types, t => t != null && t.Name == "CustomPathFind"); }
                        var m = typ?.GetMethod("PathFindImplementation", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                        if (m != null) { harmony.Patch(m, prefix: new HarmonyMethod(typeof(Podglad), nameof(Podglad.SciezkaPrefix))); Debug.Log("[Watki] Podgląd: wątki tras TM:PE widoczne w panelu"); }
                    }
                }
                catch (System.Exception e) { Debug.LogWarning("[Watki] Podgląd tras TM:PE: " + e.Message); }
                try { HamulecTras.Zastosuj(harmony); }
                catch (System.Exception e) { Debug.LogError("[Watki] Hamulec tras: " + e); }
                try { TrasyTmpe.Zastosuj(harmony); }
                catch (System.Exception e) { Debug.LogError("[Watki] Trasy TM:PE: " + e); }
                try { Zegar.Zastosuj(harmony); }
                catch (System.Exception e) { Debug.LogError("[Watki] Zegar obrazu: " + e); }
                try { DrzewaSlonce.Zastosuj(harmony); }
                catch (System.Exception e) { Debug.LogError("[Watki] Drzewa: " + e); }
                try { Plynnosc.Zastosuj(harmony); }
                catch (System.Exception e) { Debug.LogError("[Watki] Pomiar płynności: " + e); }
                try { SzybkieObce.Zastosuj(harmony); }
                catch (System.Exception e) { Debug.LogError("[Watki] Szybkie wersje innych modów: " + e); }
                try { InterfejsBezSmieci.Zastosuj(harmony); }
                catch (System.Exception e) { Debug.LogError("[Watki] Interfejs bez śmieci: " + e); }
                Rownolegle.Zastosuj(harmony);
                PojazdyRownolegle.Zastosuj(harmony);
                harmony.Patch(AccessTools.Method(typeof(Building), "RemoveOwnVehicle"),
                    prefix: new HarmonyMethod(typeof(Komunikaty), nameof(Komunikaty.RemoveOwnVehiclePrefix)));
                // Przejście (wyjście z miasta / wczytanie): fazy na jednym wątku, zanim mody zaczną zmieniać łatki.
                var wyj = AccessTools.Method(typeof(LoadingWrapper), "OnLevelUnloading");
                var wcz = AccessTools.Method(typeof(LoadingWrapper), "OnLevelLoaded");
                if (wyj != null) harmony.Patch(wyj, prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(PojazdyRownolegle.PrzejsciePre)) { priority = Priority.First });
                if (wcz != null) harmony.Patch(wcz, prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(PojazdyRownolegle.PrzejsciePre)) { priority = Priority.First },
                    postfix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(PojazdyRownolegle.PrzejsciePost)) { priority = Priority.Last });
                Debug.Log("[Watki] Ochrona przejścia: " + (wyj != null && wcz != null ? "założona" : "BRAK metod LoadingWrapper"));
                var dane = AccessTools.Method(typeof(VehicleManager.Data), "AfterDeserialize");
                if (dane != null) harmony.Patch(dane, postfix: new HarmonyMethod(typeof(Pojazdy), nameof(Pojazdy.Wczytano)));
            }
            catch (Exception e)
            {
                Debug.LogError("[Watki] Nie udało się założyć łatek – mod nieaktywny: " + e);
                Cofnij();
            }
        }

        internal static void Cofnij()
        {
            Pojazdy.Aktywne = false;
#if WATKI_PATCH_REPORT
            PatchAnalysis.PatchReport.Stop();
#endif
            harmony?.UnpatchAll(ID);
            harmony = null;
        }

        // Po wczytaniu miasta (wszystkie mody już założyły łatki): włącz zamiennik tylko gdy nikt inny nie zmienia tej metody.
        internal static void SprawdzZgodnosc()
        {
            Pojazdy.Aktywne = false;
            if (harmony == null) return;
            var info = Harmony.GetPatchInfo(AccessTools.Method(typeof(VehicleManager), "SimulationStepImpl"));
            var obcy = new List<string>();
            Pojazdy.Healkit = null;
            if (info != null)
                foreach (var p in Polacz(info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers))
                {
                    if (Zgodni.Contains(p.owner)) continue;
                    // Healkit: transpiler opakowuje VehicleAI.SimulationStep w try/catch z oknem błędu – odwzorowane w zamienniku.
                    if (p.owner == "strad.healkitMod.v1" && p.PatchMethod.DeclaringType?.FullName == "HealkitMod.Patches.VehicleManagerPatch")
                    {
                        Pojazdy.Healkit = p.PatchMethod.DeclaringType.Assembly.GetType("HealkitMod.HealkitException");
                        if (Pojazdy.Healkit != null) continue;
                    }
                    if (!obcy.Contains(p.owner)) obcy.Add(p.owner);
                }
            uint rozmiar = ColossalFramework.Singleton<VehicleManager>.instance.m_vehicles.m_size;
            if (obcy.Count > 0)
                Debug.LogWarning("[Watki] Pętle pojazdów: wyłączone – inny mod zmienia VehicleManager.SimulationStepImpl: " + string.Join(", ", obcy.ToArray()));
            else if (rozmiar % 1024 != 0)
                Debug.LogWarning("[Watki] Pętle pojazdów: wyłączone – nietypowy rozmiar tablicy " + rozmiar);
            else
            {
                PojazdyRownolegle.SprawdzZgodnosc(Zgodni);
                Pojazdy.Aktywne = true;
                Debug.Log("[Watki] Pętle pojazdów: aktywne (tablica " + rozmiar + (Pojazdy.Healkit != null ? ", zgodność z Healkit" : "") + ").");
            }
        }

        private static IEnumerable<Patch> Polacz(params IEnumerable<Patch>[] listy)
        {
            foreach (var l in listy) if (l != null) foreach (var p in l) yield return p;
        }
    }
}
