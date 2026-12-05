using System;
using System.Collections.Generic;
using System.Reflection;
using CitiesHarmony.API;
using HarmonyLib;
using ICities;
using UnityEngine;

namespace Watki
{
    public sealed class Mod : IUserMod
    {
        internal const string Nazwa = "Multi-Core Simulation Boost";
        internal const string Wersja = "1.0.4 TEST";
        public string Name => Nazwa + " " + Wersja;
        public string Description => T("Szybsza symulacja dużych miast: wiele rdzeni procesora i mniej ścinek.",
                                       "Faster simulation of big cities: many CPU cores and fewer stutters.");

        internal static bool PL
        {
            get
            {
                try { var j = ColossalFramework.Globalization.LocaleManager.instance.language; return j != null && j.StartsWith("pl", StringComparison.OrdinalIgnoreCase); }
                catch { return false; }
            }
        }
        internal static string T(string pl, string en) => PL ? pl : en;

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
            int cpu = SystemInfo.processorCount;
            var r = helper.AddGroup(T("Symulacja na wielu rdzeniach (procesor: " + cpu + " wątków)", "Simulation on many cores (CPU: " + cpu + " threads)"));
            var opcje = new string[Math.Max(2, cpu)];
            opcje[0] = T("Automatycznie (" + PojazdyRownolegle.WatkiAuto + ") – zalecane", "Automatic (" + PojazdyRownolegle.WatkiAuto + ") – recommended");
            for (int i = 1; i < opcje.Length; i++) opcje[i] = i.ToString();
            var lista = r.AddDropdown(T("Wątki symulacji (zmiana działa po ponownym uruchomieniu gry)", "Simulation threads (change applies after restarting the game)"),
                opcje, Mathf.Clamp(PojazdyRownolegle.WatkiUzytkownika, 0, opcje.Length - 1),
                i => { PojazdyRownolegle.WatkiUzytkownika = i; Ustawienia.Zapisz(); }) as ColossalFramework.UI.UIDropDown;
            if (lista != null) { lista.width = 380; lista.listWidth = 380; }
            Ustawienia.Pole(r, "pojazdy_watki", T(
                "Pojazdy na wielu wątkach – ruch samochodów, autobusów, pociągów liczony równolegle w kafelkach miasta. Wyłącza się sam przy modach zmieniających ruch (np. TM:PE).",
                "Vehicles on many threads – cars, buses and trains are simulated in parallel, tile by tile. Turns itself off with mods that change traffic (e.g. TM:PE)."));
            Ustawienia.Pole(r, "postacie_watki", T(
                "Piesi i zwierzęta na wielu wątkach – ruch postaci liczony równolegle tak samo jak pojazdy.",
                "Pedestrians and animals on many threads – movement of citizens is simulated in parallel like vehicles."));
            Ustawienia.Pole(r, "budynki_watki", T(
                "Budynki na wielu wątkach – produkcja, zatrudnienie i usługi budynków liczone równolegle.",
                "Buildings on many threads – production, jobs and services of buildings are simulated in parallel."));
            Ustawienia.Pole(r, "mapy_wplywow", T(
                "Mapy wpływów (hałas, wartość terenu, zasięg usług) na osobnym wątku, równolegle z pojazdami.",
                "Influence maps (noise, land value, service coverage) on a separate thread, alongside vehicles."));
            Ustawienia.Pole(r, "trasy", T(
                "Więcej wątków wyszukiwania tras (" + Sciezki.Docelowo + " zamiast 4) – mniej czekania pojazdów na trasę. Działa po wczytaniu miasta.",
                "More pathfinding threads (" + Sciezki.Docelowo + " instead of 4) – vehicles wait less for a route. Applies when a city is loaded."));
            Ustawienia.Pole(r, "petle_pojazdow", T(
                "Szybsze pętle pojazdów – gra przegląda tylko istniejące pojazdy zamiast całej tablicy.",
                "Faster vehicle loops – the game visits only existing vehicles instead of the whole array."));

            var p = helper.AddGroup(T("Płynność (mniej ścinek)", "Smoothness (fewer stutters)"));
            Ustawienia.Pole(p, "interfejs", T(
                "Interfejs bez śmieci w pamięci – naprawia wyciek buforów rysowania i zbędne tworzenie danych w interfejsie gry. Wygląd bez zmian. Działa po ponownym uruchomieniu gry.",
                "Garbage-free interface – fixes a leak of draw buffers and needless allocations in the game UI. Looks the same. Applies after restarting the game."));
            Ustawienia.Pole(p, "balast", T(
                "Rzadsze odśmiecanie pamięci – rezerwa do " + Balast.Rozmiar() + " MB RAM (zależnie od wolnej pamięci), więc gra rzadziej zatrzymuje się na sprzątanie pamięci.",
                "Less frequent garbage collection – a reserve of up to " + Balast.Rozmiar() + " MB RAM (depending on free memory), so the game pauses to clean memory less often."));
            Ustawienia.Pole(p, "priorytet", T(
                "Podwyższony priorytet gry – programy w tle nie zabierają rdzeni symulacji. Działa po wczytaniu miasta.",
                "Higher game priority – background programs don't steal cores from the simulation. Applies when a city is loaded."));
            Ustawienia.Pole(p, "komunikat", T(
                "Wycisz powtarzany komunikat „Vehicle not found” w logu gry (mniej śmieci w pamięci).",
                "Silence the repeated \"Vehicle not found\" message in the game log (less garbage in memory)."));

            var i2 = helper.AddGroup(T("Podgląd", "Overlay"));
            i2.AddCheckbox(T("Pokaż podgląd wątków (skrót: Alt+W)", "Show thread overlay (shortcut: Alt+W)"), Podglad.Widoczny, v => Podglad.Widoczny = v);
            if (Scinki.Wlaczone || Scinki.TrybDewelopera)
                i2.AddCheckbox("Rejestrator scinek w output_log (diagnostyka dewelopera)", Scinki.Wlaczone, v => { Scinki.Wlaczone = v; if (!v) try { Scinki.Wylacz(); } catch { } });
        }
    }

    public sealed class Ladowanie : LoadingExtensionBase
    {
        public override void OnCreated(ILoading loading) => Pojazdy.Brudne = true;

        private GameObject podglad;

        public override void OnLevelLoaded(LoadMode mode)
        {
            Pojazdy.Brudne = true;
            Latki.SprawdzZgodnosc();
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
            try { Balast.Wlacz(); }
            catch (System.Exception e) { Debug.LogError("[Watki] Balast pamięci: " + e); }
        }

        public override void OnLevelUnloading()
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
        // Limit Changer tylko podmienia stałe rozmiaru (zamiennik liczy je z m_size), profiler tylko mierzy czas.
        private static readonly HashSet<string> Zgodni = new HashSet<string> { ID, "pl.citygiant.limitybezgranic", "pl.watki.profiler" };

        private static Harmony harmony;

        internal static void Zastosuj()
        {
            if (harmony != null) return;
            harmony = new Harmony(ID);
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
                try { InterfejsBezSmieci.Zastosuj(harmony); }
                catch (System.Exception e) { Debug.LogError("[Watki] Interfejs bez śmieci: " + e); }
                Rownolegle.Zastosuj(harmony);
                PojazdyRownolegle.Zastosuj(harmony);
                harmony.Patch(AccessTools.Method(typeof(Building), "RemoveOwnVehicle"),
                    prefix: new HarmonyMethod(typeof(Komunikaty), nameof(Komunikaty.RemoveOwnVehiclePrefix)));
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
