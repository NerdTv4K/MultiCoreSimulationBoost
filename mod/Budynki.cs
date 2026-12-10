using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Etap E (eksperymentalny): SimulationStep budynków z bieżącej porcji (1/256 tablicy) liczony na kilku wątkach,
    // tym samym podziałem na kafelki 400 m i czterema fazami co pojazdy.
    // Wspólne dane:
    //  • zdarzenia AI budynków (transfery, bufory materiałów…), metody menedżerów gry, metody struktur dzielnic/parków,
    //    zmiany mieszkańców i ich jednostek – pod wspólną blokadą (po kolei, jak w grze);
    //  • zapisy „x += …”, „x |= …”, „x++” wprost w kodzie AI budynków (np. statystyki dzielnic) – transpiler otacza każdy
    //    taki odczyt-zmiana-zapis tą samą blokadą; pomijane są tylko zapisy do własnego budynku (parametr ref Building) i zmiennych lokalnych.
    internal static partial class PojazdyRownolegle
    {
        internal static volatile bool BudynkiWlaczone = true;
        internal static bool BudynkiAktywne;
        private static bool budynkiZepsute;
        internal static long StatFazyBudynki, StatAtom;

        private static Building[] budynki;
        internal static long[] PoliczoneBudynki = new long[0];
        [ThreadStatic] private static bool wKrokuBudynkow;
        private static bool budRuszyla, budPoStaremu;
        [ThreadStatic] private static int glebokoscAtom;

        private static readonly HashSet<string> ZdarzeniaBudynku = new HashSet<string>
        {
            "StartTransfer", "ModifyMaterialBuffer", "SetEmptying", "SetEvacuating", "BuildingDeactivated", "ReleaseBuilding", "CreateBuilding",
            "BuildingUpgraded", "BuildingLoaded", "SetProductionRate", "SetStorageMode", "SetFlags", "SetCollapsed", "TryCollapse",
            "ExtinguishFire", "BurnBuilding", "CollapseBuilding", "RemoveCitizen", "AddCitizen", "VisitorEnter", "EnterBuildingAI",
            "ExitBuildingAI", "PathfindSuccess", "PathfindFailure", "AddWorkers", "SetUnitCount", "EnsureCitizenUnits",
            "CreateVehicles", "ReleaseVehicles", "CreatePassengerVehicles", "RemoveOffers", "AddOffers", "SetTouristRatio",
            "UpgradeLevel", "ChangeLevel", "RelocateBuilding", "BuildingRelocated", "SetHistorical", "AddOutgoingOffer", "AddIncomingOffer",
        };

        // Menedżery, których metod NIE bierzemy pod blokadę (własne blokady gry, render, ładowanie).
        private static readonly HashSet<string> MenedzeryBezBlokady = new HashSet<string>
        {
            "SimulationManager", "RenderManager", "LoadingManager", "PathManager", "ThreadingWrapper", "SteamHelper", "UIView",
            "ToolManager", "InfoManager", "AudioManager", "CameraController", "PlatformService",
        };

        static bool Zapytanie(string n) =>
            n.StartsWith("get_") || n.StartsWith("Get") || n.StartsWith("Is") || n.StartsWith("Can") || n.StartsWith("Has") ||
            n.StartsWith("Sample") || n.StartsWith("Check") || n.StartsWith("Count") || n.StartsWith("Find") || n.Contains("Render") ||
            n.StartsWith("Draw") || n.Contains("Prefab") || n == "Awake" || n == "Start" || n == "Update" || n == "LateUpdate" ||
            n == "OnDestroy" || n == "OnGUI" || n == "FixedUpdate" || n == "OnLevelLoaded" || n.Contains("Serializ") ||
            n == "SimulationStepImpl" || n == "SimulationStep" || n == "EarlyUpdateData" || n == "UpdateData" || n == "LateUpdateData" ||
            n.StartsWith("Begin") || n.StartsWith("End") || n == "ToString" || n == "Equals" || n == "GetHashCode" ||
            n == "Unlocked" || n.EndsWith("ClassIndex") || n.StartsWith("Peek") || n.StartsWith("Average") || n.StartsWith("Point") ||
            n.StartsWith("Supports") || n.StartsWith("Wait") ||
            // CitizenUnit.ContainsCitizen tylko czyta 5 pól – było ok. 4500 wejść pod blokadę na klatkę (60% wszystkich).
            n.StartsWith("Contains");

        // Menedżery-liście: ich metody nie wołają niczego pod wspólną blokadą (sprawdzone w kodzie gry), więc mają własne
        // blokady – kolejność zawsze: wspólna → liść, nigdy odwrotnie.
        // Krótkie sekcje wołane tysiące razy na klatkę: blokada wirująca (bez usypiania wątku w systemie), wielowejściowa.
        internal sealed class Wirujaca
        {
            private int wlasciciel, glebokosc;
            internal long Czekanie;   // ticki czekania (pomiar)
            [ThreadStatic] private static int mojId;

            internal void Wejdz()
            {
                int id = mojId;
                if (id == 0) id = mojId = Thread.CurrentThread.ManagedThreadId;
                if (wlasciciel == id) { glebokosc++; return; }
                if (Interlocked.CompareExchange(ref wlasciciel, id, 0) != 0)
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    int n = 0;
                    while (wlasciciel != 0 || Interlocked.CompareExchange(ref wlasciciel, id, 0) != 0)
                    {
                        if (++n < 64) Thread.SpinWait(16);
                        else { Thread.Sleep(0); n = 32; }
                    }
                    long dt = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                    Interlocked.Add(ref StatCzekanieLisci, dt);
                    Interlocked.Add(ref Czekanie, dt);
                }
                glebokosc = 1;
            }

            internal void Wyjdz()
            {
                if (--glebokosc == 0) Interlocked.Exchange(ref wlasciciel, 0);
            }
        }

        internal static readonly Dictionary<Type, Wirujaca> ZamkiLisci = new Dictionary<Type, Wirujaca>
        {
            { typeof(ImmaterialResourceManager), new Wirujaca() }, { typeof(EconomyManager), new Wirujaca() },
            { typeof(WaterManager), new Wirujaca() }, { typeof(ElectricityManager), new Wirujaca() },
        };

        // Osobny prefiks na każdy liść (bez __originalMethod – patrz BlokadaPrefix: globalna blokada Mono przy każdym wywołaniu).
        static readonly Wirujaca zamekEkonomii = ZamkiLisci[typeof(EconomyManager)], zamekWody = ZamkiLisci[typeof(WaterManager)],
            zamekPradu = ZamkiLisci[typeof(ElectricityManager)];
        static void LiscEkonomiaPrefix(out Wirujaca __state) { if (NaRobotniku && faza) { zamekEkonomii.Wejdz(); __state = zamekEkonomii; } else __state = null; }
        static void LiscWodaPrefix(out Wirujaca __state) { if (NaRobotniku && faza) { zamekWody.Wejdz(); __state = zamekWody; } else __state = null; }
        static void LiscPraduPrefix(out Wirujaca __state) { if (NaRobotniku && faza) { zamekPradu.Wejdz(); __state = zamekPradu; } else __state = null; }
        static readonly Wirujaca zamekDzielnic = new Wirujaca(), zamekIrmGlobalny = new Wirujaca();
        static void IrmGlobalnyPrefix(out Wirujaca __state) { if (NaRobotniku && faza) { zamekIrmGlobalny.Wejdz(); __state = zamekIrmGlobalny; } else __state = null; }
        static void LiscDzielnicPrefix(out Wirujaca __state) { if (NaRobotniku && faza) { zamekDzielnic.Wejdz(); __state = zamekDzielnic; } else __state = null; }
        // Pomiar: czekanie na każdy liść osobno (ms/klatkę), zeruje liczniki.
        internal static string CzekanieLisci(double f, double n)
        {
            long irm = 0; foreach (var z in pasyIrm) { irm += z.Czekanie; z.Czekanie = 0; }
            string s = string.Format("ekonomia {0:F2}, woda {1:F2}, prąd {2:F2}, dzielnice {3:F2}, mapy wpływów {4:F2}, mapy-suma globalna {5:F2}, mapy zasłonięte {6:F2}",
                zamekEkonomii.Czekanie / f / n, zamekWody.Czekanie / f / n, zamekPradu.Czekanie / f / n, zamekDzielnic.Czekanie / f / n, irm / f / n, zamekIrmGlobalny.Czekanie / f / n, zamekIrmZasl.Czekanie / f / n);
            zamekEkonomii.Czekanie = zamekWody.Czekanie = zamekPradu.Czekanie = zamekDzielnic.Czekanie = zamekIrmGlobalny.Czekanie = zamekIrmZasl.Czekanie = 0;
            return s;
        }

        static string PrefiksLiscia(Type t) =>
            t == typeof(EconomyManager) ? nameof(LiscEkonomiaPrefix) : t == typeof(WaterManager) ? nameof(LiscWodaPrefix) :
            t == typeof(ElectricityManager) ? nameof(LiscPraduPrefix) : null;

        static Exception LiscFinalizer(Exception __exception, Wirujaca __state)
        {
            if (__state != null) __state.Wyjdz();
            return __exception;
        }

        // Mapy wpływów: zamiast jednej blokady – 64 pasy mapy (po osi Z, ~300 m). AddResource/AddObstructedResource z pozycją
        // blokują tylko pasy, które mogą zmienić (z zapasem); pozostałe metody IRM (rzadkie) – wszystkie pasy po kolei.
        const int PASY_IRM = 64;
        const float IRM_MIN = -9600f, IRM_PAS = 19200f / PASY_IRM;
        static readonly Wirujaca[] pasyIrm = Enumerable.Range(0, PASY_IRM).Select(_ => new Wirujaca()).ToArray();

        static int PasIrm(float z) => Mathf.Clamp((int)((z - IRM_MIN) / IRM_PAS), 0, PASY_IRM - 1);

        static void IrmPasPrefix(out int __state, Vector3 __2, float __3)
        {
            if (!(NaRobotniku && faza)) { __state = -1; return; }
            float r = Mathf.Max(0f, __3) + 80f;
            int a = PasIrm(__2.z - r), b = PasIrm(__2.z + r);
            for (int i = a; i <= b; i++) pasyIrm[i].Wejdz();
            __state = (a << 8) | b;
        }

        static void IrmWszystkiePrefix(out int __state)
        {
            if (!(NaRobotniku && faza)) { __state = -1; return; }
            for (int i = 0; i < PASY_IRM; i++) pasyIrm[i].Wejdz();
            __state = PASY_IRM - 1;
        }

        static Exception IrmFinalizer(Exception __exception, int __state)
        {
            if (__state >= 0)
                for (int i = __state & 0xFF; i >= (__state >> 8); i--) pasyIrm[i].Wyjdz();
            return __exception;
        }

        // 07.12: pasy nadal czekały ~1,8 ms/klatkę. W IL gry AddResource(Resource,int,Vector3,float) zmienia mapę WYŁĄCZNIE
        // przez prywatne AddResource(ref ushort, int, int) (buf = min(buf + rate, max)). Zamieniamy to wywołanie na atomowe
        // dodanie (CAS na słowie 32-bit zawierającym komórkę) – wtedy blokada pasów niepotrzebna. AddObstructedResource używa
        // dodatkowo wspólnych tablic roboczych (m_tempSector*, m_tempCircle*) – dostaje własną blokadę (wcześniej dwa takie
        // wywołania w odległych pasach mogły pisać do tych tablic jednocześnie).
        static readonly MethodInfo irmDodajKomorke = AccessTools.Method(typeof(ImmaterialResourceManager), "AddResource",
            new[] { typeof(ushort).MakeByRefType(), typeof(int), typeof(int) });
        static readonly Wirujaca zamekIrmZasl = new Wirujaca();

        static unsafe void IrmDodajAtomowo(ImmaterialResourceManager self, ref ushort komorka, int ile, int maks)
        {
            fixed (ushort* p = &komorka)
            {
                long adr = (long)p;
                int* slowo = (int*)(adr & ~3L);
                int przes = (int)(adr & 2) * 8;   // little-endian: młodsza połowa słowa pod niższym adresem
                while (true)
                {
                    int stare = *slowo;
                    int wart = (stare >> przes) & 0xFFFF;
                    int nowa = (ushort)Mathf.Min(wart + ile, maks);
                    int nowe = (stare & ~(0xFFFF << przes)) | (nowa << przes);
                    if (Interlocked.CompareExchange(ref *slowo, nowe, stare) == stare) return;
                }
            }
        }

        static IEnumerable<CodeInstruction> IrmAtomTranspiler(IEnumerable<CodeInstruction> instr)
        {
            var nowa = AccessTools.Method(typeof(PojazdyRownolegle), nameof(IrmDodajAtomowo));
            foreach (var i in instr)
            {
                if ((i.opcode == OpCodes.Call || i.opcode == OpCodes.Callvirt) && irmDodajKomorke != null && Equals(i.operand, irmDodajKomorke))
                { i.opcode = OpCodes.Call; i.operand = nowa; Interlocked.Increment(ref irmZamienione); }
                yield return i;
            }
        }
        static int irmZamienione;

        static void IrmZaslPrefix(out Wirujaca __state) { if (NaRobotniku && faza) { zamekIrmZasl.Wejdz(); __state = zamekIrmZasl; } else __state = null; }

        // true = metoda objęta bez blokady pasów (transpiler zadziałał).
        static bool ZalatajIrm(Harmony h, MethodInfo m, HarmonyMethod finL)
        {
            bool zPozycja = IrmZPozycja(m);
            int przed = irmZamienione;
            try { h.Patch(m, transpiler: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(IrmAtomTranspiler))); }
            catch (Exception e) { Debug.LogWarning("[Watki] Mapy wpływów: transpiler " + m.Name + ": " + e.Message); return false; }
            if (!zPozycja || irmZamienione == przed) return false;
            if (m.Name == "AddObstructedResource")
                Zalataj(h, m, new HarmonyMethod(typeof(PojazdyRownolegle), nameof(IrmZaslPrefix)) { priority = Priority.First }, finL);
            else zablokowane.Add(m);   // objęta (atomowo) – bez prefiksu
            return true;
        }

        static bool IrmZPozycja(MethodInfo m)
        {
            if (m.Name != "AddResource" && m.Name != "AddObstructedResource") return false;
            var p = m.GetParameters();
            return p.Length == 4 && p[2].ParameterType == typeof(Vector3) && p[3].ParameterType == typeof(float);
        }

        internal static long StatCzekanieLisci;

        private static int liczbaAtom, liczbaMenedzer, liczbaStruktur, liczbaZdarzen, liczbaKrokow;

        private static Harmony harmonyE;

        internal static void ZastosujBudynki(Harmony h, HarmonyMethod pre, HarmonyMethod fin)
        {
            harmonyE = h;
            var gra = typeof(BuildingManager).Assembly;
            const BindingFlags W = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

            h.Patch(AccessTools.Method(typeof(BuildingManager), "SimulationStepImpl"),
                prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BudynkiPrefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BudynkiPostfix)) { priority = Priority.Last });

            // 1) Metody menedżerów gry (poza zapytaniami) – pod blokadą.
            int przed = zablokowane.Count;
            var finL = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(LiscFinalizer));
            foreach (var t in gra.GetTypes())
            {
                if (t == null || t.IsGenericTypeDefinition || !t.Name.EndsWith("Manager") || MenedzeryBezBlokady.Contains(t.Name)) continue;
                if (!typeof(MonoBehaviour).IsAssignableFrom(t)) continue;
                bool lisc = ZamkiLisci.ContainsKey(t) && t != typeof(ImmaterialResourceManager);
                var preL = lisc ? new HarmonyMethod(typeof(PojazdyRownolegle), PrefiksLiscia(t)) { priority = Priority.First } : null;
                // Tylko publiczne metody instancji (wejścia z zewnątrz); prywatne pomocnicze wołane są już pod blokadą
                // metody zewnętrznej, a łatanie ich mnożyło narzut (np. AddResource map wpływów – raz na komórkę mapy).
                foreach (var m in t.GetMethods(W))
                    if (m.IsPublic && !m.IsStatic && !m.IsAbstract && !m.IsGenericMethodDefinition && !m.IsConstructor && !Zapytanie(m.Name) && m.GetMethodBody() != null)
                    {
                        // Krótsze przeciążenia AddResource/FetchResource tylko przekazują dalej do pełnej wersji (IL gry) –
                        // blokada na pełnej wystarczy; każde przeciążenie pod łatką to kolejny prefiks+finalizer na wywołanie.
                        if (t == typeof(EconomyManager) && ((m.Name == "AddResource" && m.GetParameters().Length < 6) ||
                                                            (m.Name == "FetchResource" && m.GetParameters().Length < 5))) continue;
                        // IRM.AddResource(Resource, int) zmienia tylko globalną sumę (m_globalTempResources, IL gry) – brała
                        // wszystkie 64 pasy mapy przy każdym wywołaniu (~2 ms czekania na klatkę). Własna mała blokada.
                        if (t == typeof(ImmaterialResourceManager) && m.Name == "AddResource" && m.GetParameters().Length == 2)
                            Zalataj(h, m, new HarmonyMethod(typeof(PojazdyRownolegle), nameof(IrmGlobalnyPrefix)) { priority = Priority.First }, finL);
                        else if (t == typeof(ImmaterialResourceManager) && !ZalatajIrm(h, m, finL))
                            Zalataj(h, m, new HarmonyMethod(typeof(PojazdyRownolegle), IrmZPozycja(m) ? nameof(IrmPasPrefix) : nameof(IrmWszystkiePrefix)) { priority = Priority.First },
                                new HarmonyMethod(typeof(PojazdyRownolegle), nameof(IrmFinalizer)));
                        else Zalataj(h, m, lisc ? preL : pre, lisc ? finL : fin);
                    }
            }
            liczbaMenedzer = zablokowane.Count - przed;
            Debug.Log("[Watki] Mapy wpływów: dodawań do komórek zamienionych na atomowe: " + irmZamienione);

            // 2) Struktury wspólnych danych: dzielnice, parki, mieszkańcy, jednostki mieszkańców – metody zmieniające (poza zapytaniami).
            przed = zablokowane.Count;
            foreach (var t in gra.GetTypes())
            {
                if (t == null || !t.IsValueType || t.IsGenericTypeDefinition) continue;
                bool wspolna = t == typeof(Citizen) || t == typeof(CitizenUnit) || t.Name.StartsWith("District");
                if (!wspolna) continue;
                foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    if (!m.IsAbstract && !m.IsGenericMethodDefinition && !Zapytanie(m.Name) && m.GetMethodBody() != null && !SetterObywatela(m))
                    {
                        // District.Add*Data (~800 wejść/klatkę, 35% wspólnej blokady) tylko dodają do pól tej dzielnicy i niczego
                        // nie wołają (sprawdzone w IL gry) – własna krótka blokada zamiast wspólnej.
                        if (t == typeof(Citizen) && m.Name == "SetParkedVehicle")
                            ZalatajSzybkie(h, m, nameof(ParkowaniePrefix), fin);
                        else if (t == typeof(District) && m.Name.StartsWith("Add"))
                            Zalataj(h, m, new HarmonyMethod(typeof(PojazdyRownolegle), nameof(LiscDzielnicPrefix)) { priority = Priority.First }, finL);
                        else Zalataj(h, m, pre, fin);
                    }   // settery Citizen – osobny prefiks w etapie F (ZastosujObywateli)
            }
            liczbaStruktur = zablokowane.Count - przed;

            // 3) AI budynków (gra i mody): krok = prefiks rozdzielający porcję; zdarzenia pod blokadą; reszta – transpiler zapisów.
            var pre16 = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BudynekPrefix16)) { priority = Priority.First };
            var pre32 = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BudynekPrefix32)) { priority = Priority.First };
            var trans = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(AtomTranspiler));
            przed = zablokowane.Count;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] typy;
                try { typy = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { typy = e.Types; } catch { continue; }
                foreach (var t in typy)
                {
                    if (t == null || t.IsGenericTypeDefinition || !typeof(BuildingAI).IsAssignableFrom(t)) continue;
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (m.IsAbstract || m.IsGenericMethodDefinition || m.GetMethodBody() == null) continue;
                        var par = m.GetParameters();
                        if (m.Name == "SimulationStep" && par.Length == 2 && par[1].ParameterType == typeof(Building).MakeByRefType())
                        {
                            try { h.Patch(m, prefix: par[0].ParameterType == typeof(uint) ? pre32 : pre16, transpiler: trans); liczbaKrokow++; }
                            catch (Exception e) { Debug.LogWarning("[Watki] Etap E: krok " + t.Name + ": " + e.Message); budynkiZepsute = true; }
                            continue;
                        }
                        if (m.Name == "ModifyMaterialBuffer" && Array.IndexOf(MmbTypy, t) >= 0 && !zablokowane.Contains(m))
                        {
                            try
                            {
                                h.Patch(m, prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(MmbPrefix)) { priority = Priority.First },
                                    finalizer: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(MmbFinalizer)));
                                zablokowane.Add(m); MmbMetody.Add(m);
                            }
                            catch (Exception e) { Debug.LogWarning("[Watki] MMB " + t.Name + ": " + e.Message); Zalataj(h, m, pre, fin); }
                            continue;
                        }
                        if (ZdarzeniaBudynku.Contains(m.Name)) { Zalataj(h, m, pre, fin); continue; }
                        if (zablokowane.Contains(m) || Zapytanie(m.Name) && !m.Name.StartsWith("Check")) continue;
                        try { h.Patch(m, transpiler: trans); }
                        catch (Exception e)
                        {
                            Debug.LogWarning("[Watki] Etap E: transpiler " + t.Name + "." + m.Name + ": " + e.Message);
                            // Metoda moda niezgodna z grą (brak metody/typu) i tak nie da się wykonać – nie blokuje etapu E.
                            if (!(e.Message.Contains("not found") || e.Message.Contains("Could not load") || e.Message.Contains("TypeLoad"))) budynkiZepsute = true;
                        }
                    }
                }
            }
            liczbaZdarzen = zablokowane.Count - przed;
            Debug.Log("[Watki] Etap E: kroków budynków " + liczbaKrokow + ", metod menedżerów pod blokadą " + liczbaMenedzer + ", metod struktur " +
                liczbaStruktur + ", zdarzeń budynków " + liczbaZdarzen + ", zapisów otoczonych blokadą " + liczbaAtom);
        }

        // ---------- transpiler: odczyt-zmiana-zapis pod blokadą ----------
        static IEnumerable<CodeInstruction> AtomTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var lista = new List<CodeInstruction>(instructions);
            var wejdz = AccessTools.Method(typeof(PojazdyRownolegle), nameof(AtomWejdz));
            var wyjdz = AccessTools.Method(typeof(PojazdyRownolegle), nameof(AtomWyjdz));
            var pary = new List<KeyValuePair<int, int>>();
            // Statystyka najstarszego mieszkańca (ResidentAI.UpdateAge): „if (temp < wiek) temp = wiek” → atomowe maksimum.
            if (PoleNajstarszy != null)
            {
                var max = AccessTools.Method(typeof(PojazdyRownolegle), nameof(MaxNajstarszy));
                foreach (var ins in lista)
                    if (ins.opcode == OpCodes.Stfld && Equals(ins.operand, PoleNajstarszy)) { ins.opcode = OpCodes.Call; ins.operand = max; }
            }
            for (int i = 1; i < lista.Count - 2; i++)
            {
                if (lista[i].opcode != OpCodes.Dup) continue;
                var nast = lista[i + 1];
                int j = -1;
                if (nast.opcode == OpCodes.Ldfld)
                {
                    for (int k = i + 2; k < lista.Count && k <= i + 60; k++)
                    {
                        if (lista[k].opcode == OpCodes.Ret || lista[k].opcode == OpCodes.Dup) break;
                        if (lista[k].opcode == OpCodes.Stfld && Equals(lista[k].operand, nast.operand)) { j = k; break; }
                    }
                }
                else if (CzyLdind(nast.opcode))
                {
                    for (int k = i + 2; k < lista.Count && k <= i + 60; k++)
                    {
                        if (lista[k].opcode == OpCodes.Ret || lista[k].opcode == OpCodes.Dup) break;
                        if (CzyStind(lista[k].opcode)) { j = k; break; }
                    }
                }
                if (j < 0 || WlasnyAdres(lista, i - 1, __originalMethod)) continue;
                pary.Add(new KeyValuePair<int, int>(i, j));
            }
            for (int p = pary.Count - 1; p >= 0; p--)
            {
                int i = pary[p].Key, j = pary[p].Value;
                lista.Insert(j + 1, new CodeInstruction(OpCodes.Call, wyjdz));
                int miejsce;
                lock (MiejscaAtom) { miejsce = MiejscaAtom.Count; MiejscaAtom.Add(__originalMethod.DeclaringType.Name + "." + __originalMethod.Name + "#" + p); }
                var w = new CodeInstruction(OpCodes.Ldc_I4, miejsce);
                // etykiety skoku przechodzą na nową pierwszą instrukcję; wejście przed „dup” – adres już na stosie, wywołanie go nie rusza
                w.labels.AddRange(lista[i].labels); lista[i].labels.Clear();
                w.blocks.AddRange(lista[i].blocks); lista[i].blocks.Clear();
                lista.Insert(i, new CodeInstruction(OpCodes.Call, wejdz));   // [ldc miejsce][call wejdz][dup …]
                lista.Insert(i, w);
            }
            Interlocked.Add(ref liczbaAtom, pary.Count);
            return lista;
        }

        static bool CzyLdind(OpCode o) => o == OpCodes.Ldind_I4 || o == OpCodes.Ldind_U4 || o == OpCodes.Ldind_I8 || o == OpCodes.Ldind_I2 ||
            o == OpCodes.Ldind_U2 || o == OpCodes.Ldind_I1 || o == OpCodes.Ldind_U1 || o == OpCodes.Ldind_R4 || o == OpCodes.Ldind_R8;
        static bool CzyStind(OpCode o) => o == OpCodes.Stind_I4 || o == OpCodes.Stind_I8 || o == OpCodes.Stind_I2 || o == OpCodes.Stind_I1 ||
            o == OpCodes.Stind_R4 || o == OpCodes.Stind_R8;

        // Adres w obrębie własnego budynku (ref Building z parametru), „this” struktury lub zmiennej lokalnej – bez blokady.
        static bool WlasnyAdres(List<CodeInstruction> l, int k, MethodBase m)
        {
            while (k >= 0 && l[k].opcode == OpCodes.Ldflda) k--;
            if (k < 0) return false;
            var o = l[k].opcode;
            if (o == OpCodes.Ldloca || o == OpCodes.Ldloca_S) return true;
            int arg = -1;
            if (o == OpCodes.Ldarg_0) arg = 0; else if (o == OpCodes.Ldarg_1) arg = 1; else if (o == OpCodes.Ldarg_2) arg = 2; else if (o == OpCodes.Ldarg_3) arg = 3;
            else if (o == OpCodes.Ldarg || o == OpCodes.Ldarg_S)
            {
                var operand = l[k].operand;
                if (operand is ParameterInfo pi) arg = pi.Position + (m.IsStatic ? 0 : 1);
                else if (operand != null) { try { arg = Convert.ToInt32(operand); } catch { } }
            }
            if (arg < 0) return false;
            if (!m.IsStatic)
            {
                if (arg == 0) return m.DeclaringType.IsValueType;   // this struktury – tak; this obiektu AI (wspólny dla prefabu) – nie
                arg--;
            }
            var par = m.GetParameters();
            if (arg >= par.Length) return false;
            var typ = par[arg].ParameterType;
            if (typ == typeof(Building).MakeByRefType() || par[arg].IsOut) return true;
            // Etap F: w AI mieszkańców „ref Citizen / ref CitizenUnit” to liczony mieszkaniec lub jego gospodarstwo (ten sam wątek);
            // poza fazą mieszkańców te metody i tak wykonują się w całości pod wspólną blokadą (etap D).
            if (typeof(CitizenAI).IsAssignableFrom(m.DeclaringType) && (typ == typeof(Citizen).MakeByRefType() || typ == typeof(CitizenUnit).MakeByRefType())) return true;
            // ref do prostych wartości wyliczanych lokalnie przez wywołującego (pozycje, kierunki, liczby)
            if (typ.IsByRef)
            {
                var e = typ.GetElementType();
                return e.IsPrimitive || e == typeof(Vector3) || e == typeof(Vector2) || e == typeof(Vector4) || e == typeof(Quaternion);
            }
            return false;
        }

        internal static readonly List<string> MiejscaAtom = new List<string>();
        internal static int[] LicznikAtom = new int[0];

        static void AtomWejdz(int miejsce)
        {
            if (!(NaRobotniku && faza)) return;
            if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatBlokady);
            if (!Monitor.TryEnter(Blokada))
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Monitor.Enter(Blokada);
                Interlocked.Add(ref StatCzekanie, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatKonflikty);
            }
            glebokoscAtom++;
            if (Diagnostyka)
            {
                if (LicznikAtom.Length != MiejscaAtom.Count) LicznikAtom = new int[MiejscaAtom.Count];
                if (miejsce < LicznikAtom.Length) LicznikAtom[miejsce]++;
            }
        }

        static void AtomWyjdz()
        {
            if (glebokoscAtom <= 0) return;
            glebokoscAtom--;
            Monitor.Exit(Blokada);
        }

        // Po wyjątku w środku otoczonego zapisu – zwolnij blokadę, żeby inne wątki nie stanęły.
        static void AtomPosprzataj()
        {
            while (glebokoscAtom > 0) { glebokoscAtom--; Monitor.Exit(Blokada); }
        }

        // ---------- zgodność ----------
        static void SprawdzBudynki(HashSet<string> zgodni)
        {
            BudynkiAktywne = false;
            if (budynkiZepsute) { Debug.LogWarning("[Watki] Etap E wyłączony – nie wszystkie łatki się założyły."); return; }
            var obcy = new HashSet<string>();
            var obcyMetody = new List<MethodInfo>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] typy;
                try { typy = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { typy = e.Types; } catch { continue; }
                foreach (var t in typy)
                {
                    if (t == null || !typeof(BuildingAI).IsAssignableFrom(t)) continue;
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (zablokowane.Contains(m)) continue;
                        Patches info;
                        try { info = Harmony.GetPatchInfo(m); } catch { continue; }
                        if (info == null) continue;
                        bool zapytanie = Zapytanie(m.Name) && m.Name != "SimulationStep";
                        foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                            if (lista != null) foreach (var p in lista)
                            {
                                if (zgodni.Contains(p.owner) || zapytanie || ObcaSprawdzona(m, p, info)) continue;
                                // Sprawdzone ręcznie: HappinessFix – transpiler zmienia tylko wzór zadowolenia; Flood Damage Control –
                                // prefiks zwraca „nie zalewaj” bez zapisów.
                                if (p.owner == "Infixo.HappinessFix" && lista == info.Transpilers) continue;
                                if (p.owner == "quboid.csl_mods.flooddamagecontrol" && m.Name == "CollapseIfFlooded") continue;
                                // TM:PE: prefiks kroku CommonBuildingAI (ExtBuildingManager.OnBeforeSimulationStep) zmniejsza tylko
                                // liczniki popytu na parking/komunikację w ExtBuildings[ten budynek] – dane wyłącznie tego budynku.
                                if (p.owner == "me.tmpe" && t == typeof(CommonBuildingAI) && m.Name == "SimulationStep" && lista == info.Prefixes) continue;
                                obcy.Add(p.owner + " (" + t.Name + "." + m.Name + ")");
                                if (m is MethodInfo mi && !obcyMetody.Contains(mi)) obcyMetody.Add(mi);
                            }
                    }
                }
            }
            if (obcyMetody.Count > 0)
            {
                // Metody z obcymi łatkami (nieznanego działania) liczą się w całości pod wspólną blokadą – po kolei, jak w grze.
                var pre = new HarmonyMethod(typeof(PojazdyRownolegle), NazwaBlokady) { priority = Priority.First };
                var fin = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BlokadaFinalizer));
                var realPopWlasna = new List<string>();
                foreach (var m in obcyMetody)
                {
                    if (m.Name == "SimulationStep") { Debug.LogWarning("[Watki] Etap E wyłączony – inny mod zmienia krok budynku: " + m.DeclaringType.Name + " | wszystkie: " + string.Join(", ", new List<string>(obcy).ToArray())); return; }
                    if (BlokadaWlasnaRealPop(m)) { realPopWlasna.Add(m.DeclaringType.Name + "." + m.Name); continue; }
                    Zalataj(harmonyE, m, pre, fin);
                }
                Debug.Log("[Watki] Etap E: pod blokadą z powodu łatek innych modów: " + string.Join(", ", new List<string>(obcy).ToArray()));
                if (realPopWlasna.Count > 0) Debug.Log("[Watki] Etap E: własna blokada RealPop (nie wspólna): " + string.Join(", ", realPopWlasna.ToArray()));
            }
            StartRobotnikow();
            BudynkiAktywne = true;
            Debug.Log("[Watki] Etap E aktywny: budynki na " + Watki + " wątkach.");
        }

        // ---------- krok ----------
        // Przeplot: gra liczy w klatce f budynki f*porcja..(f+1)*porcja-1. Po powiększeniu tablicy (Limit Changer) wszystkie
        // budynki leżą w pierwszej ćwiartce – ~64 klatki z 256 dźwigają cały ciężar, reszta jest pusta, symulacja cyklicznie
        // „zwalnia”. Zamiast tego w klatce f liczymy budynki o numerach f, f+256, f+512… – każdy dalej dokładnie raz na cykl,
        // ale obciążenie jest równe w każdej klatce. Pętla gry wtedy tylko pomija swoje budynki.
        internal static bool Przeplot = true;
        static bool przeplotTeraz;

        static void BudynkiPrefix(int __0)
        {
            wKrokuBudynkow = true; budRuszyla = false; budPoStaremu = false; przeplotTeraz = false;
            if (__0 != 0 && Przeplot && BudynkiWlaczone && BudynkiAktywne && robotnicy != null)
            {
                try { przeplotTeraz = KrokPrzeplot(); }
                catch (Exception e) { przeplotTeraz = false; Debug.LogError("[Watki] Przeplot budynków: " + e); }
            }
        }

        static bool KrokPrzeplot()
        {
            var bm = Singleton<BuildingManager>.instance;
            Building[] buf = bm.m_buildings.m_buffer;
            int size = (int)Math.Min(bm.m_buildings.m_size, (uint)buf.Length);
            int f = (int)(Singleton<SimulationManager>.instance.m_currentFrameIndex & 0xFF);
            if (PoliczoneBudynki.Length != (buf.Length + 63) >> 6) PoliczoneBudynki = new long[(buf.Length + 63) >> 6];
            int porcja = (size + 255) >> 8;
            if (ids.Length < porcja) ids = new int[porcja];
            naBok = NA_BOK; szerokosc = SZEROKOSC;
            Array.Clear(licznikPasa, 0, PASY);
            int n = 0;
            for (int k = f; k < size; k += 256)
                if ((buf[k].m_flags & Building.Flags.Created) != 0) { licznikPasa[Kafel(buf[k].m_position)]++; n++; }
            if (n == 0) return true;
            poczatekPasa[0] = 0;
            for (int p = 0; p < PASY; p++) poczatekPasa[p + 1] = poczatekPasa[p] + licznikPasa[p];
            Array.Clear(licznikPasa, 0, PASY);
            for (int k = f; k < size; k += 256)
                if ((buf[k].m_flags & Building.Flags.Created) != 0) { int p = Kafel(buf[k].m_position); ids[poczatekPasa[p] + licznikPasa[p]++] = k; }
            budynki = buf;
            tryb = 2;
            long tFaz = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Fazy(); }
            catch (Exception e) { if (Interlocked.Increment(ref bledyBud) <= 20) Debug.LogError("[Watki] Etap E – błąd budynku na wątku roboczym: " + e); }
            finally
            {
                tryb = 0;
                StatFazyBudynki += System.Diagnostics.Stopwatch.GetTimestamp() - tFaz;
                if (++ostatniLogBud % 3000 == 0 && Scinki.TrybDewelopera) Debug.Log("[Watki] budynki (przeplot): w klatce " + n);
            }
            return true;
        }
        static void BudynkiPostfix() => wKrokuBudynkow = false;

        static bool BudynekPrefix16(ushort __0) => Budynek(__0);
        static bool BudynekPrefix32(uint __0) => Budynek((int)__0);

        static bool Budynek(int id)
        {
            if (NaRobotniku || !wKrokuBudynkow) return true;
            if (przeplotTeraz) return false;
            if (!budRuszyla)
            {
                budRuszyla = true;
                try { budPoStaremu = !KrokBudynkow(id); }
                catch (Exception e) { budPoStaremu = true; Debug.LogError("[Watki] Etap E: " + e); }
            }
            if (budPoStaremu) return true;
            var p = PoliczoneBudynki;
            if (id < 0 || (id >> 6) >= p.Length) return true;
            long m = 1L << (id & 63);
            if ((p[id >> 6] & m) == 0) return true;
            p[id >> 6] &= ~m;
            return false;
        }

        private static long ostatniLogBud, bledyBud;

        private static bool KrokBudynkow(int pierwszy)
        {
            if (!BudynkiWlaczone || !BudynkiAktywne || robotnicy == null) return false;
            var bm = Singleton<BuildingManager>.instance;
            Building[] buf = bm.m_buildings.m_buffer;
            var sm = Singleton<SimulationManager>.instance;
            int porcja = (int)(bm.m_buildings.m_size >> 8);
            int num7 = (int)(sm.m_currentFrameIndex & 0xFF);
            int od = num7 * porcja, doo = (num7 + 1) * porcja - 1;
            if (pierwszy < od || pierwszy > doo || doo >= buf.Length) return false;   // inna porcja niż zakładamy – po staremu
            if (PoliczoneBudynki.Length != (buf.Length + 63) >> 6) PoliczoneBudynki = new long[(buf.Length + 63) >> 6];
            else Array.Clear(PoliczoneBudynki, od >> 6, ((doo >> 6) - (od >> 6)) + 1);
            if (ids.Length < porcja) ids = new int[porcja];
            naBok = NA_BOK; szerokosc = SZEROKOSC;
            Array.Clear(licznikPasa, 0, PASY);
            int n = 0;
            for (int k = Math.Max(od, pierwszy); k <= doo; k++)
                if ((buf[k].m_flags & Building.Flags.Created) != 0) { licznikPasa[Kafel(buf[k].m_position)]++; n++; }
            if (n < 32) return false;
            poczatekPasa[0] = 0;
            for (int p = 0; p < PASY; p++) poczatekPasa[p + 1] = poczatekPasa[p] + licznikPasa[p];
            Array.Clear(licznikPasa, 0, PASY);
            for (int k = Math.Max(od, pierwszy); k <= doo; k++)
                if ((buf[k].m_flags & Building.Flags.Created) != 0) { int p = Kafel(buf[k].m_position); ids[poczatekPasa[p] + licznikPasa[p]++] = k; }

            budynki = buf;
            tryb = 2;
            long tFaz = System.Diagnostics.Stopwatch.GetTimestamp();
            // Błąd jednego budynku nie może wrócić do pętli gry (policzyłaby porcję drugi raz) – tylko wpis do logu.
            try { Fazy(); }
            catch (Exception e) { if (Interlocked.Increment(ref bledyBud) <= 20) Debug.LogError("[Watki] Etap E – błąd budynku na wątku roboczym: " + e); }
            finally
            {
                tryb = 0;
                StatFazyBudynki += System.Diagnostics.Stopwatch.GetTimestamp() - tFaz;
                if (++ostatniLogBud % 3000 == 0 && Scinki.TrybDewelopera) Debug.Log("[Watki] budynki: w porcji " + n);
            }
            return true;
        }

        static void PracujBudynki()
        {
            Building[] buf = budynki;
            long[] pol = PoliczoneBudynki;
            var bm = Singleton<BuildingManager>.instance;
            while (true)
            {
                if (!WezPas(out int p)) return;
                try { KafelBudynkow(buf, pol, bm, p); } finally { ZakonczPas(p); }
            }
        }

        static void KafelBudynkow(Building[] buf, long[] pol, BuildingManager bm, int p)
        {
            {
                for (int j = poczatekPasa[p]; j < poczatekPasa[p + 1]; j++)
                {
                    int id = ids[j];
                    Building.Flags flags = buf[id].m_flags;
                    if ((flags & Building.Flags.Created) == 0) continue;
                    Notification.ProblemStruct problems = buf[id].m_problems;
                    BuildingInfo info = buf[id].Info;
                    try
                    {
                        info.m_buildingAI.SimulationStep((ushort)id, ref buf[id]);
                        // To, co pętla gry robi po kroku budynku (u nas pętla go pominie, więc nie zobaczy zmiany).
                        Notification.ProblemStruct problems2 = buf[id].m_problems;
                        Building.Flags flags2 = buf[id].m_flags;
                        if (problems2 != problems || flags2 != flags)
                            lock (Blokada)
                            {
                                if (problems2 != problems) bm.UpdateNotifications((ushort)id, problems, problems2);
                                if (flags2 != flags) bm.UpdateFlags((ushort)id, flags2 ^ flags);
                            }
                    }
                    catch (Exception e) { AtomPosprzataj(); if (pierwszyBlad == null) pierwszyBlad = e; }
                    long m = 1L << (id & 63), s;
                    do { s = pol[id >> 6]; } while (Interlocked.CompareExchange(ref pol[id >> 6], s | m, s) != s);
                }
            }
        }
    }
}
