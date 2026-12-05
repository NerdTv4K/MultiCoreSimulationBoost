using System;
using System.Collections.Generic;
using System.Reflection;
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
        internal static readonly int WatkiAuto = Mathf.Clamp(SystemInfo.processorCount - (SystemInfo.processorCount <= 8 ? 1 : 2) - 2 - Sciezki.Docelowo / 2, 1, 58);
        internal static int Watki = WatkiAuto;
        internal static int WatkiUzytkownika;   // 0 = automatycznie (ustawienia moda)

        internal static readonly object Blokada = new object();
        [ThreadStatic] internal static bool NaRobotniku;
        private static volatile bool faza;       // trwa równoległa faza

        // Podział na kafelki 400 × 400 m, cztery fazy jak szachownica 2×2: w jednej fazie liczą się kafelki
        // o tej samej parzystości (ix, iz), więc jednocześnie liczone obiekty są od siebie ≥ 400 m.
        const float SZEROKOSC = 400f, MIN_X = -9600f;
        const int NA_BOK = 48;
        const int PASY = NA_BOK * NA_BOK;

        // ---------- łatki blokady ----------
        private static readonly string[] ZdarzeniaPojazdu =
        {
            "ArriveAtDestination", "ArriveAtTarget", "ArriveAtSource", "ArriveAtStop", "SetSource", "SetTarget", "StartTransfer",
            "StartPathFind", "PathfindSuccess", "PathfindFailure", "InvalidPath", "ReleaseVehicle", "TrySpawn", "EnterTollRoad",
            "BuildingRelocated", "UpdateBuildingTargetPositions", "ChangeVehicleType", "ParkVehicle", "LoadVehicle", "UnloadPassengers",
            "LoadPassengers", "RemoveTarget", "RemoveSource", "RemoveOffers", "RemoveLine", "SetTransportLine", "Spawn", "Unspawn",
            "FindParkingSpace", "ArrangeVehicle", "ShouldReturnToSource", "CheckBuilding", "TransferCargo", "CheckPassengers",
            "UnloadCargo", "LoadCargo", "ArriveAtFirstStop", "NextStop", "LeaveStop", "CanLeave", "BeginStop", "CountPassengers",
        };

        private static readonly string[][] MetodyManagerow =
        {
            new[] { "VehicleManager", "CreateVehicle", "ReleaseVehicle", "CreateParkedVehicle", "ReleaseParkedVehicle",
                    "UpdateVehicle", "UpdateParkedVehicle", "ReleaseVehicleImplementation" },
            // ReleasePath / ReleaseFirstUnit / AddPathReference gra chroni własną blokadą (m_bufferLock) – bez naszej.
            new[] { "PathManager", "CreatePath" },
            new[] { "TransferManager", "AddIncomingOffer", "AddOutgoingOffer", "RemoveIncomingOffer", "RemoveOutgoingOffer" },
            new[] { "CitizenManager", "CreateCitizenInstance", "ReleaseCitizenInstance", "CreateCitizen", "ReleaseCitizen", "CreateUnits",
                    "ReleaseUnits" },
            new[] { "InstanceManager", "ChangeInstance", "SetGroup", "ReleaseInstance", "SetName" },
            new[] { "StatisticsManager", "Acquire" },
            new[] { "DistrictManager", "AddAreaRevenue" },
            new[] { "BuildingManager", "UpdateBuilding", "UpdateBuildingRenderer", "ReleaseBuilding" },
            new[] { "NetManager", "UpdateSegment", "UpdateNode", "UpdateSegmentRenderer" },
        };

        private static readonly HashSet<MethodBase> zablokowane = new HashSet<MethodBase>();

        internal static void Zastosuj(Harmony h)
        {
            var pre = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BlokadaPrefix)) { priority = Priority.First };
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
                            if (t == typeof(CarAI) && m.Name == "TrySpawn" && sprawdzMiejsce != null) ZalatajSzybkie(h, m, nameof(TrySpawnPrefix), fin);
                            else Zalataj(h, m, pre, fin);
                        }
                }
            }
            Debug.Log("[Watki] Etap C: metod pod blokadą: " + zablokowane.Count);

            // ---------- etap D: postacie ----------
            h.Patch(AccessTools.Method(typeof(CitizenManager), "SimulationStepImpl"),
                prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(MieszkancyPrefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(MieszkancyPostfix)) { priority = Priority.Last });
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
                        Zalataj(h, m, pre, fin);
                    }
                }
            }
            Debug.Log("[Watki] Etap D: kroków postaci " + kroki + ", metod postaci pod blokadą: " + (zablokowane.Count - przed));

            try { ZastosujPrzeplotMieszkancow(h); }
            catch (Exception e) { PrzeplotMieszkancowGotowy = false; Debug.LogError("[Watki] Przeplot mieszkańców – błąd łatek: " + e); }

            try { ZastosujBudynki(h, pre, fin); }
            catch (Exception e) { BudynkiAktywne = false; budynkiZepsute = true; Debug.LogError("[Watki] Etap E (budynki) – błąd łatek: " + e); }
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

        static bool ArrivePrefix(ref CitizenInstance __1, ref bool __result, out bool __state, MethodBase __originalMethod)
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
                            Interlocked.Increment(ref StatSzybkie);
                            __result = false;
                            return false;
                        }
                    }
                }
            }
            BlokadaPrefix(out __state, __originalMethod);
            return true;
        }

        static bool TrySpawnPrefix(ref Vehicle __1, ref bool __result, out bool __state, MethodBase __originalMethod)
        {
            __state = false;
            if (NaRobotniku && faza)
            {
                if ((__1.m_flags & Vehicle.Flags.Spawned) != 0) { __result = true; return false; }
                if (sprawdzMiejsce != null && sprawdzMiejsce(__1.m_segment))
                {
                    __1.m_flags |= Vehicle.Flags.WaitingSpace;
                    Interlocked.Increment(ref StatSzybkie);
                    __result = false;
                    return false;
                }
            }
            BlokadaPrefix(out __state, __originalMethod);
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

        static void BlokadaPrefix(out bool __state, MethodBase __originalMethod)
        {
            if (NaRobotniku && faza)
            {
                Interlocked.Increment(ref StatBlokady);
                if (!Monitor.TryEnter(Blokada))
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    Monitor.Enter(Blokada);
                    Interlocked.Add(ref StatCzekanie, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                    Interlocked.Increment(ref StatKonflikty);
                }
                if (Diagnostyka) Policz(__originalMethod);
                __state = true;
            }
            else __state = false;
        }

        // Diagnostyka (tymczasowo): które metody najczęściej wchodzą pod blokadę. Liczone już pod blokadą.
        internal static bool Diagnostyka = false;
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
            if (++StatKroki % 600 != 0) return;
            double f = System.Diagnostics.Stopwatch.Frequency / 1000.0, n = 600;
            Debug.Log(string.Format("[Watki] statystyki/klatkę: fazy pojazdów {0:F2} ms, fazy postaci {1:F2} ms, praca robotników (suma) {2:F2} ms, " +
                "czekanie na blokadę (suma) {3:F2} ms, wejść pod blokadę {4:F0}, konfliktów {5:F0}, szybkich ścieżek {6:F0}",
                StatFazyPojazdy / f / n, StatFazyPostacie / f / n, StatPraca / f / n, StatCzekanie / f / n, StatBlokady / n, StatKonflikty / n, StatSzybkie / n));
            StatSzybkie = 0;
            Debug.Log(string.Format("[Watki] najcięższy kafel w fazie pojazdów: średnio {0:F0} pojazdów", StatMaxKafel / (double)Math.Max(1, StatKafliN)));
            StatMaxKafel = StatKafliN = 0;
            Debug.Log(string.Format("[Watki] krok pojazdów/klatkę: całość {0:F2} ms, ExtraSimulationStep {1:F2} ms, czekanie na mapy wpływów {2:F2} ms, " +
                "czekanie na blokady-liście (suma) {3:F2} ms, fazy budynków {4:F2} ms",
                StatKrokPoj / f / n, StatExtra / f / n, StatCzekMapy / f / n, StatCzekanieLisci / f / n, StatFazyBudynki / f / n));
            StatCzekanieLisci = 0; StatFazyBudynki = 0;
            StatFazyPojazdy = StatFazyPostacie = StatPraca = StatCzekanie = StatBlokady = StatKonflikty = 0;
            StatKrokPoj = StatExtra = StatCzekMapy = 0;
            if (Diagnostyka) lock (Blokada) LogujMetody();
        }

        static Exception BlokadaFinalizer(Exception __exception, bool __state)
        {
            if (__state) Monitor.Exit(Blokada);
            return __exception;
        }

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
            // Liczbę wątków ustalamy przy pierwszym wczytaniu miasta (robotnicy powstają raz na uruchomienie gry).
            if (robotnicy == null) Watki = WatkiUzytkownika > 0 ? Mathf.Clamp(WatkiUzytkownika, 1, Math.Min(58, SystemInfo.processorCount)) : WatkiAuto;
            if (Watki < 2)
            {
                Debug.Log("[Watki] Etapy C, D, E wyłączone – za mało rdzeni procesora (" + SystemInfo.processorCount + " wątków); działają pętle pojazdów i mapy wpływów.");
                return;
            }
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
                            if (lista != null) foreach (var p in lista) if (!zgodni.Contains(p.owner)) obcy.Add(p.owner + " (" + t.Name + "." + m.Name + ")");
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
                        foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                            if (lista != null) foreach (var p in lista)
                            {
                                if (zgodni.Contains(p.owner) || zapytanie) continue;   // zapytania (Get/Is/Can) nie zapisują wspólnych danych
                                // Sprawdzone ręcznie: Realistic Walking Speed w kroku ruchu zmienia tylko wyliczenie prędkości roweru.
                                if (p.owner == "egi.citiesskylinesmods.realisticwalkingspeed" && m.Name == "SimulationStep") continue;
                                obcyD.Add(p.owner + " (" + t.Name + "." + m.Name + ")");
                            }
                    }
                }
            }
            SprawdzBudynki(zgodni);
            if (obcyD.Count > 0)
                Debug.LogWarning("[Watki] Etap D wyłączony – inne mody zmieniają ruch postaci: " + string.Join(", ", new List<string>(obcyD).GetRange(0, Math.Min(5, obcyD.Count)).ToArray()));
            else PostacieAktywne = true;

            if (obcy.Count > 0)
            {
                Powod = "inne mody zmieniają zachowanie pojazdów: " + string.Join(", ", new List<string>(obcy).GetRange(0, Math.Min(5, obcy.Count)).ToArray());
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
                robotnicy[i] = new Thread(() => Robotnik(nr)) { IsBackground = true, Name = "Watki: pojazdy " + (nr + 2), Priority = System.Threading.ThreadPriority.AboveNormal };
                robotnicy[i].Start();
            }
        }

        static void Robotnik(int nr)
        {
            NaRobotniku = true;
            WatkiRobotnikow[nr + 1] = Podglad.GetCurrentThreadId();
            while (true)
            {
                startR[nr].WaitOne();
                try { Pracuj(); }
                finally { koniecR[nr].Set(); }
            }
        }

        // ---------- dane jednej fazy ----------
        private static int[] ids = new int[0];
        private static readonly int[] poczatekPasa = new int[PASY + 1];
        private static readonly int[] licznikPasa = new int[PASY];
        private static int[] pasyFazy = new int[PASY];
        private static readonly int[] wagaFazy = new int[PASY];
        internal static long StatMaxKafel, StatKafliN;
        private static int ilePasowFazy, nastepnyPas;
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
            Array.Clear(licznikPasa, 0, PASY);
            int n = 0;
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
                    licznikPasa[Pas(buf, l)]++;
                    n++;
                }
            }
            if (n < 64) return false;   // za mało pracy – nie opłaca się
            poczatekPasa[0] = 0;
            for (int p = 0; p < PASY; p++) poczatekPasa[p + 1] = poczatekPasa[p] + licznikPasa[p];
            Array.Clear(licznikPasa, 0, PASY);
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
                    int p = Pas(buf, l);
                    ids[poczatekPasa[p] + licznikPasa[p]++] = l;
                }
            }

            LogujStatystyki();
            long tFaz = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Fazy(); }
            finally { StatFazyPojazdy += System.Diagnostics.Stopwatch.GetTimestamp() - tFaz; }
            return true;
        }

        static int Pas(Vehicle[] buf, int l) => Kafel(buf[l].GetLastFramePosition());

        // Kafelek 400 × 400 m (48 × 48 na mapie 81 kafli). Numer = ix + iz·48.
        static int Kafel(Vector3 poz)
        {
            int ix = (int)((poz.x - MIN_X) / SZEROKOSC), iz = (int)((poz.z - MIN_X) / SZEROKOSC);
            if (ix < 0) ix = 0; else if (ix >= NA_BOK) ix = NA_BOK - 1;
            if (iz < 0) iz = 0; else if (iz >= NA_BOK) iz = NA_BOK - 1;
            return ix + iz * NA_BOK;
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

        internal static void MieszkancyPrefix(int __0)
        {
            WKrokuMieszkancow = true;
            porcjaRuszyla = false;
            porcjaPoStaremu = false;
            przeplotM = false;
            if (__0 == 0 || !PrzeplotMieszkancow || !PrzeplotMieszkancowGotowy) return;
            var cm = ColossalFramework.Singleton<CitizenManager>.instance;
            int f = (int)(ColossalFramework.Singleton<SimulationManager>.instance.m_currentFrameIndex & 0xFFF);
            wlasneM = true;
            try
            {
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
            }
            catch (Exception e) { Debug.LogError("[Watki] Przeplot mieszkańców: " + e); PrzeplotMieszkancow = false; }
            finally { wlasneM = false; }
        }

        internal static void MieszkancyPostfix() { WKrokuMieszkancow = false; przeplotM = false; }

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
            var cm = Singleton<CitizenManager>.instance;
            CitizenInstance[] buf = cm.m_instances.m_buffer;
            int porcja = (int)(cm.m_instances.m_size >> 4);
            var sm = Singleton<SimulationManager>.instance;
            int num7 = (int)(sm.m_currentFrameIndex & 0xF);
            int od = num7 * porcja, doo = (num7 + 1) * porcja - 1;
            if (Policzone.Length != (buf.Length + 63) >> 6) Policzone = new long[(buf.Length + 63) >> 6];
            else Array.Clear(Policzone, od >> 6, ((doo >> 6) - (od >> 6)) + 1);   // znaczniki tylko z bieżącej klatki
            if (ids.Length < porcja) ids = new int[porcja];

            Array.Clear(licznikPasa, 0, PASY);
            int n = 0;
            for (int k = od; k <= doo; k++)
                if ((buf[k].m_flags & CitizenInstance.Flags.Created) != 0) { licznikPasa[PasPostaci(buf, k)]++; n++; }
            if (n < 64) return false;
            poczatekPasa[0] = 0;
            for (int p = 0; p < PASY; p++) poczatekPasa[p + 1] = poczatekPasa[p] + licznikPasa[p];
            Array.Clear(licznikPasa, 0, PASY);
            for (int k = od; k <= doo; k++)
                if ((buf[k].m_flags & CitizenInstance.Flags.Created) != 0) { int p = PasPostaci(buf, k); ids[poczatekPasa[p] + licznikPasa[p]++] = k; }

            postacie = buf;
            lodPos = sm.m_simulationView.m_position + sm.m_simulationView.m_direction * 200f;
            tryb = 1;
            long tFaz = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Fazy(); }
            finally { tryb = 0; StatFazyPostacie += System.Diagnostics.Stopwatch.GetTimestamp() - tFaz; }
            return true;
        }

        static int PasPostaci(CitizenInstance[] buf, int k) => Kafel(buf[k].GetLastFramePosition());

        // Dwie fazy (pasy parzyste, potem nieparzyste) na wszystkich robotnikach + wątku wywołującym.
        static void Fazy()
        {
            pierwszyBlad = null;
            for (int kolor = 0; kolor < 4; kolor++)
            {
                ilePasowFazy = 0;
                for (int p = 0; p < PASY; p++)
                {
                    int ix = p % NA_BOK, iz = p / NA_BOK;
                    if (((ix & 1) | ((iz & 1) << 1)) == kolor && poczatekPasa[p + 1] > poczatekPasa[p]) pasyFazy[ilePasowFazy++] = p;
                }
                if (ilePasowFazy == 0) continue;
                // Najcięższe kafle (najwięcej obiektów, np. korek) na początek: robotnicy biorą je pierwsze, a lżejsze
                // rozbierają w międzyczasie – faza nie czeka na ciężki kafel wzięty na końcu. Wynik bez zmian, tylko kolejność.
                int maks = 0;
                for (int i = 0; i < ilePasowFazy; i++)
                {
                    int p = pasyFazy[i], ile = poczatekPasa[p + 1] - poczatekPasa[p];
                    wagaFazy[i] = -ile;
                    if (ile > maks) maks = ile;
                }
                Array.Sort(wagaFazy, pasyFazy, 0, ilePasowFazy);
                if (tryb == 0) { StatMaxKafel += maks; StatKafliN++; }
                nastepnyPas = 0;
                faza = true;
                bool byl = NaRobotniku;
                NaRobotniku = true;
                for (int i = 0; i < robotnicy.Length; i++) { koniecR[i].Reset(); startR[i].Set(); }
                try { Pracuj(); }
                finally
                {
                    for (int i = 0; i < robotnicy.Length; i++) koniecR[i].WaitOne();
                    NaRobotniku = byl;
                    faza = false;
                }
            }
            if (pierwszyBlad != null) throw new Exception("Watki: błąd na wątku roboczym", pierwszyBlad);
        }

        static void PracujPostacie()
        {
            CitizenInstance[] buf = postacie;
            long[] pol = Policzone;
            while (true)
            {
                int k = Interlocked.Increment(ref nastepnyPas) - 1;
                if (k >= ilePasowFazy) return;
                int p = pasyFazy[k];
                for (int j = poczatekPasa[p]; j < poczatekPasa[p + 1]; j++)
                {
                    int id = ids[j];
                    if ((buf[id].m_flags & CitizenInstance.Flags.Created) == 0) continue;
                    CitizenInfo info = buf[id].Info;
                    try { info.m_citizenAI.SimulationStep((ushort)id, ref buf[id], lodPos); }
                    catch (Exception e) { if (pierwszyBlad == null) pierwszyBlad = e; }
                    long m = 1L << (id & 63), s;
                    do { s = pol[id >> 6]; } while (Interlocked.CompareExchange(ref pol[id >> 6], s | m, s) != s);
                }
            }
        }

        static void Pracuj()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { PracujWlasciwie(); }
            finally { Interlocked.Add(ref StatPraca, System.Diagnostics.Stopwatch.GetTimestamp() - t0); }
        }

        static void PracujWlasciwie()
        {
            if (tryb == 1) { PracujPostacie(); return; }
            if (tryb == 2) { PracujBudynki(); return; }
            Vehicle[] buf = bufor;
            while (true)
            {
                int k = Interlocked.Increment(ref nastepnyPas) - 1;
                if (k >= ilePasowFazy) return;
                int p = pasyFazy[k];
                for (int j = poczatekPasa[p]; j < poczatekPasa[p + 1]; j++)
                {
                    int l = ids[j];
                    if ((buf[l].m_flags & Vehicle.Flags.Created) == 0 || buf[l].m_leadingVehicle != 0) continue;
                    VehicleInfo info = buf[l].Info;
                    try { info.m_vehicleAI.SimulationStep((ushort)l, ref buf[l], lodPos); }
                    catch (Exception e)
                    {
                        if (Pojazdy.Healkit != null) Pojazdy.ZglosZWatku(info.m_vehicleAI, l, e);
                        else if (pierwszyBlad == null) pierwszyBlad = e;
                    }
                }
            }
        }

        static readonly int[] DeBruijn =
        {
            0, 1, 48, 2, 57, 49, 28, 3, 61, 58, 50, 42, 38, 29, 17, 4, 62, 55, 59, 36, 53, 51, 43, 22, 45, 39, 33, 30, 24, 18, 12, 5,
            63, 47, 56, 27, 60, 41, 37, 16, 54, 35, 52, 21, 44, 32, 23, 11, 46, 26, 40, 15, 34, 20, 31, 10, 25, 14, 19, 9, 13, 8, 7, 6
        };
        static int Ntz(long x) => DeBruijn[(int)((ulong)((x & -x) * 0x03F79D71B4CB0A89L) >> 58)];
    }
}


