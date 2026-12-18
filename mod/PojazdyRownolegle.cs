using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Etap C (eksperymentalny): SimulationStep pojazdów z bieżącej porcji (1/16 tablicy) liczony na kilku wątkach.
    // Pojazdy dzielone są na pionowe pasy mapy (600 m). Faza 1: pasy parzyste równolegle, faza 2: nieparzyste.
    // Pojazdy liczone jednocześnie są więc oddalone o ≥ 600 m i nie widzą się nawzajem w obliczeniach ruchu.
    // Wszystko, co dotyka wspólnych danych (zdarzenia pojazdów, siatki, tworzenie/usuwanie, ścieżki, zlecenia, ekonomia,
    // mieszkańcy, instancje, statystyki), wykonuje się pod jedną wspólną blokadą – czyli po kolei, jak w grze.
    internal static partial class PojazdyRownolegle
    {
        internal static volatile bool Wlaczone = true;
        internal static bool Aktywne;            // po sprawdzeniu zgodności
        internal static string Powod = "";
        // Wątki symulacji (z wątkiem symulacji gry) = CPU − wolne dla systemu − 2 (główny, obraz) − połowa wątków tras
        // (trasy liczą zrywami). Wolne: 1 przy ≤ 8 wątkach CPU, 2 przy większych – programy w tle nie zabierają rdzenia
        // robotnikowi w środku fazy. 24 → 16, 16 → 9, 12 → 6, 8 → 3, 6 → 1 (etapy C/D/E wyłączone poniżej 2).
        // 07.12 noc: zamiast tego – budżet z LimitProcesora (domyślnie 75% wątków CPU razem z trasami, obrazem i mapami).
        internal static int WatkiAuto => LimitProcesora.Symulacja;
        internal static int Watki = WatkiAuto;
        // Próba A/B (07.12 noc): ilu robotników budzić w fazie – wszyscy (15) czy tyle, żeby z 8 stale zajętymi wątkami tras
        // zostały 2 rdzenie zapasu (24 − 2 − 2 − 8 = 12 wątków symulacji → 11 robotników).
        internal static volatile int LimitRobotnikow = 64;
        internal static int IleRobotnikow => robotnicy != null ? robotnicy.Length : 0;
        // Stream (08.12): robotnicy na zwykłym priorytecie, żeby nie wypierali programu do streamowania.
        internal static void PriorytetRobotnikow(bool stream)
        {
            var r = robotnicy; if (r == null) return;
            foreach (var t in r) try { t.Priority = stream ? System.Threading.ThreadPriority.Normal : LimitProcesora.PriorytetPomocnikow; } catch { }
        }
        internal static bool ProbaLimitu = false;   // A/B 07.12: 11 robotników −15 kl/s (−7%), CPU tylko −1 wątek
        internal static readonly int LimitProby = Mathf.Max(1, SystemInfo.processorCount - (SystemInfo.processorCount <= 8 ? 1 : 2) - 2 - Sciezki.Docelowo - 1);
        internal static int WatkiUzytkownika;   // 0 = automatycznie (ustawienia moda)

        internal static readonly object Blokada = new object();
        [ThreadStatic] internal static bool NaRobotniku;
        private static volatile bool faza;       // trwa równoległa faza

        // 07.12: awaria gry (skok do zwolnionego kodu w CitizenAI.GetPathTargetPosition na naszym robotniku) przy wychodzeniu
        // z miasta. Przyczyna: w OnLevelUnloading/OnLevelLoaded mody (też my) zdejmują i zakładają łatki Harmony, a symulacja
        // dalej chodzi – robotnik w środku łatanej metody skakał do już zwolnionego kodu. Na czas przejścia (od wyjścia z miasta
        // do końca OnLevelLoaded) fazy liczy sam wątek symulacji, jak w grze bez moda; przed zmianą łatek czekamy na koniec fazy.
        internal static volatile bool Przejscie = true;

        internal static void ZacznijPrzejscie()
        {
            Przejscie = true;
            Thread.MemoryBarrier();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while ((faza || Thread.VolatileRead(ref aktywni) != 0) && sw.ElapsedMilliseconds < 1000) Thread.Sleep(1);
        }

        internal static void PrzejsciePre() { ZacznijPrzejscie(); }
        internal static bool ZgodnoscPoWczytaniu;
        internal static void PrzejsciePost()
        {
            if (ZgodnoscPoWczytaniu)
            {
                ZgodnoscPoWczytaniu = false;
                try { Latki.SprawdzZgodnosc(); Stream.Odswiez(); }
                catch (Exception e)
                {
                    Pojazdy.Aktywne = Aktywne = PostacieAktywne = BudynkiAktywne = ObywateleAktywne = JednostkiAktywne = false;
                    Debug.LogError("[Watki] Sprawdzenie zgodności – błąd, wielowątkowość wyłączona: " + e);
                }
            }
            Przejscie = false;
        }

        // Podział na kafelki 400 × 400 m, cztery fazy jak szachownica 2×2: w jednej fazie liczą się kafelki
        // o tej samej parzystości (ix, iz), więc jednocześnie liczone obiekty są od siebie ≥ 400 m.
        // Pojazdy: kafle 200 m (96 × 96) – w gęstym mieście z TM:PE jeden kafel 400 m miał średnio 172 pojazdy z ~1350 w klatce
        // i to on wyznaczał czas fazy. Jednocześnie liczone pojazdy dalej są ≥ 200 m od siebie (pojazd patrzy na inne
        // na kilkadziesiąt metrów; wspólne zapisy i tak idą pod blokadą). Postacie, budynki, mieszkańcy – bez zmian (400 m).
        const float SZEROKOSC = 400f, MIN_X = -9600f;
        const int NA_BOK = 48;
        const float SZEROKOSC_POJ = 200f;
        const int NA_BOK_POJ = 96;
        const int PASY = NA_BOK_POJ * NA_BOK_POJ;   // rozmiar tablic – największy podział
        private static int naBok = NA_BOK;           // podział bieżącego trybu (ustawiany na wątku symulacji przed fazami)
        private static float szerokosc = SZEROKOSC;

        // ---------- łatki blokady ----------
        private static readonly string[] ZdarzeniaPojazdu =
        {
            "ArriveAtDestination", "ArriveAtTarget", "ArriveAtSource", "ArriveAtStop", "SetSource", "SetTarget", "StartTransfer",
            "StartPathFind", "PathfindSuccess", "PathfindFailure", "InvalidPath", "ReleaseVehicle", "TrySpawn", "EnterTollRoad",
            "BuildingRelocated", "UpdateBuildingTargetPositions", "ChangeVehicleType", "ParkVehicle", "LoadVehicle", "UnloadPassengers",
            "LoadPassengers", "RemoveTarget", "RemoveSource", "RemoveOffers", "RemoveLine", "SetTransportLine", "Spawn", "Unspawn",
            "FindParkingSpace", "ArrangeVehicle", "ShouldReturnToSource", "CheckBuilding", "TransferCargo", "CheckPassengers",
            "UnloadCargo", "LoadCargo", "ArriveAtFirstStop", "NextStop", "LeaveStop", "CanLeave", "BeginStop", "CountPassengers",
            "UpdateParkedVehicle",   // TM:PE (parkowanie) – zapisuje stan kierowcy i budynku
        };

        private static readonly string[][] MetodyManagerow =
        {
            new[] { "VehicleManager", "CreateVehicle", "ReleaseVehicle", "CreateParkedVehicle", "ReleaseParkedVehicle",
                    "UpdateVehicle", "UpdateParkedVehicle", "ReleaseVehicleImplementation" },
            // ReleasePath / ReleaseFirstUnit / AddPathReference gra chroni własną blokadą (m_bufferLock) – bez naszej.
            new[] { "PathManager", "CreatePath" },
            // Oferty transferu – osobno: blokada na rodzaj towaru (OfertaPrefix), patrz niżej.
            new[] { "CitizenManager", "CreateCitizenInstance", "ReleaseCitizenInstance", "CreateCitizen", "ReleaseCitizen", "CreateUnits",
                    "ReleaseUnits" },
            new[] { "InstanceManager", "ChangeInstance", "SetGroup", "ReleaseInstance", "SetName" },
            new[] { "StatisticsManager", "Acquire" },
            new[] { "DistrictManager", "AddAreaRevenue" },
            new[] { "BuildingManager", "UpdateBuilding", "UpdateBuildingRenderer", "ReleaseBuilding" },
            new[] { "NetManager", "UpdateSegment", "UpdateNode", "UpdateSegmentRenderer" },
        };

        private static readonly HashSet<MethodBase> zablokowane = new HashSet<MethodBase>();

        // ShouldReturnToSource karawany/radiowozu/śmieciarki/autobusu w grze tylko CZYTA flagi budynku-bazy (sprawdzone
        // w kodzie gry) – nie musi stać w kolejce do wspólnej blokady. Pomiar 08.12: ~110 wejść pod blokadę na klatkę.
        // Tylko oryginał z gry i tylko gdy żaden inny mod nie łata tej metody – wtedy zostaje pod blokadą jak dotąd.
        internal static bool SprawdzeniaBezBlokady = true;
        static readonly Type[] TypySprawdzen = { typeof(HearseAI), typeof(PoliceCarAI), typeof(GarbageTruckAI), typeof(BusAI) };
        static bool SprawdzenieBezBlokady(Type t, MethodInfo m)
        {
            if (!SprawdzeniaBezBlokady || m.Name != "ShouldReturnToSource" || Array.IndexOf(TypySprawdzen, t) < 0) return false;
            var info = Harmony.GetPatchInfo(m);
            return info == null || info.Owners.Count == 0;
        }

        internal static void Zastosuj(Harmony h)
        {
            harmonyObce = h; obceZablokowane.Clear();
            var pre = new HarmonyMethod(typeof(PojazdyRownolegle), NazwaBlokady) { priority = Priority.First };
            var fin = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BlokadaFinalizer));
            var gra = typeof(VehicleManager).Assembly;

            foreach (var lista in MetodyManagerow)
            {
                var typ = gra.GetType(lista[0]);
                if (typ == null) continue;
                for (int i = 1; i < lista.Length; i++)
                    foreach (var m in typ.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (m.Name == lista[i] && !m.IsAbstract && !m.IsGenericMethodDefinition) Zalataj(h, m, pre, fin);
            }

            ZalozOferty(h);

            // Siatki pojazdów i postaci: osobna, krótka blokada (kolejność: wspólna → siatka; kod siatki niczego nie blokuje dalej).
            var preS = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(SiatkaPrefix)) { priority = Priority.First };
            var finS = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(SiatkaFinalizer));
            foreach (var typ in new[] { typeof(VehicleManager), typeof(CitizenManager) })
                foreach (var m in typ.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if ((m.Name == "AddToGrid" || m.Name == "RemoveFromGrid") && !m.IsGenericMethodDefinition && !zablokowane.Contains(m))
                        try { h.Patch(m, prefix: preS, finalizer: finS); zablokowane.Add(m); }
                        catch (Exception e) { Debug.LogWarning("[Watki] Siatka: " + m.DeclaringType.Name + "." + m.Name + ": " + e.Message); }

            try
            {
                // Numer pojazdu bywa ushort (gra) albo uint (po przeróbce Limit Changer).
                var s3 = typeof(ColossalFramework.Math.Segment3);
                var mo16 = AccessTools.Method(typeof(CarAI), "CheckOverlap", new[] { s3, typeof(ushort), typeof(float) });
                var mo32 = AccessTools.Method(typeof(CarAI), "CheckOverlap", new[] { s3, typeof(uint), typeof(float) });
                var ts = AccessTools.Method(typeof(CarAI), "TrySpawn");
                if (ts != null && ts.GetParameters().Length == 2 && ts.GetParameters()[1].ParameterType == typeof(Vehicle).MakeByRefType())
                {
                    // Wywołanie budowane w IL: drugi argument (0) to int32 na stosie – pasuje i do ushort, i do uint.
                    var mo = mo16 ?? mo32;
                    if (mo == null)
                        foreach (var k in typeof(CarAI).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                            if (k.Name == "CheckOverlap" && k.ReturnType == typeof(bool) && k.GetParameters().Length == 3 && k.GetParameters()[0].ParameterType == s3) mo = k;
                    if (mo != null && mo.ReturnType == typeof(bool))
                    {
                        var dm = new System.Reflection.Emit.DynamicMethod("WatkiCheckOverlap", typeof(bool), new[] { s3 }, typeof(CarAI), true);
                        var il = dm.GetILGenerator();
                        il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
                        il.Emit(System.Reflection.Emit.OpCodes.Ldc_I4_0);
                        il.Emit(System.Reflection.Emit.OpCodes.Ldc_R4, 1000f);
                        il.Emit(System.Reflection.Emit.OpCodes.Call, mo);
                        il.Emit(System.Reflection.Emit.OpCodes.Ret);
                        sprawdzMiejsce = (Func<ColossalFramework.Math.Segment3, bool>)dm.CreateDelegate(typeof(Func<ColossalFramework.Math.Segment3, bool>));
                    }
                }
                if (sprawdzMiejsce == null) Debug.LogWarning("[Watki] TrySpawn bez szybkiej ścieżki: nie znaleziono CarAI.CheckOverlap");
            }
            catch (Exception e) { sprawdzMiejsce = null; Debug.LogWarning("[Watki] TrySpawn bez szybkiej ścieżki: " + e.Message); }

            var nazwy = new HashSet<string>(ZdarzeniaPojazdu);
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] typy;
                try { typy = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { typy = e.Types; } catch { continue; }
                foreach (var t in typy)
                {
                    if (t == null || t.IsGenericTypeDefinition || !typeof(VehicleAI).IsAssignableFrom(t)) continue;
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (nazwy.Contains(m.Name) && !m.IsAbstract && !m.IsGenericMethodDefinition)
                        {
                            if (SprawdzenieBezBlokady(t, m)) continue;
                            if (t == typeof(CarAI) && m.Name == "TrySpawn" && sprawdzMiejsce != null) ZalatajSzybkie(h, m, nameof(TrySpawnPrefix), fin);
                            else Zalataj(h, m, pre, fin);
                        }
                }
            }
            ZabezpieczTmpe(h, pre, fin);
            Debug.Log("[Watki] Etap C: metod pod blokadą: " + zablokowane.Count);

            // ---------- etap D: postacie ----------
            h.Patch(AccessTools.Method(typeof(CitizenManager), "SimulationStepImpl"),
                prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(MieszkancyPrefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(MieszkancyPostfix)) { priority = Priority.Last });
            ZalozOdkladanie(h);
            // Liczniki zgonów i starzenia – tylko pomiary dewelopera (graczom te metody gry nie są łatane).
            if (Scinki.TrybDewelopera)
                try { h.Patch(AccessTools.Method(typeof(ResidentAI), "Die"), prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(ZgonPrefix))); }
                catch (Exception e) { Debug.LogWarning("[Watki] licznik zgonów: " + e.Message); }
            try
            {
                var tworz = AccessTools.Method(typeof(CitizenManager), "CreateCitizenInstance");
                if (tworz == null) throw new Exception("brak CreateCitizenInstance");
                h.Patch(tworz, postfix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(NowaPostacPostfix)) { priority = Priority.Last });
            }
            catch (Exception e) { ListaNowych = false; Debug.LogWarning("[Watki] lista nowych postaci: " + e.Message); }
            if (Scinki.TrybDewelopera)
                try { h.Patch(AccessTools.Method(typeof(ResidentAI), "UpdateAge"), prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(WiekPrefix))); }
                catch (Exception e) { Debug.LogWarning("[Watki] licznik starzenia: " + e.Message); }
            var pre16 = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(PostacPrefix16)) { priority = Priority.First };
            var pre32 = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(PostacPrefix32)) { priority = Priority.First };
            int przed = zablokowane.Count, kroki = 0;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] typy;
                try { typy = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { typy = e.Types; } catch { continue; }
                foreach (var t in typy)
                {
                    if (t == null || t.IsGenericTypeDefinition || !typeof(CitizenAI).IsAssignableFrom(t)) continue;
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (m.IsAbstract || m.IsGenericMethodDefinition) continue;
                        var par = m.GetParameters();
                        // Krok ruchu postaci wywoływany przez pętlę CitizenManager: (numer, ref CitizenInstance, Vector3).
                        if (m.Name == "SimulationStep" && par.Length == 3 && par[1].ParameterType == typeof(CitizenInstance).MakeByRefType() && par[2].ParameterType == typeof(Vector3))
                        {
                            try { h.Patch(m, prefix: par[0].ParameterType == typeof(uint) ? pre32 : pre16); kroki++; }
                            catch (Exception e) { Debug.LogWarning("[Watki] Etap D: krok " + t.Name + ": " + e.Message); }
                            continue;
                        }
                        if (RuchPostaci(m.Name)) continue;
                        // Wsiadanie do pojazdu (gra): skan siatki pojazdów bez zapisu; zapisy idą przez metody już pod blokadą
                        // (CreateVehicle, Citizen.SetVehicle/SetParkedVehicle, TrySpawn, ChangeInstance) – ~12 tys. wejść/klatkę mniej.
                        if (m.DeclaringType.Assembly == gra && (m.Name == "SpawnVehicle" || m.Name == "SpawnBicycle" || m.Name == "TryJoinVehicle")) continue;
                        if (t == typeof(HumanAI) && m.Name == "ArriveAtTarget" && m.GetParameters().Length == 2 &&
                            m.GetParameters()[1].ParameterType == typeof(CitizenInstance).MakeByRefType() && m.ReturnType == typeof(bool))
                        { ZalatajSzybkie(h, m, nameof(ArrivePrefix), fin); continue; }
                        // HumanAI.TransportArriveAtSource (gra, IL): tylko odczyt – czy pasażer czeka na ten pojazd. Pociąg przy połączeniu
                        // z zewnątrz pyta tak tysiące czekających (pomiar 09.12: ~41 wejść pod blokadę/klatkę, pociąg 1,76 ms po wczytaniu).
                        // Bez blokady, gdy żaden inny mod tej metody nie łata (sprawdzane po wczytaniu w SprawdzZgodnosc).
                        if (t == typeof(HumanAI) && m.Name == "TransportArriveAtSource") { metodaTaas = m; ZalatajSzybkie(h, m, nameof(TaasPrefix), fin); continue; }
                        if (CzyKrokBezBlokady(m)) { ZalatajKrokMieszkanca(h, m, fin); continue; }   // etap F
                        Zalataj(h, m, pre, fin);
                    }
                }
            }
            Debug.Log("[Watki] Etap D: kroków postaci " + kroki + ", metod postaci pod blokadą: " + (zablokowane.Count - przed));

            try { ZastosujPrzeplotMieszkancow(h); }
            catch (Exception e) { PrzeplotMieszkancowGotowy = false; Debug.LogError("[Watki] Przeplot mieszkańców – błąd łatek: " + e); }

            try { ZastosujBudynki(h, pre, fin); }
            catch (Exception e) { BudynkiAktywne = false; budynkiZepsute = true; Debug.LogError("[Watki] Etap E (budynki) – błąd łatek: " + e); }

            try { ZastosujObywateli(h, pre, fin); }
            catch (Exception e) { ObywateleAktywne = JednostkiAktywne = false; obywateleZepsute = true; Debug.LogError("[Watki] Etap F (mieszkańcy) – błąd łatek: " + e); }
        }

        // Metody ruchu postaci liczone równolegle (bez blokady); wszystkie inne metody AI postaci idą pod blokadę.
        static bool RuchPostaci(string n) =>
            n == "SimulationStep" || n == "CheckCollisions" || n == "CheckLaneChange" || n == "CheckSegmentChange" || n == "CheckTrafficLights"
            || n == "GetPathTargetPosition" || n == "GetNextTargetPosition" || n == "FindPathPosition" || n == "GetBuildingTargetPosition"
            || n == "GetVehicleEnterPosition" || n == "GetTransportWaitPosition" || n == "AddWind"
            || n.StartsWith("Get") || n.StartsWith("Is") || n.StartsWith("Can") || n.StartsWith("Generate") || n.Contains("Render") || n.Contains("Prefab");

        static bool PostacPrefix16(ushort __0) => Postac(__0);
        static bool PostacPrefix32(uint __0) => Postac((int)__0);

        // ---------- szybkie ścieżki (bez wspólnej blokady, gdy metoda tylko sprawdza i nic nie zmienia) ----------
        // HumanAI.ArriveAtTarget: mieszkaniec „kręcący się” przy celu, który już tam jest – gra pyta co klatkę (~830/klatkę)
        // i dostaje false bez żadnego zapisu. CarAI.TrySpawn: auto czekające na wolne miejsce – tylko skan siatki
        // i własna flaga WaitingSpace (~250/klatkę). Każda inna sytuacja idzie oryginalną drogą pod blokadą.
        internal static long StatSzybkie;
        static Func<ColossalFramework.Math.Segment3, bool> sprawdzMiejsce;

        static bool ArrivePrefix(ref CitizenInstance __1, ref bool __result, out bool __state)
        {
            __state = false;
            if (NaRobotniku && faza)
            {
                var f = __1.m_flags;
                if ((f & (CitizenInstance.Flags.HangAround | CitizenInstance.Flags.Spectating)) == CitizenInstance.Flags.HangAround)
                {
                    uint c = __1.m_citizen;
                    if (c != 0)
                    {
                        var bufor = ColossalFramework.Singleton<CitizenManager>.instance.m_citizens.m_buffer;
                        if (bufor[c].CurrentLocation != Citizen.Location.Moving &&
                            ((f & CitizenInstance.Flags.TargetIsNode) != 0 || bufor[c].GetBuildingByLocation() == __1.m_targetBuilding))
                        {
                            if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatSzybkie);
                            __result = false;
                            return false;
                        }
                    }
                }
            }
            BlokadaPrefix(out __state);
            return true;
        }

        // Citizen.SetParkedVehicle (gra, IL): pisze tylko, gdy mieszkaniec MA auto (zwolnienie) albo dostaje nowe.
        // „Brak auta → brak auta” nic nie robi. Pomiar 09.12 (1 Million 3.0, ×3): 50–106 tys. wejść pod wspólną blokadę
        // na 600 klatek w falach – w tych falach symulacja 84–94 kl/s zamiast ~180. Takie puste wywołania bez blokady.
        static bool ParkowaniePrefix(ref Citizen __instance, ushort parkedVehicleID, out bool __state)
        {
            __state = false;
            if (parkedVehicleID == 0 && __instance.m_parkedVehicle == 0) { if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatSzybkie); return false; }
            BlokadaPrefix(out __state);
            return true;
        }

        static bool TrySpawnPrefix(ref Vehicle __1, ref bool __result, out bool __state)
        {
            __state = false;
            if (NaRobotniku && faza)
            {
                if ((__1.m_flags & Vehicle.Flags.Spawned) != 0) { __result = true; return false; }
                if (sprawdzMiejsce != null && sprawdzMiejsce(__1.m_segment))
                {
                    __1.m_flags |= Vehicle.Flags.WaitingSpace;
                    if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatSzybkie);
                    __result = false;
                    return false;
                }
            }
            BlokadaPrefix(out __state);
            return true;
        }

        // ---------- oferty transferu: blokada na rodzaj towaru (07.12) ----------
        // Pomiar (1 Million 3.0, Diagnostyka): AddOutgoingOffer ~300 i AddIncomingOffer ~140 wejść pod wspólną blokadę na klatkę –
        // najczęstsze wejścia, a wątki czekały na blokadę ~20 ms/kl (suma). Gra (IL): poza strefą pieszą oferta tylko dopisuje się
        // do tablic swojego towaru (m_*Offers/Count/Amount[material]); Remove*Offer też rusza tylko te tablice. Dopisanie i usuwanie
        // idą więc pod blokadę swojego towaru. Strefa piesza (DistrictPark…) i obce łatki na tych metodach – jak dotąd pod wspólną
        // blokadą, ZAWSZE razem z blokadą towaru (kolejność: wspólna → towar; pod blokadą towaru nic więcej nie bierzemy).
        internal static bool SzybkieOferty;   // ustawiane po wczytaniu: brak obcych łatek na 4 metodach ofert
        // A/B 07.12 (1 Million 3.0, bez TM:PE, 4 pary okresów): klatka 6,28/6,03/5,81 vs wspólna 6,50/6,22/6,04 ms – ok. −0,2 ms
        // (−4%), konflikty na blokadzie 550 → 300/kl, czekanie ~6,5 → ~5 ms (suma). Na stałe; próba wyłączona.
        internal static bool OfertyDozwolone, ProbaOfert = false;
        private static readonly object[] zamkiOfert = NoweZamki(256);
        static object[] NoweZamki(int n) { var z = new object[n]; for (int i = 0; i < n; i++) z[i] = new object(); return z; }
        private static AccessTools.FieldRef<TransferManager, TransferManager.TransferOffer[]> fOfWych, fOfPrzych;
        private static AccessTools.FieldRef<TransferManager, ushort[]> fIleWych, fIlePrzych;
        private static AccessTools.FieldRef<TransferManager, int[]> fSumaWych, fSumaPrzych;
        private static readonly MethodInfo[] metodyOfert = new MethodInfo[4];

        static void ZalozOferty(Harmony h)
        {
            try
            {
                fOfWych = AccessTools.FieldRefAccess<TransferManager, TransferManager.TransferOffer[]>("m_outgoingOffers");
                fOfPrzych = AccessTools.FieldRefAccess<TransferManager, TransferManager.TransferOffer[]>("m_incomingOffers");
                fIleWych = AccessTools.FieldRefAccess<TransferManager, ushort[]>("m_outgoingCount");
                fIlePrzych = AccessTools.FieldRefAccess<TransferManager, ushort[]>("m_incomingCount");
                fSumaWych = AccessTools.FieldRefAccess<TransferManager, int[]>("m_outgoingAmount");
                fSumaPrzych = AccessTools.FieldRefAccess<TransferManager, int[]>("m_incomingAmount");
                string[] nazwy = { "AddOutgoingOffer", "AddIncomingOffer", "RemoveOutgoingOffer", "RemoveIncomingOffer" };
                string[] prefiksy = { nameof(OfertaWychPrefix), nameof(OfertaPrzychPrefix), nameof(OfertaUsunPrefix), nameof(OfertaUsunPrefix) };
                var fin = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(OfertaFinalizer));
                for (int i = 0; i < 4; i++)
                {
                    var m = AccessTools.Method(typeof(TransferManager), nazwy[i]);
                    metodyOfert[i] = m;
                    if (m == null || zablokowane.Contains(m)) continue;
                    // Dopisanie: nasz prefiks OSTATNI – najpierw prefiksy innych modów (np. Mieszkańcy: rezygnacja ze szkoły, oferta
                    // pracy niżej); gdy któryś wycofał oryginał (__runOriginal = false), nic nie dopisujemy. Usuwanie – pierwszy.
                    h.Patch(m, prefix: new HarmonyMethod(typeof(PojazdyRownolegle), prefiksy[i]) { priority = i < 2 ? Priority.Last : Priority.First }, finalizer: fin);
                    zablokowane.Add(m);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Watki] Oferty: " + e.Message + " – wspólna blokada");
                var pre = new HarmonyMethod(typeof(PojazdyRownolegle), NazwaBlokady) { priority = Priority.First };
                var fin = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BlokadaFinalizer));
                foreach (var n in new[] { "AddOutgoingOffer", "AddIncomingOffer", "RemoveOutgoingOffer", "RemoveIncomingOffer" })
                { var m = AccessTools.Method(typeof(TransferManager), n); if (m != null) { zablokowane.Remove(m); try { h.Unpatch(m, HarmonyPatchType.All, h.Id); } catch { } Zalataj(h, m, pre, fin); } }
                fOfWych = null;
            }
        }

        // Po wczytaniu (obce mody mogły już założyć swoje łatki): szybka ścieżka tylko bez obcych łatek na metodach ofert.
        internal static void SprawdzOferty(HashSet<string> zgodni)
        {
            SzybkieOferty = false;
            if (fOfWych == null) return;
            var obce = new List<string>();
            foreach (var m in metodyOfert)
            {
                if (m == null) return;
                var info = Harmony.GetPatchInfo(m);
                if (info == null) continue;
                foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                    if (lista != null) foreach (var p in lista)
                    {
                        if (zgodni.Contains(p.owner)) continue;
                        // Mieszkańcy (nasz mod): tylko prefiks na AddOutgoingOffer, bezpieczny wielowątkowo; działa przed naszym.
                        if (p.owner == "pl.nerdtv.mieszkancy" && lista == info.Prefixes && m.Name == "AddOutgoingOffer") continue;
                        obce.Add(p.owner + " (" + m.Name + ")");
                    }
            }
            SzybkieOferty = OfertyDozwolone = obce.Count == 0;
            Debug.Log("[Watki] Oferty transferu: " + (SzybkieOferty ? "blokada na rodzaj towaru" : "wspólna blokada – łatają: " + string.Join(", ", obce.ToArray())));
        }

        // __state: bit 0 = wspólna blokada wzięta, wyższe bity = numer towaru + 1 (blokada towaru wzięta).
        static bool OfertaWychPrefix(TransferManager __instance, TransferManager.TransferReason __0, TransferManager.TransferOffer __1, bool __runOriginal, out int __state)
        {
            if (!__runOriginal) { __state = 0; return false; }   // inny mod wycofał ofertę
            return Oferta(__instance, __0, __1, true, out __state);
        }
        static bool OfertaPrzychPrefix(TransferManager __instance, TransferManager.TransferReason __0, TransferManager.TransferOffer __1, bool __runOriginal, out int __state)
        {
            if (!__runOriginal) { __state = 0; return false; }
            return Oferta(__instance, __0, __1, false, out __state);
        }

        static bool Oferta(TransferManager tm, TransferManager.TransferReason material, TransferManager.TransferOffer offer, bool wych, out int __state)
        {
            __state = 0;
            if (!(NaRobotniku && faza)) return true;
            int mat = (int)material & 255;
            if (SzybkieOferty && (offer.Building == 0 ||
                ColossalFramework.Singleton<DistrictManager>.instance.GetPark(ColossalFramework.Singleton<BuildingManager>.instance.m_buildings.m_buffer[offer.Building].m_position) == 0))
            {
                // Dokładnie końcówka oryginału (pętla priorytetów) – bez strefy pieszej nic więcej się nie dzieje.
                var oferty = wych ? fOfWych(tm) : fOfPrzych(tm);
                var ile = wych ? fIleWych(tm) : fIlePrzych(tm);
                var suma = wych ? fSumaWych(tm) : fSumaPrzych(tm);
                lock (zamkiOfert[mat])
                {
                    for (int num = offer.Priority; num >= 0; num--)
                    {
                        int num2 = (int)material * 8 + num;
                        int num3 = ile[num2];
                        if (num3 < 256)
                        {
                            oferty[num2 * 256 + num3] = offer;
                            ile[num2] = (ushort)(num3 + 1);
                            suma[(int)material] += offer.Amount;
                            break;
                        }
                    }
                }
                if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatSzybkie);
                return false;
            }
            BlokadaPrefix(out bool wspolna);
            Monitor.Enter(zamkiOfert[mat]);
            __state = ((mat + 1) << 1) | (wspolna ? 1 : 0);
            return true;
        }

        static void OfertaUsunPrefix(TransferManager.TransferReason __0, out int __state)
        {
            __state = 0;
            if (!(NaRobotniku && faza)) return;
            bool wspolna = false;
            if (!SzybkieOferty) BlokadaPrefix(out wspolna);   // obce łatki – jak dotąd
            int mat = (int)__0 & 255;
            Monitor.Enter(zamkiOfert[mat]);
            __state = ((mat + 1) << 1) | (wspolna ? 1 : 0);
        }

        static Exception OfertaFinalizer(Exception __exception, int __state)
        {
            if ((__state >> 1) != 0) Monitor.Exit(zamkiOfert[(__state >> 1) - 1]);
            if ((__state & 1) != 0) Monitor.Exit(Blokada);
            return __exception;
        }

        // ---------- ModifyMaterialBuffer: blokada na budynek (07.12) ----------
        // Pomiar: ~300 wejść/kl pod wspólną blokadę (dostawy, śmieci, poczta, zakupy). Gra (IL) dla tych typów zmienia w MMB
        // wyłącznie pola danego budynku; wyjątek – sklep w strefie pieszej (zakupy) dopisuje sprzedaż parku → wspólna + budynek.
        // Blokada budynku z jego pozycji (bez numeru – Limit Changer zmienia typ numeru). Zagnieżdżenia (Office → Common → BuildingAI)
        // biorą tę samą blokadę (wielowejściowa). Obce łatki na tych metodach albo typ spoza listy (np. z moda) – wspólna blokada.
        internal static readonly Type[] MmbTypy = { typeof(BuildingAI), typeof(CommonBuildingAI), typeof(CommercialBuildingAI), typeof(OfficeBuildingAI),
            typeof(IndustrialBuildingAI), typeof(IndustrialExtractorAI) };
        static readonly Type[] MmbInstancje = { typeof(ResidentialBuildingAI), typeof(CommercialBuildingAI), typeof(OfficeBuildingAI),
            typeof(IndustrialBuildingAI), typeof(IndustrialExtractorAI) };
        internal static readonly List<MethodInfo> MmbMetody = new List<MethodInfo>();
        internal static bool SzybkieMmb, MmbDozwolone, ProbaMmb = false;   // A/B 07.12: czas klatki bez zmian, konflikty 550 -> ~300/kl – zostaje
        private static readonly object[] zamkiBud = NoweZamki(1024);

        internal static void SprawdzMmb(HashSet<string> zgodni)
        {
            var obce = new List<string>();
            foreach (var m in MmbMetody)
            {
                var info = Harmony.GetPatchInfo(m);
                if (info == null) continue;
                foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                    if (lista != null) foreach (var p in lista) if (!zgodni.Contains(p.owner)) obce.Add(p.owner + " (" + m.DeclaringType.Name + ")");
            }
            SzybkieMmb = MmbDozwolone = MmbMetody.Count == MmbTypy.Length && obce.Count == 0;
            Debug.Log("[Watki] ModifyMaterialBuffer: " + (SzybkieMmb ? "blokada na budynek" : "wspólna blokada" + (obce.Count > 0 ? " – łatają: " + string.Join(", ", obce.ToArray()) : " (nie wszystkie metody)")));
        }

        static int ZamekBudynku(Vector3 p) => (((int)(p.x * 0.125f) * 73856093) ^ ((int)(p.z * 0.125f) * 19349663)) & 1023;

        static void MmbPrefix(BuildingAI __instance, ref Building __1, TransferManager.TransferReason __2, out int __state)
        {
            __state = 0;
            if (!(NaRobotniku && faza)) return;
            bool wspolna = !SzybkieMmb || Array.IndexOf(MmbInstancje, __instance.GetType()) < 0;
            if (!wspolna && __instance is CommercialBuildingAI &&
                ColossalFramework.Singleton<DistrictManager>.instance.GetPark(__1.m_position) != 0) wspolna = true;   // sprzedaż parku
            bool w = false;
            if (wspolna) BlokadaPrefix(out w);
            int z = ZamekBudynku(__1.m_position);
            Monitor.Enter(zamkiBud[z]);
            __state = ((z + 1) << 1) | (w ? 1 : 0);
        }

        static Exception MmbFinalizer(Exception __exception, int __state)
        {
            if ((__state >> 1) != 0) Monitor.Exit(zamkiBud[(__state >> 1) - 1]);
            if ((__state & 1) != 0) Monitor.Exit(Blokada);
            return __exception;
        }

        // ---------- TM:PE ----------
        // TM:PE zastępuje krok pojazdu własnym. Wspólne dane zmienia w nim tylko: przepinanie list pojazdów na odcinkach
        // (ExtVehicleManager.UpdatePosition/Link/Unlink, spawn/despawn), stan parkowania kierowcy (UpdateCarPathState)
        // i rzadkie dodanie świateł (AddTrafficLight). Te metody idą pod wspólną blokadę; reszta (wybór pasa, prędkość,
        // pierwszeństwo) czyta dane albo zapisuje tylko dane danego pojazdu. Liczniki ruchu (AddTraffic) to statystyka –
        // zgubione pojedyncze zliczenie nic nie psuje. Sprawdzone na zdekompilowanym TM:PE 11.x.
        internal static bool TmpeZabezpieczone;
        private static readonly HashSet<string> TmpeMetodyPojazdu = new HashSet<string>
            { "SimulationStep", "CalculateSegmentPosition", "UpdatePathTargetPositions", "CheckNextLane", "ForceTrafficLights", "GetLocalizedStatus" };
        private static readonly string[][] TmpeMetody =
        {
            // 10.12: UpdatePosition bez blokady – poza listami zmienia tylko dane własnego pojazdu, a listy wyłącznie przez
            // Unlink/Link/OnSpawn, które mają blokadę same. Wcześniej brał ją też przy każdym pojeździe bez zmiany odcinka.
            new[] { "TrafficManager.Manager.Impl.ExtVehicleManager", "Unlink", "Link", "OnCreate", "OnSpawn", "OnDespawn",
                    "OnRelease", "OnStartPathFind", "OnCreateVehicle", "OnSpawnVehicle", "OnDespawnVehicle", "OnReleaseVehicle" },
            new[] { "TrafficManager.Manager.Impl.AdvancedParkingManager", "UpdateCarPathState", "UpdateCitizenPathState", "EnterParkedCar",
                    "TryMoveParkedVehicle", "TrySpawnParkedPassengerCar", "TrySpawnParkedPassengerCarRoadSide", "TrySpawnParkedPassengerCarBuilding" },
            // Piesi (etap D): krok pieszego TM:PE zmienia wspólne dane tylko przez stan trasy/parkowania (wyżej) i zwalnianie ścieżek.
            // CitizenApproaching…SimulationStep zapisują wyłącznie dane danego pieszego; CheckTrafficLights ustawia światła jak gra.
            new[] { "TrafficManager.Manager.Impl.ExtCitizenInstanceManager", "Reset", "ReleaseReturnPath", "UpdateReturnPathState" },
            new[] { "TrafficManager.Manager.Impl.TrafficLightManager", "AddTrafficLight" },
        };

        static void ZabezpieczTmpe(Harmony h, HarmonyMethod pre, HarmonyMethod fin)
        {
            TmpeZabezpieczone = false;
            Assembly tm = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                if (asm.GetName().Name == "TrafficManager") { tm = asm; break; }
            if (tm == null) return;
            int przed = zablokowane.Count;
            foreach (var lista in TmpeMetody)
            {
                var typ = tm.GetType(lista[0]);
                if (typ == null) { Debug.LogWarning("[Watki] TM:PE: brak " + lista[0] + " – etap C nie współpracuje z tą wersją"); return; }
                for (int i = 1; i < lista.Length; i++)
                {
                    bool jest = false;
                    foreach (var m in typ.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (m.Name == lista[i] && !m.IsAbstract && !m.IsGenericMethodDefinition)
                        {
                            Zalataj(h, m, pre, fin);
                            if (!zablokowane.Contains(m)) { Debug.LogWarning("[Watki] TM:PE: nie objęto blokadą " + typ.Name + "." + m.Name); return; }
                            jest = true;
                        }
                    if (!jest) { Debug.LogWarning("[Watki] TM:PE: brak " + typ.Name + "." + lista[i] + " – etap C nie współpracuje z tą wersją"); return; }
                }
            }
            TmpeZabezpieczone = true;
            Debug.Log("[Watki] TM:PE: metod pod blokadą " + (zablokowane.Count - przed) + " – etap C może działać razem z TM:PE");
        }

        static MethodBase metodaTaas;
        static volatile bool taasWolna;
        static bool TaasPrefix(out bool __state)
        {
            __state = false;
            if (taasWolna) { if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatSzybkie); return true; }
            BlokadaPrefix(out __state);
            return true;
        }

        static bool BezObcychLatek(MethodBase m, HashSet<string> zgodni)
        {
            if (m == null) return false;
            var info = Harmony.GetPatchInfo(m);
            if (info == null) return true;
            foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                if (lista != null) foreach (var p in lista) if (!zgodni.Contains(p.owner)) return false;
            return true;
        }

        static void ZalatajSzybkie(Harmony h, MethodInfo m, string prefiks, HarmonyMethod fin)
        {
            if (zablokowane.Contains(m)) return;
            try
            {
                h.Patch(m, prefix: new HarmonyMethod(typeof(PojazdyRownolegle), prefiks) { priority = Priority.First }, finalizer: fin);
                zablokowane.Add(m);
                Debug.Log("[Watki] Szybka ścieżka: " + m.DeclaringType.Name + "." + m.Name);
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Szybka ścieżka " + m.Name + ": " + e.Message); }
        }

        static void Zalataj(Harmony h, MethodInfo m, HarmonyMethod pre, HarmonyMethod fin)
        {
            if (zablokowane.Contains(m)) return;
            try { h.Patch(m, prefix: pre, finalizer: fin); zablokowane.Add(m); }
            catch (Exception e) { Debug.LogWarning("[Watki] Etap C: nie objęto blokadą " + m.DeclaringType + "." + m.Name + ": " + e.Message); }
        }

        // Statystyki (ticki Stopwatch): oczekiwanie na blokadę, czas faz, praca robotników.
        internal static long StatCzekanie, StatBlokady, StatKonflikty, StatFazyPojazdy, StatFazyPostacie, StatPraca, StatKroki;
        internal static long StatCzekMapy, StatExtra, StatKrokPoj;

        // Bez parametru __originalMethod: Harmony wstawia wtedy przy KAŻDYM wywołaniu MethodBase.GetMethodFromHandle,
        // a Mono (Unity 5.6) szuka obiektu metody pod globalną blokadą domeny – wszystkie wątki robocze czekały na siebie
        // przy każdym wywołaniu łatanej metody, także takiej, która blokady wcale nie bierze.
        static void BlokadaPrefix(out bool __state)
        {
            if (NaRobotniku && faza)
            {
                if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatBlokady);
                if (!Monitor.TryEnter(Blokada))
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    Monitor.Enter(Blokada);
                    long d = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                    Interlocked.Add(ref StatCzekanie, d);
                    PracaWatku[NrWatku * 8 + 4] += d;
                    if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatKonflikty);
                }
                __state = true;
            }
            else __state = false;
        }

        // Wersja diagnostyczna (tylko gdy Diagnostyka = true przy zakładaniu łatek).
        static void BlokadaPrefixDiag(out bool __state, MethodBase __originalMethod)
        {
            BlokadaPrefix(out __state);
            if (__state)
            {
                Policz(__originalMethod);
                if (glebDiag++ == 0) { startDiag = System.Diagnostics.Stopwatch.GetTimestamp(); metDiag = __originalMethod; }
            }
        }

        internal static string NazwaBlokady => Diagnostyka ? nameof(BlokadaPrefixDiag) : nameof(BlokadaPrefix);

        // Diagnostyka (tymczasowo): które metody najczęściej wchodzą pod blokadę. Liczone już pod blokadą.
        internal static bool Diagnostyka = false;   // true tylko do badań (wolniejsze: liczenie metod pod blokadą)
        private static readonly Dictionary<MethodBase, int> licznikMetod = new Dictionary<MethodBase, int>();
        internal static void Policz(MethodBase m)
        {
            if (m == null) return;
            licznikMetod.TryGetValue(m, out int n);
            licznikMetod[m] = n + 1;
        }

        static void LogujMetody()
        {
            var l = new List<KeyValuePair<MethodBase, int>>(licznikMetod);
            licznikMetod.Clear();
            l.Sort((a, b) => b.Value.CompareTo(a.Value));
            var s = new System.Text.StringBuilder("[Watki] najczęstsze pod blokadą (na 600 klatek): ");
            for (int i = 0; i < l.Count && i < 25; i++) s.Append(l[i].Key.DeclaringType.Name).Append('.').Append(l[i].Key.Name).Append('=').Append(l[i].Value).Append("; ");
            Debug.Log(s.ToString());
            var lc = new List<KeyValuePair<MethodBase, long>>(czasMetod);
            czasMetod.Clear();
            lc.Sort((x, y) => y.Value.CompareTo(x.Value));
            double fq = System.Diagnostics.Stopwatch.Frequency / 1000.0 * 600;
            s = new System.Text.StringBuilder("[Watki] najdłużej pod blokadą ms/kl: ");
            for (int i = 0; i < lc.Count && i < 15; i++) s.Append(lc[i].Key.DeclaringType.Name).Append('.').Append(lc[i].Key.Name).Append('=').Append((lc[i].Value / fq).ToString("F3")).Append("; ");
            Debug.Log(s.ToString());
            var a = new List<KeyValuePair<string, int>>();
            var la = LicznikAtom;
            for (int i = 0; i < la.Length && i < MiejscaAtom.Count; i++) if (la[i] > 0) a.Add(new KeyValuePair<string, int>(MiejscaAtom[i], la[i]));
            Array.Clear(la, 0, la.Length);
            a.Sort((x, y) => y.Value.CompareTo(x.Value));
            s = new System.Text.StringBuilder("[Watki] najczęstsze zapisy atomowe: ");
            for (int i = 0; i < a.Count && i < 25; i++) s.Append(a[i].Key).Append('=').Append(a[i].Value).Append("; ");
            Debug.Log(s.ToString());
        }

        // Co ~10 s (600 kroków pojazdów) wpis do logu gry.
        static void LogujStatystyki()
        {
            TrasyTmpe.Odswiez(); if (++StatKroki % 600 != 0) return;
            if (!Scinki.TrybDewelopera) return;   // statystyki co ~10 s tylko u dewelopera
            double f = System.Diagnostics.Stopwatch.Frequency / 1000.0, n = 600;
            Debug.Log(string.Format("[Watki] statystyki/klatkę: fazy pojazdów {0:F2} ms, fazy postaci {1:F2} ms, praca robotników (suma) {2:F2} ms, " +
                "czekanie na blokadę (suma) {3:F2} ms, wejść pod blokadę {4:F0}, konfliktów {5:F0}, szybkich ścieżek {6:F0}",
                StatFazyPojazdy / f / n, StatFazyPostacie / f / n, StatPraca / f / n, StatCzekanie / f / n, StatBlokady / n, StatKonflikty / n, StatSzybkie / n));
            StatSzybkie = 0;
            if (StatRtBezBlokady + StatRtWlasna > 0)
            {
                Debug.Log(string.Format("[Watki] Real Time UpdateLocation/klatkę: bez blokady {0:F0}, pod blokadą RT {1:F0}, czekanie na blokadę RT (suma) {2:F2} ms",
                    StatRtBezBlokady / n, StatRtWlasna / n, StatRtCzekanie / f / n));
                StatRtBezBlokady = StatRtWlasna = StatRtCzekanie = 0;
            }
            Debug.Log(string.Format("[Watki] najcięższy kafel w fazie pojazdów: średnio {0:F0} pojazdów", StatMaxKafel / (double)Math.Max(1, StatKafliN)));
            StatMaxKafel = StatKafliN = 0;
            LogujDiagnostyke(f, n);
            Debug.Log(string.Format("[Watki] krok pojazdów/klatkę: całość {0:F2} ms, ExtraSimulationStep {1:F2} ms, czekanie na mapy wpływów {2:F2} ms, " +
                "czekanie na blokady-liście (suma) {3:F2} ms, fazy budynków {4:F2} ms",
                StatKrokPoj / f / n, StatExtra / f / n, StatCzekMapy / f / n, StatCzekanieLisci / f / n, StatFazyBudynki / f / n));
            StatCzekanieLisci = 0; StatFazyBudynki = 0;
            StatFazyPojazdy = StatFazyPostacie = StatPraca = StatCzekanie = StatBlokady = StatKonflikty = 0;
            StatKrokPoj = StatExtra = StatCzekMapy = 0;
            if (Diagnostyka) lock (Blokada) LogujMetody();
            // Pomiar faz wg rodzaju (0 pojazdy, 1 postacie, 2 budynki, 3 mieszkańcy): średni czas fazy, średnie spóźnienie
            // robotnika (od otwarcia fazy do wejścia do pracy), ilu się zgłosiło / ilu budzono.
            var s = new System.Text.StringBuilder("[Watki] fazy (kafle pieszych " + (PiesiMale ? "100" : "200") + " m, czekający " + (CzekajacyRozproszeni ? "ROZPROSZENI" : "w kaflach") + "): ");
            string[] nazwy = { "pojazdy", "postacie", "budynki", "mieszkańcy" };
            for (int i = 0; i < 4; i++)
            {
                if (statFazN[i] == 0) continue;
                s.AppendFormat("{0}: faz/kl {1:F1}, faza {2:F3} ms, spóźnienie {3:F3} ms, zgłoszeń {4:F1}/budzonych {5:F1}, obiektów w fazie {6:F0}, najcięższy kafel {7:F0}; ", nazwy[i], statFazN[i] / n,
                    statFazaCzas[i] / f / statFazN[i], statBudzenie[i] / f / Math.Max(1, statUczestnicy[i]), statUczestnicy[i] / (double)statFazN[i], statBudzeni[i] / (double)statFazN[i], statObiektyFazy[i] / (double)statFazN[i], statMaksKafla[i] / (double)statFazN[i]);
                statFazN[i] = statFazaCzas[i] = statBudzenie[i] = statUczestnicy[i] = statBudzeni[i] = statMaksKafla[i] = statObiektyFazy[i] = 0;
            }
            s.Append("| postacie wg fazy ms/kl: ");
            for (int k = 0; k < 5; k++) { s.Append((statKolorP[k] / f / n).ToString("F2")).Append(k < 4 ? " / " : " "); statKolorP[k] = 0; }
            s.Append("| czekanie na liście ms/kl: ").Append(CzekanieLisci(f, n));
            Debug.Log(s.ToString());
            // Diagnoza 08.12: koszt postaci wg rodzaju (suma wszystkich wątków na klatkę, liczba na klatkę, µs na obiekt).
            {
                string[] kn = { "idący", "czekający na transport", "jadący", "czekający na trasę", "inne", "pojazdy w rundzie" };
                var d = new System.Text.StringBuilder("[Watki] postacie wg rodzaju (suma wątków/klatkę): ");
                for (int k = 0; k < 6; k++)
                {
                    long cz = 0, il = 0;
                    for (int w = 0; w < 64; w++) { cz += DiagKatCzas[w * 8 + k]; il += DiagKatIle[w * 8 + k]; DiagKatCzas[w * 8 + k] = 0; DiagKatIle[w * 8 + k] = 0; }
                    double ms = cz / f / n;
                    d.AppendFormat("{0} {1:F2} ms ({2:F0} szt., {3:F2} µs/szt.); ", kn[k], ms, il / (double)n, il > 0 ? ms * 1000.0 * n / il : 0);
                }
                Debug.Log(d.ToString());
            }
            // Próba A/B w jednym uruchomieniu: czuwanie robotników na zmianę 0 / 400 co ~10 s.
            if (ProbaCzuwania) CzuwanieRobotnika = CzuwanieRobotnika == 0 ? 400 : 0;
            Debug.Log("[Watki] " + SpisFlag());
            if (ProbaKafliPieszych) PiesiMale = !PiesiMale;
            if (ProbaRozproszenia) CzekajacyRozproszeni = !CzekajacyRozproszeni;
            if (ProbaOdkladania) { Debug.Log("[Watki] próba odkładania: okres powyżej " + (OdkladajPorazki ? "ODKŁADANE" : "pod blokadą") + ", odłożonych " + StatOdlozone); StatOdlozone = 0; OdkladajPorazki = !OdkladajPorazki; }
            if (ProbaScalania) { Debug.Log("[Watki] próba scalania: okres powyżej " + (ScalCzekajacych ? "SCALENI" : "osobno")); ScalCzekajacych = !ScalCzekajacych; }
            if (ProbaKolejki) { Debug.Log("[Watki] próba kolejki: okres powyżej " + (KolejkaZaleznosci ? "KOLEJKA" : "kolory")); KolejkaZaleznosci = !KolejkaZaleznosci; }
        }

        internal static bool ProbaCzuwania = false;   // próba 07.12: spóźnienie robotnika 5–20 µs, czuwanie bez zysku
        private static long fazaOtwarta;
        private static readonly long[] statKolorP = new long[5];
        internal static readonly long[] DiagKatCzas = new long[64 * 8], DiagKatIle = new long[64 * 8];
        private static readonly long[] statFazaCzas = new long[4], statBudzenie = new long[4], statUczestnicy = new long[4], statFazN = new long[4], statBudzeni = new long[4], statMaksKafla = new long[4], statObiektyFazy = new long[4];

        static Exception BlokadaFinalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                if (Diagnostyka && glebDiag > 0 && --glebDiag == 0 && metDiag != null)
                {
                    czasMetod.TryGetValue(metDiag, out long c);
                    czasMetod[metDiag] = c + System.Diagnostics.Stopwatch.GetTimestamp() - startDiag;   // jeszcze pod blokadą
                }
                Monitor.Exit(Blokada);
            }
            return __exception;
        }

        // Node Controller Renewal (2472062376) adds a rotation to the current
        // vehicle frame. Only the helper that reads shared path and node data
        // needs the worker lock. The trailer callback uses a different helper.
        static bool GuardNodeTwist(MethodInfo target, Patch patch)
        {
            if (patch.owner != "NodeController" || target.Name != "SimulationStep" ||
                target.IsStatic || target.ReturnType != typeof(void)) return false;
            try
            {
                var t = target.DeclaringType;
                bool trailer = t == typeof(CarTrailerAI);
                if (!trailer && t != typeof(CarAI) && t != typeof(TrainAI) && t != typeof(TramBaseAI)) return false;
                var fn = patch.PatchMethod;
                if (fn == null || !fn.IsStatic || fn.DeclaringType?.FullName != "NodeController.Patches.SimulationStepPatches" ||
                    fn.Name != (trailer ? "SimulationStepTrailerTranspiler" : "SimulationStepTranspiler") ||
                    fn.Module.ModuleVersionId != new Guid("037633f0-4008-446c-83cc-840b29588139")) return false;

                var args = target.GetParameters();
                var vehicle = typeof(Vehicle).MakeByRefType();
                if (args.Length != 6 || (args[0].ParameterType != typeof(ushort) && args[0].ParameterType != typeof(uint)) ||
                    args[1].ParameterType != vehicle || args[2].ParameterType != typeof(Vehicle.Frame).MakeByRefType() ||
                    args[3].ParameterType != args[0].ParameterType || args[4].ParameterType != vehicle ||
                    args[5].ParameterType != typeof(int)) return false;

                var other = Harmony.GetPatchInfo(fn);
                if (other != null && other.Owners.Count != 0) return false;
                const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                var helper = fn.DeclaringType.GetMethod(trailer ? "GetTrailerTwist" : "GetTwist", flags, null, new[] { vehicle }, null);
                if (helper == null || helper.ReturnType != typeof(Quaternion) || helper.ContainsGenericParameters) return false;
                return GuardTwistHelper(helper, patch.owner);
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Node twist: " + e.Message); return false; }
        }

        // A cached entry alone does not prove the guard survived a reload.
        static bool GuardTwistHelper(MethodInfo helper, string owner)
        {
            var before = Harmony.GetPatchInfo(helper);
            if (before != null && before.Owners.Count != 0 && !latkiZablokowane.Contains(helper)) return false;
            if (harmonyObce == null || !ZablokujLatke(helper, owner)) return false;
            var live = Harmony.GetPatchInfo(helper);
            return live != null && live.Prefixes.Count == 1 && live.Finalizers.Count == 1 &&
                live.Postfixes.Count == 0 && live.Transpilers.Count == 0 &&
                live.Prefixes[0].owner == harmonyObce.Id && live.Finalizers[0].owner == harmonyObce.Id &&
                live.Prefixes[0].PatchMethod == AccessTools.Method(typeof(PojazdyRownolegle), nameof(BlokadaPrefix)) &&
                live.Finalizers[0].PatchMethod == AccessTools.Method(typeof(PojazdyRownolegle), nameof(BlokadaFinalizer));
        }

        // Diagnostyka: czas trzymania blokady wg metody zewnętrznej (zagnieżdżone wejścia liczone do pierwszej).
        [ThreadStatic] static int glebDiag;
        [ThreadStatic] static long startDiag;
        [ThreadStatic] static MethodBase metDiag;
        private static readonly Dictionary<MethodBase, long> czasMetod = new Dictionary<MethodBase, long>();

        internal static readonly object BlokadaSiatki = new object();

        static void SiatkaPrefix(out bool __state)
        {
            if (NaRobotniku && faza) { Monitor.Enter(BlokadaSiatki); __state = true; }
            else __state = false;
        }

        static Exception SiatkaFinalizer(Exception __exception, bool __state)
        {
            if (__state) Monitor.Exit(BlokadaSiatki);
            return __exception;
        }

        // Po wczytaniu: etap C tylko, gdy żaden inny mod nie łata metod AI pojazdów (np. TM:PE).
        internal static void SprawdzZgodnosc(HashSet<string> zgodni)
        {
            Aktywne = false;
            PostacieAktywne = false;
            BudynkiAktywne = false;
            SprawdzOferty(zgodni);
            SprawdzMmb(zgodni);
            // Liczbę wątków ustalamy przy pierwszym wczytaniu miasta (robotnicy powstają raz na uruchomienie gry).
            if (robotnicy == null) Watki = WatkiUzytkownika > 0 ? Mathf.Clamp(WatkiUzytkownika, 1, Math.Min(58, LimitProcesora.Cpu)) : WatkiAuto + LimitProcesora.ZapasRobotnikow;
            if (Watki < 2)
            {
                Debug.Log("[Watki] Etapy C, D, E wyłączone – za mało rdzeni procesora (" + LimitProcesora.Cpu + " wątków); działają pętle pojazdów i mapy wpływów.");
                return;
            }
            taasWolna = BezObcychLatek(metodaTaas, zgodni);
            Debug.Log("[Watki] TransportArriveAtSource: " + (taasWolna ? "bez blokady (tylko odczyt)" : "pod blokadą – łatają ją inne mody"));
            var obcy = new HashSet<string>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] typy;
                try { typy = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { typy = e.Types; } catch { continue; }
                foreach (var t in typy)
                {
                    if (t == null || !typeof(VehicleAI).IsAssignableFrom(t)) continue;
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (zablokowane.Contains(m)) continue;   // metoda i tak wykonuje się pod wspólną blokadą – obca łatka nie szkodzi
                        Patches info;
                        try { info = Harmony.GetPatchInfo(m); } catch { continue; }
                        if (info == null) continue;
                        foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                            if (lista != null) foreach (var p in lista)
                            {
                                if (zgodni.Contains(p.owner) || ObcaSprawdzona(m, p, info)) continue;
                                if (TmpeZabezpieczone && p.owner == "me.tmpe" && TmpeMetodyPojazdu.Contains(m.Name)) continue;
                                if (lista == info.Transpilers && GuardNodeTwist(m, p)) continue;
                                obcy.Add(p.owner + " (" + t.Name + "." + m.Name + ")");
                            }
                    }
                }
            }
            // Etap D: obce łatki na metodach ruchu postaci (nie pod blokadą) wyłączają tylko etap D.
            var obcyD = new HashSet<string>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] typy;
                try { typy = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { typy = e.Types; } catch { continue; }
                foreach (var t in typy)
                {
                    if (t == null || !typeof(CitizenAI).IsAssignableFrom(t)) continue;
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (zablokowane.Contains(m)) continue;
                        Patches info;
                        try { info = Harmony.GetPatchInfo(m); } catch { continue; }
                        if (info == null) continue;
                        bool zapytanie = m.Name.StartsWith("Get") || m.Name.StartsWith("Is") || m.Name.StartsWith("Can");
                        // Kroki mieszkańca/gospodarstwa (uint, ref Citizen / ref CitizenUnit) nie liczą się w fazach postaci –
                        // ich łatki (np. Realistic Residents) sprawdza etap F; nie wyłączają etapu D.
                        if (m.Name == "SimulationStep" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(uint)) continue;
                        foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                            if (lista != null) foreach (var p in lista)
                            {
                                if (zgodni.Contains(p.owner) || zapytanie || ObcaSprawdzona(m, p, info)) continue;   // zapytania (Get/Is/Can) nie zapisują wspólnych danych
                                if (TmpeZabezpieczone && p.owner == "me.tmpe" && t == typeof(HumanAI) && (m.Name == "SimulationStep" || m.Name == "CheckTrafficLights")) continue;
                                // Sprawdzone ręcznie: Realistic Walking Speed w kroku ruchu zmienia tylko wyliczenie prędkości roweru.
                                if (p.owner == "egi.citiesskylinesmods.realisticwalkingspeed" && m.Name == "SimulationStep") continue;
                                obcyD.Add(p.owner + " (" + t.Name + "." + m.Name + ")");
                            }
                    }
                }
            }
            SprawdzBudynki(zgodni);
            try { SprawdzObywateli(ZgodniF(zgodni)); }
            catch (Exception e) { ObywateleAktywne = JednostkiAktywne = false; Debug.LogError("[Watki] Etap F: " + e); }
            if (obcyD.Count > 0)
                Debug.LogWarning("[Watki] Etap D wyłączony – inne mody zmieniają ruch postaci: " + string.Join(", ", new List<string>(obcyD).GetRange(0, Math.Min(15, obcyD.Count)).ToArray()));
            else PostacieAktywne = true;
            if (Scinki.TrybDewelopera && ProfilObcych.Wlaczony)   // tylko na żądanie: sam pomiar spowalnia grę (09.12: 32% → 5%)
                try { ProfilObcych.Wlacz(); } catch (Exception e) { Debug.LogWarning("[Watki] Profil łatek: " + e.Message); }

            // Pętla gry w CitizenManager.SimulationStepImpl przy naszych fazach już tylko pomija policzonych – pomijamy ją całą,
            // gdy nikt poza nami (i zgodnymi: Limit Changer, pomiary) tej metody nie łata.
            PomijajPetleGry = false;
            try
            {
                var info = Harmony.GetPatchInfo(AccessTools.Method(typeof(CitizenManager), "SimulationStepImpl"));
                var obcyCm = new List<string>();
                // Finalizery (np. Healkit – łapie wyjątki) działają też przy pominiętej pętli, więc nie przeszkadzają.
                if (info != null)
                {
                    string[] rodzaj = { "prefiks", "postfiks", "transpiler" };
                    var listy = new[] { info.Prefixes, info.Postfixes, info.Transpilers };
                    for (int r = 0; r < 3; r++)
                        if (listy[r] != null) foreach (var p in listy[r])
                            // Healkit tylko obudowuje kroki łapaniem błędów; mieszkańców i postacie i tak liczymy my (każdy w try/catch).
                            // Lifecycle Rebalance: prefiks na wątku symulacji przed krokiem sprząta puste rodziny w domach – działa
                            // niezależnie od tego, czy pętla gry się wykona (Harmony woła wszystkie prefiksy).
                            if (!zgodni.Contains(p.owner) && p.owner != "strad.healkitMod.v1" &&
                                !(r == 0 && p.owner == Lcr && p.PatchMethod?.DeclaringType?.FullName == "LifecycleRebalance.CitizenManagerPatches"))
                                obcyCm.Add(p.owner + " " + rodzaj[r]);
                }
                PomijajPetleGry = PetlaDozwolona = obcyCm.Count == 0;
                Debug.Log("[Watki] Pusta pętla postaci gry: " + (PomijajPetleGry ? "pomijana" : "zostaje (łatają: " + string.Join(", ", obcyCm.ToArray()) + ")"));
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Pusta pętla postaci: " + e.Message); }

            if (obcy.Count > 0)
            {
                Powod = "inne mody zmieniają zachowanie pojazdów: " + string.Join(", ", new List<string>(obcy).GetRange(0, Math.Min(15, obcy.Count)).ToArray());
                Debug.LogWarning("[Watki] Etap C wyłączony – " + Powod);
                if (PostacieAktywne) { StartRobotnikow(); Debug.Log("[Watki] Etap D aktywny: postacie na " + Watki + " wątkach."); }
                return;
            }
            StartRobotnikow();
            Aktywne = true;
            Powod = "";
            Debug.Log("[Watki] Etap C aktywny: pojazdy na " + Watki + " wątkach." + (PostacieAktywne ? " Etap D aktywny: postacie na " + Watki + " wątkach." : ""));
        }

        // ---------- robotnicy ----------
        private static Thread[] robotnicy;
        private static readonly AutoResetEvent[] startR = new AutoResetEvent[64];
        private static readonly ManualResetEvent[] koniecR = new ManualResetEvent[64];
        internal static readonly uint[] WatkiRobotnikow = new uint[64];

        static void StartRobotnikow()
        {
            if (robotnicy != null) return;
            robotnicy = new Thread[Watki - 1];
            for (int i = 0; i < robotnicy.Length; i++)
            {
                int nr = i;
                startR[i] = new AutoResetEvent(false);
                koniecR[i] = new ManualResetEvent(true);
                robotnicy[i] = new Thread(() => Robotnik(nr)) { IsBackground = true, Name = "Watki: pojazdy " + (nr + 2), Priority = LimitProcesora.PriorytetPomocnikow };
                robotnicy[i].Start();
            }
        }

        // Procesory hybrydowe (Intel 12.+ gen.): faza czeka na najwolniejszego robotnika, a robotnik na rdzeniu E liczy wolniej.
        // TrybRdzeni 1 = robotnicy tylko na rdzeniach P (twarde przypisanie tylko robotników – nigdy wątku głównego Unity).
        internal static bool ProbaRdzeni = false;   // A/B 07.12: tylko P 6,1–6,6 ms vs wszystkie 5,7–6,0 – bez zysku, Windows rozdziela dobrze
        internal static volatile int TrybRdzeni;
        [ThreadStatic] static int trybRdzeniWatku;
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern UIntPtr SetThreadAffinityMask(IntPtr h, UIntPtr maska);

        static void UstawRdzenie()
        {
            int t = TrybRdzeni;
            trybRdzeniWatku = t;
            long m = t == 1 && Podglad.MaskaP != 0 ? Podglad.MaskaP : Podglad.MaskaWszystkie;
            if (m != 0) SetThreadAffinityMask(GetCurrentThread(), new UIntPtr((ulong)m));
        }

        static void Robotnik(int nr)
        {
            NaRobotniku = true;
            NrWatku = nr + 1;
            WatkiRobotnikow[nr + 1] = Podglad.GetCurrentThreadId();
            int ostatnia = 0;
            while (true)
            {
                // Fazy idą seriami (pojazdy, postacie, budynki, mieszkańcy – ok. 17 na klatkę): po fazie robotnik chwilę
                // (~0,1 ms) wypatruje następnej, zamiast zasypiać – budzenie przez system kosztuje dziesiątki µs na fazę.
                bool jest = false;
                for (int s = 0; s < CzuwanieRobotnika; s++)
                {
                    int g = Thread.VolatileRead(ref generacja);
                    if ((g & 1) != 0 && g != ostatnia) { jest = true; break; }
                    Thread.SpinWait(20);
                }
                if (!jest) startR[nr].WaitOne();
                // Zgłoś się, potem sprawdź, czy faza wciąż otwarta (nieparzysta generacja). Spóźniony robotnik
                // (obudzony po zamknięciu fazy) wraca do czekania – wątek symulacji na niego nie czeka.
                Interlocked.Increment(ref aktywni);
                try
                {
                    int g = Thread.VolatileRead(ref generacja);
                    if ((g & 1) != 0 && g != ostatnia)
                    {
                        ostatnia = g;
                        int tr = tryb & 3;
                        Interlocked.Add(ref statBudzenie[tr], System.Diagnostics.Stopwatch.GetTimestamp() - fazaOtwarta);
                        Interlocked.Increment(ref statUczestnicy[tr]);
                        if (trybRdzeniWatku != TrybRdzeni) UstawRdzenie();
                        Pracuj();
                    }
                }
                finally { Interlocked.Decrement(ref aktywni); }
            }
        }

        // Generacja fazy: nieparzysta = faza otwarta, parzysta = zamknięta. aktywni = robotnicy w trakcie fazy.
        private static int generacja, aktywni;
        internal static int CzuwanieRobotnika = 0;   // test 120: bez zysku (fazy tyle samo), więcej CPU – wyłączone;   // ile krótkich pętli (ok. 1 µs) robotnik czeka na następną fazę

        // ---------- dane jednej fazy ----------
        private static int[] ids = new int[0];
        const int PASY_TAB = NA_BOK_PIESI_MALE * NA_BOK_PIESI_MALE + ROZPROSZONE;   // tablice na największy podział (postacie 100 m)
        private static readonly int[] poczatekPasa = new int[PASY_TAB + 1];
        private static readonly int[] licznikPasa = new int[PASY_TAB];
        private static int[] pasyFazy = new int[PASY_TAB];
        private static readonly int[] wagaFazy = new int[PASY_TAB];
        internal static long StatMaxKafel, StatKafliN;
        private static int ilePasowFazy, nastepnyPas;

        // ---------- kolejka zależności (07.12) ----------
        // Wcześniej 4 kolory kafli = 4 bariery: każda czekała na najcięższy kafel swojego koloru, reszta wątków stała.
        // Teraz jedna faza: kafel rusza, gdy skończą się jego SĄSIEDZI o niższym kolorze (nie cała mapa). Dwa sąsiednie
        // kafle nadal nigdy nie liczą się naraz (wyższy kolor czeka na niższego sąsiada), więc gwarancja ta sama co przy
        // kolorach: równolegle tylko kafle z co najmniej jednym kaflem odstępu. Kolejność między odległymi kaflami – bez znaczenia.
        // A/B 07.12 (ok. 25 okresów na wariant, ta sama gra): pojazdy 1,66 → 1,25 ms, piesi 3,01 → 2,81, budynki 0,87 → 0,57 ms/kl.
        internal static bool KolejkaZaleznosci = true, ProbaKolejki = false;
        private static volatile bool dag;
        private static readonly int[] zaleznosci = new int[PASY_TAB];
        private static readonly int[] gotowe = new int[PASY_TAB];
        private static int gotoweZapis, gotoweOdczyt, dagRazem, dagBok;

        static bool Pelny(int q) => poczatekPasa[q + 1] > poczatekPasa[q] || (laczone && q < lacznePasy && poczV[q + 1] > poczV[q]);
        static int KolorPasa(int q, int bok) => ((q % bok) & 1) | (((q / bok) & 1) << 1);

        // Następny kafel do policzenia; false = w tej fazie nie ma już nic do wzięcia.
        static bool WezPas(out int p)
        {
            if (!dag)
            {
                int k = Interlocked.Increment(ref nastepnyPas) - 1;
                if (k >= ilePasowFazy) { p = -1; return false; }
                p = pasyFazy[k];
                return true;
            }
            int h = Interlocked.Increment(ref gotoweOdczyt) - 1;
            if (h >= dagRazem) { p = -1; return false; }
            // Miejsce h na pewno się zapełni (każdy kafel trafia do kolejki dokładnie raz) – czekamy, aż sąsiad skończy.
            int s = 0;
            while ((p = Thread.VolatileRead(ref gotowe[h])) < 0)
            {
                if (++s < 200) Thread.SpinWait(20);
                else { Thread.Sleep(0); s = 100; }
            }
            return true;
        }

        // Kafel skończony: zwalnia sąsiadów o wyższym kolorze, którym nie zostało już nic do czekania.
        static void ZakonczPas(int p)
        {
            if (!dag || p >= dagBok * dagBok) return;   // przegródka czekających – bez sąsiadów
            int bok = dagBok, ix = p % bok, iz = p / bok, kol = KolorPasa(p, bok);
            for (int dz = -1; dz <= 1; dz++)
            {
                int z = iz + dz;
                if (z < 0 || z >= bok) continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = ix + dx;
                    if ((dx | dz) == 0 || x < 0 || x >= bok) continue;
                    int q = x + z * bok;
                    if (!Pelny(q) || KolorPasa(q, bok) <= kol) continue;
                    if (Interlocked.Decrement(ref zaleznosci[q]) == 0)
                        Thread.VolatileWrite(ref gotowe[Interlocked.Increment(ref gotoweZapis) - 1], q);
                }
            }
        }

        // Przygotowanie jednej fazy dla 4 kolorów naraz. Zwraca liczbę kafli.
        // Czekający na przystankach (przegródki za kaflami) stoją w miejscu i zmieniają tylko swoje dane (reszta pod blokadą),
        // więc mogą iść razem z kaflami – bez osobnej, piątej bariery. Tylko postacie; pojazdy przed wyjazdem zostają osobno.
        // A/B 07.12 (31 par okresów): fazy postaci 2,97 → 2,88 ms/kl, lepiej w 19 z 31 par, bez błędów.
        internal static bool ScalCzekajacych = true, ProbaScalania = false;

        static int PrzygotujDag(int bok, bool zCzekajacymi)
        {
            int razem = 0;
            if (zCzekajacymi)
                for (int p = bok * bok; p < bok * bok + ROZPROSZONE; p++)
                    if (Pelny(p)) { zaleznosci[p] = 0; pasyFazy[razem++] = p; }
            for (int p = 0, pasy = bok * bok; p < pasy; p++)
            {
                if (!Pelny(p)) continue;
                int ix = p % bok, iz = p / bok, kol = KolorPasa(p, bok), d = 0;
                for (int dz = -1; dz <= 1; dz++)
                {
                    int z = iz + dz;
                    if (z < 0 || z >= bok) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = ix + dx;
                        if ((dx | dz) == 0 || x < 0 || x >= bok) continue;
                        int q = x + z * bok;
                        if (Pelny(q) && KolorPasa(q, bok) < kol) d++;
                    }
                }
                zaleznosci[p] = d;
                pasyFazy[razem++] = p;
            }
            // Gotowe od razu (bez niższych sąsiadów) – najcięższe na początek; reszta miejsc pusta (-1).
            int r = 0;
            for (int i = 0; i < razem; i++)
            {
                int p = pasyFazy[i];
                if (zaleznosci[p] == 0) { gotowe[r] = p; wagaFazy[r] = -IlePas(p); r++; }
            }
            Array.Sort(wagaFazy, gotowe, 0, r);
            for (int i = r; i < razem; i++) gotowe[i] = -1;
            gotoweZapis = r; gotoweOdczyt = 0; dagRazem = razem; dagBok = bok;
            return razem;
        }
        private static Vehicle[] bufor;
        private static Vector3 lodPos;
        private static Exception pierwszyBlad;

        // Wywoływane przez Pojazdy.KrokPrefix zamiast sekwencyjnej pętli porcji. Zwraca false, gdy trzeba liczyć po staremu.
        internal static bool Krok(Vehicle[] buf, long[] bity, int num5, int num6, Vector3 physicsLodRefPos)
        {
            if (!Wlaczone || !Aktywne || robotnicy == null) return false;
            bufor = buf; lodPos = physicsLodRefPos;
            if (ids.Length < num6 - num5 + 1) ids = new int[num6 - num5 + 1];

            // 1) Pojazdy porcji (prowadzące) i ich pasy – sortowanie przez zliczanie, w pasie rosnąco po numerze.
            naBok = NA_BOK_POJ; szerokosc = SZEROKOSC_POJ;
            Array.Clear(licznikPasa, 0, PASY + ROZPROSZONE);
            int n = 0, r = 0;
            // Pas liczony raz na pojazd (pozycja + flagi to odczyty rozrzucone w pamięci) i zapamiętany na drugi przebieg –
            // kolejność i rozdział pojazdów bez drogi (licznik r) dokładnie jak przy liczeniu dwa razy.
            if (pasVTmp.Length < ids.Length) { pasVTmp = new int[ids.Length]; idVTmp = new int[ids.Length]; }
            for (int w = num5 >> 6; w <= num6 >> 6; w++)
            {
                long x = bity[w];
                while (x != 0)
                {
                    int bit = Ntz(x);
                    int l = (w << 6) | bit;
                    x &= x - 1;
                    if (l < num5 || l > num6) continue;
                    if ((buf[l].m_flags & Vehicle.Flags.Created) == 0 || buf[l].m_leadingVehicle != 0) continue;
                    int p = PasPojazdu(buf, l, ref r);
                    licznikPasa[p]++;
                    pasVTmp[n] = p; idVTmp[n] = l;
                    n++;
                }
            }
            if (n < 64) return false;   // za mało pracy – nie opłaca się
            poczatekPasa[0] = 0;
            for (int p = 0; p < PASY + ROZPROSZONE; p++) poczatekPasa[p + 1] = poczatekPasa[p] + licznikPasa[p];
            Array.Clear(licznikPasa, 0, PASY + ROZPROSZONE);
            for (int i = 0; i < n; i++) { int p = pasVTmp[i]; ids[poczatekPasa[p] + licznikPasa[p]++] = idVTmp[i]; }

            LogujStatystyki();
            long tFaz = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Fazy(); }
            finally { StatFazyPojazdy += System.Diagnostics.Stopwatch.GetTimestamp() - tFaz; }
            return true;
        }

        static int Pas(Vehicle[] buf, int l) => Kafel(buf[l].GetLastFramePosition());

        // ---------- wspólna runda postaci i pojazdów (07.12) ----------
        // Gra liczy w klatce: budynki, postacie, (transfer, prąd, woda…), pojazdy. Każda nasza runda kończy się czekaniem
        // wszystkich wątków na najcięższy kafel. Tu pojazdy na drodze liczą się w rundzie postaci: kafel liczy swoje postacie,
        // zaraz potem swoje pojazdy – wątki, które czekałyby na koniec postaci, biorą pojazdy. Ta sama gwarancja odstępu
        // (kolejka zależności), ta sama blokada zdarzeń. Pojazdy przed wyjazdem (bez Spawned) – osobna krótka runda zaraz po.
        // Kolejność w klatce: pojazdy przed TransferManagerem zamiast po – nowy pojazd z tej klatki liczy się w następnym cyklu.
        // A/B 07.12 (1 Million 3.0, bez TM:PE): łączone 6,55–7,45 ms/kl, osobno 5,94–6,16 – GORZEJ o ~0,4–0,6 ms
        // (cięższe kafle wydłużają łańcuch kolejki zależności). Wyłączone.
        internal static bool LaczRundy = false, ProbaLaczenia = false;
        [ThreadStatic] static bool wRundziePostaci;
        private static bool laczone;
        private static int lacznePasy;
        private static uint klatkaWczesnie = uint.MaxValue;
        private static int[] idsV = new int[0];
        private static readonly int[] poczV = new int[PASY_TAB + 1];
        private static readonly int[] licznikV = new int[PASY_TAB];
        private static Vector3 lodPosV;
        private static int nWczesnie;

        internal static bool PoliczoneWczesnie(uint klatka) => klatkaWczesnie == klatka;

        internal static bool MoznaWczesnie(Vehicle[] buf, long[] bity, int num5, int num6)
        {
            if (!wRundziePostaci || !LaczRundy || !Wlaczone || !Aktywne || robotnicy == null || PiesiMale || Przejscie) return false;
            int n = 0;
            for (int w = num5 >> 6; w <= num6 >> 6 && w < bity.Length; w++)
            {
                long x = bity[w];
                while (x != 0)
                {
                    int l = (w << 6) | Ntz(x);
                    x &= x - 1;
                    if (l < num5 || l > num6) continue;
                    if ((buf[l].m_flags & Vehicle.Flags.Created) != 0 && buf[l].m_leadingVehicle == 0) n++;
                }
            }
            return n >= 64;
        }

        // Listy pojazdów porcji wg kafla (jak w Krok), do poczV/idsV. Liczy się dopiero we wspólnej rundzie.
        internal static bool PrzygotujWczesnie(Vehicle[] buf, long[] bity, int num5, int num6, Vector3 physicsLodRefPos, uint klatka)
        {
            bufor = buf; lodPosV = physicsLodRefPos;
            naBok = NA_BOK_POJ; szerokosc = SZEROKOSC_POJ;
            if (idsV.Length < num6 - num5 + 1) idsV = new int[num6 - num5 + 1];
            Array.Clear(licznikV, 0, PASY + ROZPROSZONE);
            int r = 0, n = 0;
            for (int w = num5 >> 6; w <= num6 >> 6; w++)
            {
                long x = bity[w];
                while (x != 0)
                {
                    int l = (w << 6) | Ntz(x);
                    x &= x - 1;
                    if (l < num5 || l > num6) continue;
                    if ((buf[l].m_flags & Vehicle.Flags.Created) == 0 || buf[l].m_leadingVehicle != 0) continue;
                    licznikV[PasPojazdu(buf, l, ref r)]++;
                    n++;
                }
            }
            poczV[0] = 0;
            for (int p = 0; p < PASY + ROZPROSZONE; p++) poczV[p + 1] = poczV[p] + licznikV[p];
            Array.Clear(licznikV, 0, PASY + ROZPROSZONE);
            r = 0;
            for (int w = num5 >> 6; w <= num6 >> 6; w++)
            {
                long x = bity[w];
                while (x != 0)
                {
                    int l = (w << 6) | Ntz(x);
                    x &= x - 1;
                    if (l < num5 || l > num6) continue;
                    if ((buf[l].m_flags & Vehicle.Flags.Created) == 0 || buf[l].m_leadingVehicle != 0) continue;
                    int p = PasPojazdu(buf, l, ref r);
                    idsV[poczV[p] + licznikV[p]++] = l;
                }
            }
            nWczesnie = n;
            klatkaWczesnie = klatka;
            LogujStatystyki();
            return true;
        }

        // Obiektów w kafelku do wag (pojazd ok. 4× droższy od postaci).
        static int IlePas(int p) => poczatekPasa[p + 1] - poczatekPasa[p] + (laczone && p < lacznePasy ? 4 * (poczV[p + 1] - poczV[p]) : 0);

        // Po wspólnej rundzie: pojazdy przed wyjazdem (przegródki za kaflami) – osobna runda jak dotąd (kolor 4).
        static void RundaPojazdowPrzedWyjazdem()
        {
            int pasy = PASY + ROZPROSZONE;
            if (poczV[pasy] == poczV[PASY]) return;   // nikt nie czeka na wyjazd
            if (ids.Length < poczV[pasy]) ids = new int[poczV[pasy]];
            Array.Copy(idsV, ids, poczV[pasy]);
            Array.Copy(poczV, poczatekPasa, pasy + 1);
            tryb = 0; lodPos = lodPosV; tylkoPrzedWyjazdem = true;
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Fazy(); }
            finally { tylkoPrzedWyjazdem = false; StatFazyPojazdy += System.Diagnostics.Stopwatch.GetTimestamp() - t; }
        }
        private static bool tylkoPrzedWyjazdem;

        // Pojazdy jeszcze nie na drodze (czekają na miejsce do wyjazdu albo na trasę) stoją często setkami w jednym punkcie –
        // np. kolejka 537 aut przy wjeździe do miasta liczyła się na jednym wątku (~30 ms na klatkę). Nie jeżdżą i nie ma ich
        // w siatce, więc liczymy je w osobnej, piątej fazie, rozdzielone po równo na wszystkie wątki. Wyjazd (TrySpawn),
        // trasy i zwolnienie są pod wspólną blokadą – dwa auta nie wyjadą w to samo miejsce.
        const int ROZPROSZONE = 64;
        static int PasPojazdu(Vehicle[] buf, int l, ref int r) =>
            (buf[l].m_flags & Vehicle.Flags.Spawned) == 0 ? PASY + (r++ & (ROZPROSZONE - 1)) : Pas(buf, l);

        // Kafelek 400 × 400 m (48 × 48 na mapie 81 kafli). Numer = ix + iz·48.
        static int Kafel(Vector3 poz)
        {
            int bok = naBok;
            int ix = (int)((poz.x - MIN_X) / szerokosc), iz = (int)((poz.z - MIN_X) / szerokosc);
            if (ix < 0) ix = 0; else if (ix >= bok) ix = bok - 1;
            if (iz < 0) iz = 0; else if (iz >= bok) iz = bok - 1;
            return ix + iz * bok;
        }

        // ---------- etap D: postacie (CitizenInstance) ----------
        internal static volatile bool PostacieWlaczone = true;
        internal static bool PostacieAktywne;
        private static int tryb;                       // 0 = pojazdy, 1 = postacie
        private static CitizenInstance[] postacie;
        internal static long[] Policzone = new long[0];   // postacie policzone równolegle w tej klatce
        [ThreadStatic] internal static bool WKrokuMieszkancow;
        private static bool porcjaRuszyla, porcjaPoStaremu;

        // Przeplot mieszkańców i gospodarstw (cykl 4096 klatek): gra liczy w klatce f numery f*porcja…; po powiększeniu tablic
        // wszyscy siedzą na początku, więc 3/4 cyklu jest ciężkie, a 1/4 pusta (pomiar: 43/33/33/4 ms na krok). Liczymy
        // numery f, f+4096, f+8192… – każdy dalej raz na cykl, równo w każdej klatce. Pętle gry wtedy tylko pomijają kroki.
        internal static bool PrzeplotMieszkancow = true;
        internal static bool PrzeplotMieszkancowGotowy;
        [ThreadStatic] static bool przeplotM, wlasneM;

        internal static volatile bool PomijajPetleGry;
        // A/B 07.12: klatka 7,70 → 7,54 ms, CitizenManager 4,03 → 3,90 ms, bez błędów.
        internal static bool PetlaDozwolona, ProbaPetli = false;
        internal static long StatResztaPostaci;

        // false = pętla gry pominięta: mieszkańców i gospodarstwa policzył przeplot/etap F, postacie – nasze fazy,
        // a postacie spoza faz (np. utworzone w trakcie) liczymy tu, po kolei, jak zrobiłaby to gra.
        internal static bool MieszkancyPrefix(int __0)
        {
            MieszkancyWnetrze(__0);
            if (__0 == 0 || !przeplotM || !PomijajPetleGry || Przejscie) return true;
            porcjaRuszyla = true;
            try { porcjaPoStaremu = !KrokPostaci(); }
            catch (Exception e) { porcjaPoStaremu = true; Debug.LogError("[Watki] Etap D: " + e); }
            if (porcjaPoStaremu) return true;   // gra liczy postacie po staremu (mieszkańców dalej pomija)
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var cm = Singleton<CitizenManager>.instance;
            CitizenInstance[] buf = cm.m_instances.m_buffer;
            int porcja = (int)(cm.m_instances.m_size >> 4);
            int od = (int)(Singleton<SimulationManager>.instance.m_currentFrameIndex & 0xF) * porcja, doo = od + porcja - 1;
            long[] pol = Policzone;
            // Postacie spoza fazy to tylko te utworzone po podziale na kafle (wszystkie wcześniejsze były w fazie).
            // Zamiast przeglądać całą porcję (~4000 postaci, 0,2 ms/kl) – lista nowych z CreateCitizenInstance.
            bool calosc = !ListaNowych || nowychPrzepelnione;
            zbieranieNowych = false;
            int ileNowych = Math.Min(nowychN, nowe.Length);
            for (int x = calosc ? od : 0, koniecX = calosc ? Math.Min(doo, buf.Length - 1) : ileNowych - 1; x <= koniecX; x++)
            {
                int k = calosc ? x : nowe[x];
                if (k < od || k > doo) continue;   // gra liczy w tej klatce tylko swoją porcję
                if ((buf[k].m_flags & CitizenInstance.Flags.Created) == 0) continue;
                if ((k >> 6) < pol.Length && (pol[k >> 6] & (1L << (k & 63))) != 0) continue;   // policzona w fazie
                if (!calosc) pol[k >> 6] |= 1L << (k & 63);   // ta sama postać dwa razy na liście – liczona raz
                CitizenInfo info = buf[k].Info;
                if ((object)info == null) continue;
                StatPozaFazaN++;
                try { info.m_citizenAI.SimulationStep((ushort)k, ref buf[k], lodPos); }
                catch (Exception e) { if (Interlocked.Increment(ref bledyObyw) <= 20) Debug.LogError("[Watki] Postać poza fazą: " + e); }
            }
            nowychN = 0; nowychPrzepelnione = false;
            // Pętla gry na końcu cyklu 4096 klatek przepisuje licznik najstarszego mieszkańca – robimy to samo.
            if ((Singleton<SimulationManager>.instance.m_currentFrameIndex & 0xFFF) == 4095)
            {
                cm.m_finalOldestOriginalResident = cm.m_tempOldestOriginalResident;
                cm.m_tempOldestOriginalResident = 0;
            }
            StatResztaPostaci += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            return false;
        }

        // ---------- odkładanie PathfindFailure pieszych ----------
        // Po PathfindFailure krok pieszego od razu się kończy (gra: HumanAI.SimulationStep, TM:PE: jego prefiks – oba "return").
        // Na wątku roboczym zamiast czekać na blokadę zapisujemy (AI, numer) i liczymy dalej; po fazie wątek symulacji
        // wykonuje listę po kolei – tak jak pod blokadą, tylko bez czekania robotników.
        internal delegate void PorazkaD(HumanAI ai, ushort id, ref CitizenInstance data);
        static PorazkaD porazkaOrg;
        // A/B 07.12 bez TM:PE (31 par): czekanie na blokadę 9,2 → 5,8 ms, ale fazy postaci bez zmian (2,35 ms) –
        // odłożona praca i tak idzie po kolei. Wyłączone do czasu próby z TM:PE (tam PathfindFailure jest dużo cięższe).
        internal static bool OdkladajPorazki = false, ProbaOdkladania = false;
        static readonly object odlLock = new object();
        static HumanAI[] odlAI = new HumanAI[256];
        static ushort[] odlId = new ushort[256];
        static int odlN;
        internal static long StatOdlozone;
        static FieldInfo poleTmpePorazki;
        static Delegate tmpeOrg, tmpeNasz;

        public static void PorazkaHuman(HumanAI ai, ushort id, ref CitizenInstance data)
        {
            if (OdkladajPorazki && NaRobotniku && faza && tryb == 1)
            {
                lock (odlLock)
                {
                    if (odlN == odlId.Length) { Array.Resize(ref odlId, odlN * 2); Array.Resize(ref odlAI, odlN * 2); }
                    odlAI[odlN] = ai; odlId[odlN] = id; odlN++;
                }
                return;
            }
            if (pomiarPorazek) { long t0 = PomiarPorazek.Start(); try { porazkaOrg(ai, id, ref data); } finally { PomiarPorazek.Koniec(t0); } return; }
            porazkaOrg(ai, id, ref data);
        }
        internal static bool pomiarPorazek;

        static void WykonajOdlozone()
        {
            int n = odlN;
            if (n == 0) return;
            odlN = 0;
            StatOdlozone += n;
            CitizenInstance[] buf = Singleton<CitizenManager>.instance.m_instances.m_buffer;
            for (int i = 0; i < n; i++)
            {
                ushort id = odlId[i]; HumanAI ai = odlAI[i]; odlAI[i] = null;
                if ((buf[id].m_flags & CitizenInstance.Flags.Created) == 0) continue;
                try { porazkaOrg(ai, id, ref buf[id]); }
                catch (Exception e) { if (Interlocked.Increment(ref bledyObyw) <= 20) Debug.LogError("[Watki] odłożone PathfindFailure: " + e); }
            }
        }

        // Gra: w HumanAI.SimulationStep wywołanie PathfindFailure → nasza metoda (ten sam stos: AI, numer, ref dane).
        static IEnumerable<CodeInstruction> PorazkaTranspiler(IEnumerable<CodeInstruction> kod)
        {
            var cel = AccessTools.Method(typeof(HumanAI), "PathfindFailure");
            var nasz = AccessTools.Method(typeof(PojazdyRownolegle), nameof(PorazkaHuman));
            foreach (var ins in kod)
            {
                if ((ins.opcode == OpCodes.Callvirt || ins.opcode == OpCodes.Call) && ins.operand as MethodInfo == cel)
                { ins.opcode = OpCodes.Call; ins.operand = nasz; }
                yield return ins;
            }
        }

        static void ZalozOdkladanie(Harmony h)
        {
            try
            {
                var mi = AccessTools.Method(typeof(HumanAI), "PathfindFailure");
                porazkaOrg = (PorazkaD)Delegate.CreateDelegate(typeof(PorazkaD), null, mi);
                var krok = AccessTools.Method(typeof(HumanAI), "SimulationStep", new[] { typeof(ushort), typeof(CitizenInstance).MakeByRefType(), typeof(Vector3) });
                h.Patch(krok, transpiler: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(PorazkaTranspiler)));
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    if (asm.GetName().Name == "TrafficManager")
                    {
                        var t = asm.GetType("TrafficManager.Patch._CitizenAI._HumanAI.SimulationStepPatch");
                        poleTmpePorazki = t == null ? null : t.GetField("PathfindFailure", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                        break;
                    }
                Debug.Log("[Watki] Odkładanie PathfindFailure: założone" + (poleTmpePorazki != null ? " (też ścieżka TM:PE)" : ""));
            }
            catch (Exception e) { porazkaOrg = null; OdkladajPorazki = false; Debug.LogWarning("[Watki] Odkładanie PathfindFailure wyłączone: " + e.Message); }
        }

        // TM:PE trzyma własny wskaźnik na PathfindFailure (ustawiany przy jego łataniu) – podmieniamy go na nasz, gdy trzeba.
        static void PilnujTmpe()
        {
            if (poleTmpePorazki == null || porazkaOrg == null) return;
            try
            {
                var v = poleTmpePorazki.GetValue(null) as Delegate;
                if (v == null || (object)v == tmpeNasz) return;
                tmpeOrg = v;
                tmpeNasz = Delegate.CreateDelegate(poleTmpePorazki.FieldType, AccessTools.Method(typeof(PojazdyRownolegle), nameof(PorazkaHuman)));
                poleTmpePorazki.SetValue(null, tmpeNasz);
            }
            catch (Exception e) { poleTmpePorazki = null; Debug.LogWarning("[Watki] Odkładanie (TM:PE): " + e.Message); }
        }

        static void MieszkancyWnetrze(int __0)
        {
            Priorytet.PrzypnijWatekSymulacji();   // raz na wątek (ThreadStatic)
            tCalyKrok = System.Diagnostics.Stopwatch.GetTimestamp();
            WKrokuMieszkancow = true;
            porcjaRuszyla = false;
            porcjaPoStaremu = false;
            przeplotM = false;
            if (__0 == 0 || !PrzeplotMieszkancow || !PrzeplotMieszkancowGotowy) return;
            var cm = ColossalFramework.Singleton<CitizenManager>.instance;
            int f = (int)(ColossalFramework.Singleton<SimulationManager>.instance.m_currentFrameIndex & 0xFFF);
            wlasneM = true;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                bool rownolegle = false;
                obywRuszyly = false;
                try { rownolegle = KrokObywateli(cm, f); }
                catch (Exception e) { rownolegle = obywRuszyly; if (Interlocked.Increment(ref bledyObyw) <= 20) Debug.LogError("[Watki] Etap F: " + e); }
                if (rownolegle) { przeplotM = true; return; }   // po błędzie w trakcie też nie liczymy porcji drugi raz
                Citizen[] c = cm.m_citizens.m_buffer;
                int nc = (int)Math.Min(cm.m_citizens.m_size, (uint)c.Length);
                for (int i = f; i < nc; i += 4096)
                {
                    if ((c[i].m_flags & Citizen.Flags.Created) == 0) continue;
                    CitizenInfo info = c[i].GetCitizenInfo((uint)i);
                    if ((object)info == null) cm.ReleaseCitizen((uint)i);
                    else info.m_citizenAI.SimulationStep((uint)i, ref c[i]);
                }
                CitizenUnit[] u = cm.m_units.m_buffer;
                int nu = (int)Math.Min(cm.m_units.m_size, (uint)u.Length);
                for (int j = f; j < nu; j += 4096)
                    if ((u[j].m_flags & CitizenUnit.Flags.Created) != 0) u[j].SimulationStep((uint)j);
                przeplotM = true;
                StatObywateleSekw += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            }
            catch (Exception e) { Debug.LogError("[Watki] Przeplot mieszkańców: " + e); PrzeplotMieszkancow = false; }
            finally { wlasneM = false; }
        }

        internal static void MieszkancyPostfix()
        {
            WKrokuMieszkancow = false; przeplotM = false;
            if (tCalyKrok != 0) StatCalyKrok += System.Diagnostics.Stopwatch.GetTimestamp() - tCalyKrok;
            // Co 600 kroków (~10 s przy x1) – niezależnie od etapu C (który loguje resztę statystyk).
            if (++krokiMieszk % 600 != 0) return;
            if (!Scinki.TrybDewelopera) return;   // tylko u dewelopera (liczenie żywych przechodzi po wszystkich mieszkańcach)
            double f = System.Diagnostics.Stopwatch.Frequency / 1000.0, n = 600;
            Debug.Log(string.Format("[Watki] mieszkańcy/klatkę: przeplot sekwencyjnie {0:F2} ms, fazy mieszkańców (etap F) {1:F2} ms, równolegle {2:F0}, po staremu {3:F0}, postacie poza fazą {4:F3} ms",
                StatObywateleSekw / f / n, StatFazyObywatele / f / n, StatObywateleN / n, StatObywateleReszta / n, StatResztaPostaci / f / n));
            Debug.Log(string.Format("[Watki] przygotowanie/klatkę: postacie {0:F3} ms (w tym spis {1:F3}), mieszkańcy {2:F3} ms, postaci poza fazą {3:F1}, cały krok mieszkańców {4:F3} ms",
                StatPrzygPostaci / f / n, StatSpis / f / n, StatPrzygObyw / f / n, StatPozaFazaN / n, StatCalyKrok / f / n));
            StatPrzygPostaci = StatSpis = StatPrzygObyw = StatPozaFazaN = StatCalyKrok = 0;
            StatObywateleSekw = StatFazyObywatele = StatObywateleN = StatObywateleReszta = StatResztaPostaci = 0;
            long zg = Interlocked.Exchange(ref zgony, 0), zs = Interlocked.Exchange(ref zgonyStarosc, 0), zc = Interlocked.Exchange(ref zgonyChorzy, 0), zm = Interlocked.Exchange(ref zgonyMlodzi, 0);
            Debug.Log("[Watki] zgony w okresie: " + zg + " (wiek 240+: " + zs + ", zdrowie < 50: " + zc + ", poniżej 180 lat gry: " + zm + ")");
            // Kontrola starzenia: ile razy na cykl 4096 klatek gra postarzyła żywego mieszkańca (powinno być ≤ 1,0).
            long kw = Interlocked.Exchange(ref krokiWieku, 0);
            var cz = Singleton<CitizenManager>.instance.m_citizens;
            int zyw = 0, nn = (int)Math.Min(cz.m_size, (uint)cz.m_buffer.Length);
            for (int i = 0; i < nn; i++)
                if ((cz.m_buffer[i].m_flags & (Citizen.Flags.Created | Citizen.Flags.Tourist | Citizen.Flags.DummyTraffic)) == Citizen.Flags.Created && !cz.m_buffer[i].Dead) zyw++;
            Debug.Log(string.Format("[Watki] starzenie: postarzeń na mieszkańca na cykl {0:F3} (wywołań {1}, żywych {2}, etap F {3})",
                zyw == 0 ? 0 : kw * 4096.0 / n / zyw, kw, zyw, ObywateleWlaczone ? "wł." : "wył."));
            if (ProbaObywateli && krokiRozgrzewki >= 4096) { ObywateleWlaczone = !ObywateleWlaczone; Debug.Log("[Watki] próba F: następny okres etap F " + (ObywateleWlaczone ? "WŁĄCZONY" : "wyłączony")); }
        }
        // Nowe postacie utworzone w trakcie kroku postaci (od podziału na kafle do końca kroku).
        internal static bool ListaNowych = true;
        static volatile bool zbieranieNowych;
        static bool nowychPrzepelnione;
        static int nowychN;
        static readonly int[] nowe = new int[8192];
        internal static void NowaPostacPostfix(bool __result, ref ushort instance)
        {
            if (!zbieranieNowych || !__result) return;
            int i = Interlocked.Increment(ref nowychN) - 1;
            if (i < nowe.Length) nowe[i] = instance; else nowychPrzepelnione = true;
        }
        static long krokiWieku;
        internal static long StatPrzygPostaci, StatSpis, StatPrzygObyw, StatPozaFazaN, StatCalyKrok;
        [ThreadStatic] static long tCalyKrok;
        internal static void WiekPrefix() { Interlocked.Increment(ref krokiWieku); }
        static long zgony, zgonyStarosc, zgonyChorzy, zgonyMlodzi;
        internal static void ZgonPrefix(ref Citizen data)
        {
            Interlocked.Increment(ref zgony);
            if (data.Age >= 240) Interlocked.Increment(ref zgonyStarosc);
            else if (data.Age < 180) Interlocked.Increment(ref zgonyMlodzi);
            if (data.m_health < 50) Interlocked.Increment(ref zgonyChorzy);
        }
        static long krokiMieszk;

        // Prefiks na krok mieszkańca (CitizenAI.SimulationStep(uint, ref Citizen)) i gospodarstwa (CitizenUnit.SimulationStep):
        // w trakcie przeplotu pętla gry pomija swoje wywołania (już policzone w naszej kolejności).
        static bool KrokMieszkancaPrefix() => !(przeplotM && !wlasneM && !NaRobotniku);

        static void ZastosujPrzeplotMieszkancow(Harmony h)
        {
            var pre = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(KrokMieszkancaPrefix)) { priority = Priority.First };
            int n = 0;
            var refCitizen = typeof(Citizen).MakeByRefType();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] typy;
                try { typy = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { typy = e.Types; } catch { continue; }
                foreach (var t in typy)
                {
                    if (t == null || t.IsGenericTypeDefinition || !typeof(CitizenAI).IsAssignableFrom(t)) continue;
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (m.Name != "SimulationStep" || m.IsAbstract || m.IsGenericMethodDefinition) continue;
                        var p = m.GetParameters();
                        if (p.Length != 2 || p[1].ParameterType != refCitizen) continue;
                        h.Patch(m, prefix: pre); n++;
                    }
                }
            }
            var su = AccessTools.Method(typeof(CitizenUnit), "SimulationStep");
            if (su == null || su.GetParameters().Length != 1) throw new Exception("brak CitizenUnit.SimulationStep");
            h.Patch(su, prefix: pre);
            PrzeplotMieszkancowGotowy = n > 0;
            Debug.Log("[Watki] Przeplot mieszkańców: kroków mieszkańca " + n + " + gospodarstwa" + (PrzeplotMieszkancowGotowy ? " (aktywny)" : " – nieaktywny"));
        }

        // Wywoływane z prefiksu kroku postaci na wątku symulacji. true = policz po staremu, false = pomiń (już policzona).
        internal static bool Postac(int id)
        {
            if (NaRobotniku || !WKrokuMieszkancow) return true;
            if (!porcjaRuszyla)
            {
                porcjaRuszyla = true;
                try { porcjaPoStaremu = !KrokPostaci(); }
                catch (Exception e) { porcjaPoStaremu = true; Debug.LogError("[Watki] Etap D: " + e); }
            }
            if (porcjaPoStaremu) return true;
            var p = Policzone;
            if (id < 0 || (id >> 6) >= p.Length) return true;
            long m = 1L << (id & 63);
            if ((p[id >> 6] & m) == 0) return true;      // nie liczona równolegle (np. utworzona w trakcie) – licz teraz
            p[id >> 6] &= ~m;
            return false;
        }

        private static bool KrokPostaci()
        {
            if (!PostacieWlaczone || !PostacieAktywne || robotnicy == null) return false;
            long tPrzyg = System.Diagnostics.Stopwatch.GetTimestamp();
            nowychN = 0; nowychPrzepelnione = false; zbieranieNowych = true;   // przed podziałem: nowe od tej chwili trafią na listę
            var cm = Singleton<CitizenManager>.instance;
            CitizenInstance[] buf = cm.m_instances.m_buffer;
            int porcja = (int)(cm.m_instances.m_size >> 4);
            var sm = Singleton<SimulationManager>.instance;
            int num7 = (int)(sm.m_currentFrameIndex & 0xF);
            int od = num7 * porcja, doo = (num7 + 1) * porcja - 1;
            if (Policzone.Length != (buf.Length + 63) >> 6) Policzone = new long[(buf.Length + 63) >> 6];
            else Array.Clear(Policzone, od >> 6, ((doo >> 6) - (od >> 6)) + 1);   // znaczniki tylko z bieżącej klatki
            if (ids.Length < porcja) ids = new int[porcja];
            // 07.12: postacie też na kaflach 200 m (jak pojazdy). Przy 400 m faza postaci trwała 0,66 ms mimo 15 wątków – gęsty
            // kafel centrum wyznaczał czas fazy. Pieszy patrzy na sąsiadów na kilka–kilkadziesiąt metrów; wspólne zapisy pod blokadą.
            // Próba A/B (07.12): najcięższy kafel 200 m miał 741 z 1888 postaci fazy – na zmianę kafle 100 m i 200 m.
            if (PiesiMale) { naBok = NA_BOK_PIESI_MALE; szerokosc = SZER_PIESI_MALE; }
            else { naBok = NA_BOK_POJ; szerokosc = SZEROKOSC_POJ; }
            bool rozproszeni = CzekajacyRozproszeni; int rr = 0;
            int baza = naBok * naBok;   // przegródki czekających zaraz za kaflami (przy 100 m też)
            int pasyP = baza + ROZPROSZONE;
            Array.Clear(licznikPasa, 0, pasyP);
            // Jedno liczenie kafla na postać (pozycja + kafel to większość kosztu przygotowania): zapamiętane w pasTmp.
            if (pasTmp.Length < porcja) pasTmp = new int[porcja];
            if (idTmp.Length < porcja) idTmp = new int[porcja];
            int n = 0;
            // Kafel każdej postaci (odczyt pozycji – rozrzucone w pamięci, większość kosztu przygotowania) liczą robotnicy
            // w kawałkach po 256; tu zostaje tylko zebranie listy w tej samej kolejności co wcześniej (wynik identyczny).
            bool rownoleglyPodzial = PodzialRownolegly && porcja >= 1024 && !Przejscie;
            if (rownoleglyPodzial)
            {
                if (kafelTab.Length < porcja) kafelTab = new int[porcja];
                podzOd = od; podzDo = doo; podzBuf = buf; podzRozp = rozproszeni;
                RownolegleDla((porcja + 255) >> 8, PodzialKawalek);
            }
            for (int k = od; k <= doo; k++)
            {
                int p;
                if (rownoleglyPodzial)
                {
                    p = kafelTab[k - od];
                    if (p == -1) continue;
                    if (p == -2) p = baza + (rr++ & (ROZPROSZONE - 1));
                }
                else
                {
                    if ((buf[k].m_flags & CitizenInstance.Flags.Created) == 0) continue;
                    // Czekający na transport (np. tłum na peronie metra – 90% najcięższego kafla) stoją w jednym miejscu, więc
                    // żaden podział mapy ich nie rozdziela. Idą do osobnej, 5. fazy rozłożonej na wszystkie wątki: krok czekającego
                    // zmienia tylko jego dane (+ statystykę NetNode.m_maxWaitTime), siatka postaci i zdarzenia – pod blokadą (IL gry).
                    p = rozproszeni && Rozproszony(buf, k, buf[k].m_flags) ? baza + (rr++ & (ROZPROSZONE - 1)) : PasPostaci(buf, k);
                }
                licznikPasa[p]++; pasTmp[n] = p; idTmp[n] = k; n++;
            }
            if (n < 64) return false;
            // Tłum w jednym kaflu (np. spawn przy połączeniu z zewnątrz: setki pieszych idących do aut) wyznaczał czas całej
            // fazy – jeden wątek liczył kafel, reszta czekała. Kafle ponad PROG_TLUMU postaci idą do faz rozproszonych
            // (jak czekający na transport): siatka postaci pod osobną blokadą, zdarzenia i tworzenie aut pod wspólną.
            if (RozpraszajTlum && rozproszeni)
            {
                int ciezkich = 0;
                for (int p = 0; p < baza; p++) if (licznikPasa[p] > PROG_TLUMU) { ciezki[p] = true; ciezkich++; } else ciezki[p] = false;
                if (ciezkich > 0)
                    for (int i = 0; i < n; i++)
                    {
                        int p = pasTmp[i];
                        if (p < baza && ciezki[p]) { licznikPasa[p]--; int q = baza + (rr++ & (ROZPROSZONE - 1)); licznikPasa[q]++; pasTmp[i] = q; }
                    }
                StatTlum += ciezkich;
            }
            // Wspólna runda: pojazdy tej klatki przygotowane teraz (ta sama siatka kafli 200 m), liczone razem z postaciami.
            laczone = false;
            if (LaczRundy && !PiesiMale && Pojazdy.Wlaczone && Pojazdy.Aktywne)
            {
                wRundziePostaci = true;
                try { laczone = Pojazdy.KrokiPojazdow(Singleton<VehicleManager>.instance, sm, true); }
                finally { wRundziePostaci = false; }
                lacznePasy = laczone ? baza : 0;
                naBok = NA_BOK_POJ; szerokosc = SZEROKOSC_POJ;
            }
            long tSpis = System.Diagnostics.Stopwatch.GetTimestamp();
            if (Scinki.TrybDewelopera && (sm.m_currentFrameIndex & 31) == 0) SpiszNajciezszy(buf, n);
            StatSpis += System.Diagnostics.Stopwatch.GetTimestamp() - tSpis;
            poczatekPasa[0] = 0;
            for (int p = 0; p < pasyP; p++) poczatekPasa[p + 1] = poczatekPasa[p] + licznikPasa[p];
            Array.Clear(licznikPasa, 0, pasyP);
            for (int i = 0; i < n; i++) { int p = pasTmp[i]; ids[poczatekPasa[p] + licznikPasa[p]++] = idTmp[i]; }

            postacie = buf;
            lodPos = sm.m_simulationView.m_position + sm.m_simulationView.m_direction * 200f;
            tryb = 1;
            long tFaz = System.Diagnostics.Stopwatch.GetTimestamp();
            StatPrzygPostaci += tFaz - tPrzyg;
            try
            {
                Fazy();
                if (laczone) { laczone = false; RundaPojazdowPrzedWyjazdem(); }
            }
            finally { laczone = false; tryb = 0; StatFazyPostacie += System.Diagnostics.Stopwatch.GetTimestamp() - tFaz; }
            return true;
        }

        private static int[] pasTmp = new int[0], idTmp = new int[0], pasVTmp = new int[0], idVTmp = new int[0];

        // ---------- podział postaci na kafle na robotnikach ----------
        internal static bool PodzialRownolegly = true;
        static int[] kafelTab = new int[0];   // -1 brak postaci, -2 czekający (rozproszony), inaczej kafel
        static int podzOd, podzDo; static bool podzRozp; static CitizenInstance[] podzBuf;
        static readonly Action<int> PodzialKawalek = k0 =>
        {
            int od = podzOd + (k0 << 8), doo = Math.Min(podzDo, od + 255);
            CitizenInstance[] buf = podzBuf;
            int[] t = kafelTab;
            for (int k = od; k <= doo; k++)
            {
                var fl = buf[k].m_flags;
                t[k - podzOd] = (fl & CitizenInstance.Flags.Created) == 0 ? -1
                    : podzRozp && Rozproszony(buf, k, fl) ? -2 : PasPostaci(buf, k);
            }
        };

        // 08.12: tłum ~480 „pieszych” przy połączeniu z zewnątrz (flagi BorrowCar, OnPath, bez Character) to mieszkańcy
        // SIEDZĄCY JUŻ W AUTACH (albo w autobusie/metrze). Ich pozycja zostaje z miejsca, gdzie wsiedli, więc wszyscy
        // trafiali do jednego kafla 200 m i jednego robotnika – reszta czekała. Dla takiej postaci krok gry nic nie robi
        // (CitizenAI.SimulationStep działa tylko z flagą Character; HumanAI bez WaitingPath sprawdza tylko pojazd), więc
        // może iść do faz rozproszonych jak czekający na transport. Rower zostaje w kaflu (HumanAI liczy wtedy pojazd).
        internal static bool JadacyRozproszeni = true;
        static bool Rozproszony(CitizenInstance[] buf, int k, CitizenInstance.Flags fl)
        {
            if ((fl & CitizenInstance.Flags.WaitingTransport) != 0) return true;
            if (!JadacyRozproszeni) return false;
            if ((fl & (CitizenInstance.Flags.Character | CitizenInstance.Flags.WaitingPath | CitizenInstance.Flags.Blown | CitizenInstance.Flags.Floating)) != 0) return false;
            uint c = buf[k].m_citizen;
            if (c == 0) return false;
            ushort v = Singleton<CitizenManager>.instance.m_citizens.m_buffer[c].m_vehicle;
            if (v == 0) return false;
            var info = Singleton<VehicleManager>.instance.m_vehicles.m_buffer[v].Info;
            return info != null && info.m_vehicleType != VehicleInfo.VehicleType.Bicycle;
        }

        // Prosta praca równoległa na robotnikach (kawałki 0..ile-1), z tym samym otwieraniem/zamykaniem co fazy.
        static Action<int> pracaDla;
        static int dlaIle, dlaNast;
        internal static long StatDla;
        static void RownolegleDla(int ile, Action<int> praca)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int trybByl = tryb;
            pracaDla = praca; dlaIle = ile; dlaNast = 0; pierwszyBlad = null;
            tryb = 4;
            bool byl = NaRobotniku;
            NaRobotniku = true;
            faza = true;
            int budz = Math.Min(Math.Min(robotnicy.Length, Math.Min(LimitRobotnikow, TrasyTmpe.LimitDynamiczny)), ile - 1);
            fazaOtwarta = System.Diagnostics.Stopwatch.GetTimestamp();
            Interlocked.Increment(ref generacja);
            for (int i = 0; i < budz; i++) startR[i].Set();
            try { Pracuj(); }
            finally
            {
                Interlocked.Increment(ref generacja);
                int s = 0;
                while (Thread.VolatileRead(ref aktywni) != 0) { if (++s < 200) Thread.SpinWait(20); else { Thread.Sleep(0); s = 100; } }
                NaRobotniku = byl;
                faza = false;
                tryb = trybByl;
                StatDla += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            }
            if (pierwszyBlad != null) { var e = pierwszyBlad; pierwszyBlad = null; throw new Exception("Watki: błąd podziału na robotniku", e); }
        }

        static void PracujDla()
        {
            int i;
            while ((i = Interlocked.Increment(ref dlaNast) - 1) < dlaIle)
            {
                try { pracaDla(i); }
                catch (Exception e) { if (pierwszyBlad == null) pierwszyBlad = e; }
            }
        }
        private static readonly bool[] ciezki = new bool[PASY_TAB];
        internal static bool RozpraszajTlum = false, ProbaTlumu = false;   // 07.12: rozproszony tłum = 2× dłuższe czekanie na blokadę, wątki kręcą się w miejscu, FPS obrazu spadały do 11–20
        internal static long StatTlum;
        const int PROG_TLUMU = 150;
        internal static bool PiesiMale, ProbaKafliPieszych = false;   // próba 07.12: 100 m prawie bez zysku (tłum w jednym punkcie)
        internal static bool CzekajacyRozproszeni = true, ProbaRozproszenia = false;   // A/B 07.12: fazy postaci 2,5–2,6 → 1,74 ms
        const float SZER_PIESI_MALE = 100f;
        const int NA_BOK_PIESI_MALE = 192;

        // Diagnostyka: jakie postacie siedzą w najcięższym kaflu (flagi bez Created), co 32 klatki.
        private static readonly Dictionary<CitizenInstance.Flags, int> spisFlag = new Dictionary<CitizenInstance.Flags, int>();
        private static Vector3 spisPozycja;
        internal static Vector3 NajciezszyKafel => spisPozycja;
        static void SpiszNajciezszy(CitizenInstance[] buf, int n)
        {
            int maxP = 0, maxN = 0;
            for (int p = 0, pasy = naBok * naBok; p < pasy; p++) if (licznikPasa[p] > maxN) { maxN = licznikPasa[p]; maxP = p; }
            for (int i = 0; i < n; i++)
            {
                if (pasTmp[i] != maxP) continue;
                var f = buf[idTmp[i]].m_flags & ~CitizenInstance.Flags.Created;
                spisFlag.TryGetValue(f, out int c); spisFlag[f] = c + 1;
                spisPozycja = buf[idTmp[i]].GetLastFramePosition();
            }
        }
        static string SpisFlag()
        {
            var l = new List<KeyValuePair<CitizenInstance.Flags, int>>(spisFlag);
            spisFlag.Clear();
            int suma = 0; foreach (var kv in l) suma += kv.Value;
            l.Sort((a, b) => b.Value.CompareTo(a.Value));
            var s = new System.Text.StringBuilder("najcięższy kafel postaci przy " + spisPozycja + ": ");
            for (int i = 0; i < l.Count && i < 6; i++) s.Append(l[i].Key).Append(' ').Append(100 * l[i].Value / Math.Max(1, suma)).Append("%; ");
            return s.ToString();
        }
        static int PasPostaci(CitizenInstance[] buf, int k) => Kafel(buf[k].GetLastFramePosition());

        // Dwie fazy (pasy parzyste, potem nieparzyste) na wszystkich robotnikach + wątku wywołującym.
        static void Fazy()
        {
            pierwszyBlad = null;
            if (tryb == 1) PilnujTmpe();
            bool uzyjDag = KolejkaZaleznosci;
            int kolorow = tryb <= 1 ? 5 : 4;
            // kolor -1 = jedna faza z kolejką zależności zamiast kolorów 0–3; kolor 4 (rozproszeni) zostaje osobno.
            for (int kolor = uzyjDag ? -1 : 0; kolor < kolorow; kolor++)
            {
                if (uzyjDag && kolor >= 0 && kolor < 4) continue;
                if (tylkoPrzedWyjazdem && kolor < 4) continue;   // po wspólnej rundzie: tylko pojazdy przed wyjazdem
                ilePasowFazy = 0;
                int bok = naBok;
                dag = false;
                if (kolor < 0) { ilePasowFazy = PrzygotujDag(bok, tryb == 1 && ScalCzekajacych); dag = ilePasowFazy > 0; }
                else if (kolor == 4)   // pojazdy jeszcze nie na drodze – patrz PasPojazdu
                {
                    if (uzyjDag && tryb == 1 && ScalCzekajacych) continue;   // czekający już policzeni we wspólnej kolejce
                    for (int p = bok * bok; p < bok * bok + ROZPROSZONE; p++) if (poczatekPasa[p + 1] > poczatekPasa[p]) pasyFazy[ilePasowFazy++] = p;
                }
                else for (int p = 0, pasy = bok * bok; p < pasy; p++)
                {
                    int ix = p % bok, iz = p / bok;
                    if (((ix & 1) | ((iz & 1) << 1)) == kolor && poczatekPasa[p + 1] > poczatekPasa[p]) pasyFazy[ilePasowFazy++] = p;
                }
                if (ilePasowFazy == 0) continue;
                // Najcięższe kafle (najwięcej obiektów, np. korek) na początek: robotnicy biorą je pierwsze, a lżejsze
                // rozbierają w międzyczasie – faza nie czeka na ciężki kafel wzięty na końcu. Wynik bez zmian, tylko kolejność.
                int maks = 0;
                for (int i = 0; i < ilePasowFazy; i++)
                {
                    int p = pasyFazy[i], ile = IlePas(p);
                    wagaFazy[i] = -ile;
                    if (ile > maks) maks = ile;
                }
                Array.Sort(wagaFazy, pasyFazy, 0, ilePasowFazy);
                if (tryb == 0) { StatMaxKafel += maks; StatKafliN++; }
                { int tr0 = tryb & 3; statMaksKafla[tr0] += maks; for (int i = 0; i < ilePasowFazy; i++) statObiektyFazy[tr0] -= wagaFazy[i]; }
                nastepnyPas = 0;
                faza = true;
                bool byl = NaRobotniku;
                NaRobotniku = true;
                // Budzimy tylko tylu robotników, ilu ma sens: kafli w fazie minus jeden (resztę bierze ten wątek),
                // i najwyżej jednego na ~24 obiekty – mała faza nie płaci za budzenie 15 wątków.
                int obiektow = 0;
                for (int i = 0; i < ilePasowFazy; i++) obiektow -= wagaFazy[i];
                int budz = Przejscie ? 0 : Math.Min(Math.Min(robotnicy.Length, Math.Min(LimitRobotnikow, TrasyTmpe.LimitDynamiczny)), Math.Min(ilePasowFazy - 1, obiektow / (tryb == 2 ? 6 : 24)));   // budynki są ciężkie
                fazaOtwarta = System.Diagnostics.Stopwatch.GetTimestamp();
                Interlocked.Increment(ref generacja);   // otwarcie fazy (dane fazy już ustawione)
                for (int i = 0; i < budz; i++) startR[i].Set();
                try { Pracuj(); }
                finally
                {
                    Interlocked.Increment(ref generacja);   // zamknięcie: nowi robotnicy już nie wejdą
                    int s = 0;
                    long tCz = System.Diagnostics.Stopwatch.GetTimestamp();
                    while (Thread.VolatileRead(ref aktywni) != 0) { if (++s < 200) Thread.SpinWait(20); else { Thread.Sleep(0); s = 100; } }
                    PracaWatku[NrWatku * 8 + 5] += System.Diagnostics.Stopwatch.GetTimestamp() - tCz;
                    NaRobotniku = byl;
                    faza = false;
                    int tr = tryb & 3;
                    statFazaCzas[tr] += System.Diagnostics.Stopwatch.GetTimestamp() - fazaOtwarta;
                    statFazN[tr]++; statBudzeni[tr] += budz;
                    if (tr == 1) statKolorP[kolor < 0 ? 0 : kolor] += System.Diagnostics.Stopwatch.GetTimestamp() - fazaOtwarta;
                    dag = false;
                }
                if (tryb == 0)
                {
                    diagSumaKafli += diagKafelFazy;
                    if (diagKafelFazy > diagMaxKafel) { diagMaxKafel = diagKafelFazy; diagMaxKafelIle = diagKafelFazyIle; diagMaxKafelNr = diagKafelFazyNr; }
                    diagKafelFazy = 0;
                }
            }
            if (tryb == 1) WykonajOdlozone();
            if (pierwszyBlad != null) throw new Exception("Watki: błąd na wątku roboczym", pierwszyBlad);
        }

        static void PracujPostacie()
        {
            CitizenInstance[] buf = postacie;
            long[] pol = Policzone;
            while (true)
            {
                if (!WezPas(out int p)) return;
                try
                {
                    for (int j = poczatekPasa[p]; j < poczatekPasa[p + 1]; j++)
                    {
                        int id = ids[j];
                        if ((buf[id].m_flags & CitizenInstance.Flags.Created) == 0) continue;
                        CitizenInfo info = buf[id].Info;
                        var flg = buf[id].m_flags;
                        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        try { info.m_citizenAI.SimulationStep((ushort)id, ref buf[id], lodPos); }
                        catch (Exception e) { if (pierwszyBlad == null) pierwszyBlad = e; }
                        int kat = (flg & CitizenInstance.Flags.WaitingTransport) != 0 ? 1
                            : (flg & CitizenInstance.Flags.WaitingPath) != 0 ? 3
                            : (flg & CitizenInstance.Flags.Character) != 0 ? 0
                            : (flg & (CitizenInstance.Flags.Blown | CitizenInstance.Flags.Floating)) == 0 ? 2 : 4;
                        int sl = NrWatku * 8 + kat;
                        DiagKatCzas[sl] += System.Diagnostics.Stopwatch.GetTimestamp() - t0; DiagKatIle[sl]++;
                        long m = 1L << (id & 63), s;
                        do { s = pol[id >> 6]; } while (Interlocked.CompareExchange(ref pol[id >> 6], s | m, s) != s);
                    }
                    // Wspólna runda: zaraz po postaciach kafla – jego pojazdy na drodze.
                    if (laczone && p < lacznePasy && poczV[p + 1] > poczV[p])
                    {
                        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                        KafelPojazdow(bufor, p, idsV, poczV, lodPosV);
                        DiagKatCzas[NrWatku * 8 + 5] += System.Diagnostics.Stopwatch.GetTimestamp() - t1; DiagKatIle[NrWatku * 8 + 5] += poczV[p + 1] - poczV[p];
                    }
                }
                finally { ZakonczPas(p); }
            }
        }

        // Podgląd (Alt+W): czas pracy każdego wątku wg rodzaju fazy [nr*8 + k]: k 0 pojazdy, 1 piesi, 2 budynki,
        // 3 mieszkańcy, 4 czekanie na wspólną blokadę. nr 0 = wątek symulacji, 1.. = robotnicy. Każdy wątek pisze tylko swoje pola.
        internal static readonly long[] PracaWatku = new long[64 * 8];
        internal static readonly int[] RdzenWatku = new int[64];
        [ThreadStatic] internal static int NrWatku;

        static void Pracuj()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int n = NrWatku, tr = tryb == 4 ? 1 : tryb & 3;   // podział postaci na kafle = praca przy pieszych
            RdzenWatku[n] = (int)Podglad.GetCurrentProcessorNumber() + 1;
            try { PracujWlasciwie(); }
            finally
            {
                long d = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                Interlocked.Add(ref StatPraca, d);
                PracaWatku[n * 8 + tr] += d;
            }
        }

        static void PracujWlasciwie()
        {
            if (tryb == 4) { PracujDla(); return; }
            if (tryb == 1) { PracujPostacie(); return; }
            if (tryb == 2) { PracujBudynki(); return; }
            if (tryb == 3) { PracujObywateli(); return; }
            Vehicle[] buf = bufor;
            while (true)
            {
                if (!WezPas(out int p)) return;
                try { KafelPojazdow(buf, p, ids, poczatekPasa, lodPos); } finally { ZakonczPas(p); }
            }
        }

        static void KafelPojazdow(Vehicle[] buf, int p, int[] ids, int[] poczatekPasa, Vector3 lodPos)
        {
            {
                long tk = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int j = poczatekPasa[p]; j < poczatekPasa[p + 1]; j++)
                {
                    int l = ids[j];
                    if ((buf[l].m_flags & Vehicle.Flags.Created) == 0 || buf[l].m_leadingVehicle != 0) continue;
                    VehicleInfo info = buf[l].Info;
                    long tp = System.Diagnostics.Stopwatch.GetTimestamp();
                    try { info.m_vehicleAI.SimulationStep((ushort)l, ref buf[l], lodPos); }
                    catch (Exception e)
                    {
                        if (Pojazdy.Healkit != null) Pojazdy.ZglosZWatku(info.m_vehicleAI, l, e);
                        else if (pierwszyBlad == null) pierwszyBlad = e;
                    }
                    long dp = System.Diagnostics.Stopwatch.GetTimestamp() - tp;
                    if (dp > diagMaxPoj) { diagMaxPoj = dp; diagMaxPojId = l; diagMaxPojAI = info.m_vehicleAI; }
                    int ti = TypPojazdu(info.m_vehicleAI.GetType());
                    if (ti >= 0) { Interlocked.Add(ref czasTypu[ti], dp); Interlocked.Increment(ref ileTypu[ti]); }
                }
                long dk = System.Diagnostics.Stopwatch.GetTimestamp() - tk;
                if (dk > diagKafelFazy) { diagKafelFazy = dk; diagKafelFazyIle = poczatekPasa[p + 1] - poczatekPasa[p]; diagKafelFazyNr = p; }
            }
        }

        // Diagnostyka (wyścigi przy zapisie bez znaczenia – to tylko pomiar): najdłuższy krok pojedynczego pojazdu
        // i najdłuższy kafel w fazie.
        static long diagMaxPoj, diagKafelFazy, diagSumaKafli, diagMaxKafel;
        static int diagMaxPojId, diagKafelFazyIle, diagKafelFazyNr, diagMaxKafelIle, diagMaxKafelNr;
        static VehicleAI diagMaxPojAI;

        // Czas kroku wg rodzaju AI pojazdu (diagnostyka 09.12: wolny start – fazy pojazdów 5 ms/klatkę zamiast 1,3).
        static readonly Type[] typyPoj = new Type[64];
        static readonly long[] czasTypu = new long[64];
        static readonly int[] ileTypu = new int[64];
        static int ileTypow;
        static readonly object typyLock = new object();
        static int TypPojazdu(Type t)
        {
            int n = ileTypow;
            for (int i = 0; i < n; i++) if (typyPoj[i] == t) return i;
            lock (typyLock)
            {
                for (int i = 0; i < ileTypow; i++) if (typyPoj[i] == t) return i;
                if (ileTypow >= typyPoj.Length) return -1;
                typyPoj[ileTypow] = t; return ileTypow++;
            }
        }
        static string TypyPojazdow(double f, double klatek)
        {
            var sb = new System.Text.StringBuilder("[Watki] pojazdy wg rodzaju (suma wątków/klatkę): ");
            var kol = new List<int>(); for (int i = 0; i < ileTypow; i++) kol.Add(i);
            kol.Sort((a, b) => czasTypu[b].CompareTo(czasTypu[a]));
            int k = 0;
            foreach (int i in kol)
            {
                if (k++ >= 12 || ileTypu[i] == 0) break;
                sb.AppendFormat("{0} {1:F2} ms ({2:F0} szt./kl, {3:F1} µs/szt.); ", typyPoj[i].Name, czasTypu[i] / f / klatek, ileTypu[i] / klatek, czasTypu[i] / f * 1000 / ileTypu[i]);
            }
            for (int i = 0; i < ileTypow; i++) { czasTypu[i] = 0; ileTypu[i] = 0; }
            return sb.ToString();
        }

        static void LogujDiagnostyke(double f, double n)
        {
            var v = bufor != null && diagMaxPojId < bufor.Length ? bufor[diagMaxPojId] : default(Vehicle);
            Debug.Log(string.Format("[Watki] diagnostyka pojazdów: najdłuższy kafel w fazie średnio {0:F2} ms/klatkę (suma 4 faz), max {1:F2} ms " +
                "(kafel {2}, {3} pojazdów) | najdłuższy pojedynczy pojazd {4:F2} ms: #{5} {6} flagi {7} poz {8} przyczep {9}",
                diagSumaKafli / f / n, diagMaxKafel / f, diagMaxKafelNr, diagMaxKafelIle, diagMaxPoj / f, diagMaxPojId,
                diagMaxPojAI != null ? diagMaxPojAI.GetType().Name + "/" + diagMaxPojAI.m_info.name : "?", v.m_flags, v.GetLastFramePosition(),
                v.m_trailingVehicle != 0));
            diagMaxPoj = diagSumaKafli = diagMaxKafel = 0;
            try { Debug.Log(TypyPojazdow(f, n)); } catch { }
        }

        static readonly int[] DeBruijn =
        {
            0, 1, 48, 2, 57, 49, 28, 3, 61, 58, 50, 42, 38, 29, 17, 4, 62, 55, 59, 36, 53, 51, 43, 22, 45, 39, 33, 30, 24, 18, 12, 5,
            63, 47, 56, 27, 60, 41, 37, 16, 54, 35, 52, 21, 44, 32, 23, 11, 46, 26, 40, 15, 34, 20, 31, 10, 25, 14, 19, 9, 13, 8, 7, 6
        };
        static int Ntz(long x) => DeBruijn[(int)((ulong)((x & -x) * 0x03F79D71B4CB0A89L) >> 58)];
    }
}


