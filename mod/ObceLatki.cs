using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Zgodność z popularnymi modami: łatki innych modów, których kod przeczytaliśmy (zdekompilowany DLL z Workshopu).
    // Bez tej listy każda obca łatka na kroku budynku / postaci wyłącza cały etap albo zamyka całą metodę gry pod blokadą.
    //  • Wolna – łatka tylko czyta albo zmienia dane liczonego obiektu (ten sam rodzaj zapisów, co kod gry w tej metodzie);
    //  • PodBlokada – sam dopisek moda (postfiks) idzie pod wspólną blokadę; metoda gry dalej liczy się równolegle.
    // Klucz: właściciel łatki | pełna nazwa klasy łatki . nazwa metody łatki. Nowa wersja moda z inną łatką = brak na liście
    // = jak dotąd (bezpiecznie: etap wyłączony albo metoda pod blokadą).
    internal static partial class PojazdyRownolegle
    {
        // CalaLatka: sama metoda łatki (prefiks/postfiks) dostaje naszą blokadę, metoda gry liczy się równolegle.
        enum TrybObcej { Wolna, PodBlokada, CalaLatka }

        const string RealTime = "com.cities_skylines.dymanoid.realtime";
        const string RtBud = "RealTime.GameConnection.Patches.BuildingAIPatch+";
        const string RtMiesz = "RealTime.GameConnection.Patches.ResidentAIPatch+";
        // Real Time 2.8 (t1a2l, Workshop 3059406297) – inny identyfikator Harmony i inne klasy łatek niż wersja dymanoida.
        const string RealTime2 = "RealTime";
        const string Rt2 = "RealTime.Patches.";
        const string Rt2Bud = "RealTime.Patches.BuildingAIPatches.";
        static bool JestRealTime(string owner) => owner == RealTime || owner == RealTime2;

        static readonly Dictionary<string, TrybObcej> SprawdzoneObce = new Dictionary<string, TrybObcej>
        {
            // Real Time 2.8: ~150 łatek, wiele z nich zapisuje do wspólnych słowników RT (BuildingWorkTimeManager, FireBurnTimeManager,
            // EventManager…, zwykłe Dictionary). Bezpiecznie: każda łatka-prefiks/postfiks cała pod naszą blokadą (CalaLatka),
            // metoda gry równolegle. Transpilery wstawiają tylko wywołania pomocników (IsBuildingWorking…) – te pod blokadą
            // (PomocnicyPodBlokada), bo przy pierwszym użyciu dopisują wpis do słownika godzin pracy budynku.
            [RealTime2 + "|*"] = TrybObcej.CalaLatka,
            [RealTime2 + "|" + Rt2Bud + "CommercialBuildingAIPatch.TranspileSimulationStepActive"] = TrybObcej.Wolna,
            [RealTime2 + "|" + Rt2Bud + "IndustrialBuildingAIPatch.TranspileSimulationStepActive"] = TrybObcej.Wolna,
            [RealTime2 + "|" + Rt2Bud + "IndustrialExtractorAIPatch.TranspileSimulationStepActive"] = TrybObcej.Wolna,
            [RealTime2 + "|" + Rt2Bud + "OfficeBuildingAIPatch.TranspileSimulationStepActive"] = TrybObcej.Wolna,
            [RealTime2 + "|" + Rt2Bud + "PlayerBuildingAIPatch.TranspileSimulationStepActive"] = TrybObcej.Wolna,
            // Prefiksy tylko CZYTAJĄ (stan śmieci/poczty/przestępczości tego i głównego budynku do __state) – bez blokady.
            // Postfiksy piszą do budynku głównego parku/kampusu/lotniska i do wspólnego HashSet PendingCrimeDispatch – zostają CalaLatka.
            [RealTime2 + "|" + Rt2 + "HandleCrimePatch.Prefix"] = TrybObcej.Wolna,
            [RealTime2 + "|" + Rt2 + "HandleCommonConsumptionPatch.Prefix"] = TrybObcej.Wolna,
            [RealTime2 + "|" + Rt2 + "CommonBuildingAIHandleCommonConsumptionPatch.Prefix"] = TrybObcej.Wolna,
            // CalculateUnspawnPosition: przy złej pogodzie liczy wyjście metodą gry (tylko odczyt), pisze wyłącznie parametry wyjściowe.
            [RealTime2 + "|" + Rt2Bud + "BuildingAIPatch.CalculateUnspawnPosition"] = TrybObcej.Wolna,
            // UpdateAge: prefiks czyta tylko przełączniki RT (ApplyCitizenPatch, CanCitizensGrowUp). Pomiar 09.12: 343 wejść/klatkę.
            [RealTime2 + "|" + Rt2 + "ResidentAIPatch.UpdateAgePrefix"] = TrybObcej.Wolna,
            // UpdateHealth: transpiler zmienia tylko stałą (1000 → 10000).
            [RealTime2 + "|" + Rt2 + "ResidentAIPatch.TranspileUpdateHealth"] = TrybObcej.Wolna,
            // Krok postaci: jak w starej wersji – postfiks czekającego na transport pod blokadą (z warunkiem na flagi).
            [RealTime2 + "|" + Rt2 + "ResidentAIPatch.SimulationStepPostfix"] = TrybObcej.PodBlokada,

            // Real Time: prefiksy zapamiętują licznik problemu i zmniejszają m_customBuffer2 TEGO budynku;
            // postfiksy przy zmianie licznika wołają RealTimeAI.ProcessBuildingProblems/ProcessWorkerProblems (wspólne dane RT) → pod blokadą.
            [RealTime + "|" + RtBud + "CommercialBuildingAI_SimulationStepActive.Prefix"] = TrybObcej.Wolna,
            [RealTime + "|" + RtBud + "CommercialBuildingAI_SimulationStepActive.Postfix"] = TrybObcej.PodBlokada,
            [RealTime + "|" + RtBud + "MarketAI_SimulationStep.Prefix"] = TrybObcej.Wolna,
            [RealTime + "|" + RtBud + "MarketAI_SimulationStep.Postfix"] = TrybObcej.PodBlokada,
            [RealTime + "|" + RtBud + "PrivateBuildingAI_HandleWorkers.Prefix"] = TrybObcej.Wolna,
            [RealTime + "|" + RtBud + "PrivateBuildingAI_HandleWorkers.Postfix"] = TrybObcej.PodBlokada,
            // ProduceGoods: czyta tablicę świateł RT i gasi flagę TEGO budynku; TrySpawnBoat: tylko czyta flagę budynku.
            [RealTime + "|" + RtBud + "PlayerBuildingAI_ProduceGoods.Postfix"] = TrybObcej.Wolna,
            [RealTime + "|" + RtBud + "FishingHarborAI_TrySpawnBoat.Prefix"] = TrybObcej.Wolna,
            // CalculateUnspawnPosition: przy złej pogodzie przenosi wyjście na drzwi – czyta pogodę i prefab, liczy pozycję
            // metodą gry (CalculateSpawnPosition, tylko odczyt) i zapisuje wyłącznie parametry wyjściowe. Pomiar 09.12: 78 wejść/klatkę.
            [RealTime + "|" + RtBud + "BuildingAI_CalculateUnspawnPosition.Postfix"] = TrybObcej.Wolna,
            // Krok postaci: postfiks czeka na transport → RT może zawrócić mieszkańca do domu (StopMoving, StartMoving) → pod blokadą.
            [RealTime + "|" + RtMiesz + "ResidentAI_SimulationStep.Postfix"] = TrybObcej.PodBlokada,
            // UpdateAge: prefiks tylko czyta przełącznik RT („czy mieszkańcy dziś się starzeją”).
            [RealTime + "|" + RtMiesz + "ResidentAI_UpdateAge.Prefix"] = TrybObcej.Wolna,

            // Realistic Population 2: transpilery wstawiają czyste wyliczenia (limit towarów sklepu z ustawień, wzór przestępczości
            // z danych TEGO budynku) – bez zapisów.
            ["algernon-A.csl.realpop2|RealPop2.CommercialSimStepPatch.Transpiler"] = TrybObcej.Wolna,
            ["algernon-A.csl.realpop2|RealPop2.HandleCrimeTranspiler.Transpiler"] = TrybObcej.Wolna,

            // Advanced Building Level Control: zeruje licznik problemu / ustawia i zdejmuje flagę TEGO budynku.
            ["com.github.algernon-A.csl.ablc|ABLC.SimulationStepActivePatch.Postfix"] = TrybObcej.Wolna,
            ["com.github.algernon-A.csl.ablc|ABLC.StartUpgradingPatch.Prefix"] = TrybObcej.Wolna,
            ["com.github.algernon-A.csl.ablc|ABLC.StartUpgradingPatch.Postfix"] = TrybObcej.Wolna,

            // Lifecycle Rebalance Revisited (09.12): UpdateWorkplace – ta sama logika co w grze (zapis tylko do TEGO mieszkańca,
            // oferta pracy przez TransferManager – ta jest pod blokadą); CanMakeBabies, FindVisitPlace – tylko odczyt;
            // UpdateHealth – transpiler podmienia losowanie „zostaw ciało” na wywołanie KeepCorpse (losowanie, bez zapisów).
            // UpdateAge zostaje pod blokadą: woła kopie kodu gry (Die/FinishSchoolOrWork) bez naszych osłon zapisów.
            [Lcr + "|LifecycleRebalance.ResidentAIPatches.UpdateWorkplace"] = TrybObcej.Wolna,
            [Lcr + "|LifecycleRebalance.ResidentAIPatches.CanMakeBabies"] = TrybObcej.Wolna,
            [Lcr + "|LifecycleRebalance.RealTimePatch.Prefix"] = TrybObcej.Wolna,
            [Lcr + "|LifecycleRebalance.UpdateHealthTranspiler.Transpiler"] = TrybObcej.Wolna,

            // Ploppable RICO (09.12): transpilery kroku budynku wstawiają tylko odczyt statycznych przełączników albo wywołanie
            // CheckSpecial (flaga TEGO budynku + licznik gry m_currentBuildIndex++ – sam CheckSpecial dostaje naszą blokadę).
            ["*|PloppableRICO.PrivateBuildingAIPatches.Transpiler"] = TrybObcej.Wolna,
            ["*|PloppableRICO.SpecializationPatches.CommercialBuildingAITranspiler"] = TrybObcej.Wolna,
            ["*|PloppableRICO.SpecializationPatches.ResidentialBuildingAITranspiler"] = TrybObcej.Wolna,
            ["*|PloppableRICO.SpecializationPatches.OfficeBuildingAITranspiler"] = TrybObcej.Wolna,
            ["*|PloppableRICO.SpecializationPatches.IndustrialBuildingAITranspiler"] = TrybObcej.Wolna,
            ["*|PloppableRICO.SpecializationPatches.IndustrialExtractorAITranspiler"] = TrybObcej.Wolna,

            // Transfer Manager CE (09.12): dopiski do kroków budynków (chorzy, zmarli, ponowne zamówienia towarów) używają
            // wspólnych list TMCE → sam dopisek pod blokadą, krok gry równolegle. HandleWorkPlaces – ta sama logika co w grze
            // (oferty przez TransferManager pod blokadą). Pozostałe łatki TMCE – jak dotąd (cała metoda pod blokadą).
            [Tmce + "|TransferManagerCore.PrivateBuildingAISimulationStepPatch.SimulationStepPostFix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.CommercialBuildingAISimulationStepActive.SimulationStepActivePostfix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.CommonBuildingAIHandleSickPatch.SimulationStepActivePostfix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.PlayerBuildingAISimulationStepActivePatch.PostFix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.AuxiliaryBuildingAIProduceGoods.PostFix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.EmployOvereducatedWorkersPatch.HandleWorkPlaces"] = TrybObcej.Wolna,
            // TMCE – pojazdy: dopiski po kroku (oferty transportu, zmiana celu, zniknięcie ładunku przy krawędzi mapy) – pod blokadą,
            // krok pojazdu równolegle. CanSpawnAt – tylko odczyt. Taksówki: transpiler woła AddTaxiOffers (ten – pod blokadą).
            [Tmce + "|TransferManagerCore.AutofillCargoAIPatch.SimulationStep"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.CargoTruckAIPatch.SimulationStep"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.CargoDespawnPatches.SimulationStep"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.CargoPlaneDespawnPatches.SimulationStep"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.CargoShipDespawnPatches.SimulationStep"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.CargoTrainDespawnPatches.SimulationStep"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.FireVehicleAIPatch.FireTruckAISimulationStepPostfix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.FireVehicleAIPatch.FireCopterAISimulationStepPostfix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.FireVehicleAIPatch.FireTruckAIExtinguishFire"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.GarbageTruckAIPatch.SimulationStepPostfix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.PoliceVehicleAIPatch.PoliceCarAIPostfix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.PoliceVehicleAIPatch.PoliceCopterAIPostfix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.PostVanAIPatch.PostVanAIPostfix"] = TrybObcej.PodBlokada,
            [Tmce + "|TransferManagerCore.AircraftSpawnPatches.AircraftAICanSpawnAtPrefix"] = TrybObcej.Wolna,
            [Tmce + "|TransferManagerCore.ShipSpawnPatches.ShipAICanSpawnAtPrefix"] = TrybObcej.Wolna,
            [Tmce + "|TransferManagerCore.TaxiAIPatch.TaxiAISimulationStepTranspiler"] = TrybObcej.Wolna,
            // TMCE – metody wołane przy KAŻDYM budynku/mieszkańcu (największy zysk):
            // przestępczość: prefiksy zapisują liczbę mieszkańców do słownika TMCE z własną blokadą (lock) → bezpieczne;
            [Tmce + "|TransferManagerCore.CrimeCitizenCountPatches.*"] = TrybObcej.Wolna,
            // transpiler przestępczości → pomocnik AddCrimeOffer pod blokadą (PomocnicyPodBlokada);
            [Tmce + "|TransferManagerCore.CommonBuildingAIHandleCrime.HandleCrimeTranspiler"] = TrybObcej.Wolna,
            // chorzy: prefiks liczy jak gra, zapisuje tylko TEN budynek (licznik i ikonki problemów);
            [Tmce + "|TransferManagerCore.CommonBuildingAIHandleSickPatch.HandleSick"] = TrybObcej.Wolna,
            // poczta: limit z ustawień (odczyt) i losowanie;
            [Tmce + "|TransferManagerCore.MaxMailTranspiler.*"] = TrybObcej.Wolna,
            [Tmce + "|TransferManagerCore.MaxMailPatch.HandleCommonConsumption"] = TrybObcej.Wolna,
            // fabryki: transpiler kroku → oferty przez pomocników pod blokadą;
            [Tmce + "|TransferManagerCore.IndustrialBuildingAIGoodsPatch.SimulationStepActiveTranspiler"] = TrybObcej.Wolna,
            // mieszkańcy: UpdateWorkplace – tylko odczyt TEGO mieszkańca; UpdateHealth – losowa choroba TEGO mieszkańca.
            [Tmce + "|TransferManagerCore.ResidentAIUpdateWorkplace.UpdateWorkplacePrefix"] = TrybObcej.Wolna,
            [Tmce + "|TransferManagerCore.ResidentAIUpdateHealth.UpdateHealth"] = TrybObcej.Wolna,
            // szukanie pracy dla nadmiernie wykształconych: ta sama logika co w grze (oferta przez TransferManager – pod blokadą).
            [Tmce + "|TransferManagerCore.EmployOvereducatedWorkersPatch.UpdateWorkplace"] = TrybObcej.Wolna,

            // NASZE mody (17.12): nie były wpisane, więc Full Load Logistics wyłączał cały ruch równoległy pojazdów (5 łatek na
            // samolotach, statkach i pociągach), a Steady Taxes zamykał krok fabryk pod wspólną blokadą.
            // Pojazdy: łatki używają list moda, zwalniają pojazd i zlecają trasę → każda w całości pod blokadą, krok gry równolegle.
            [Transport + "|Transport.Korek.PrzedKrokiem"] = TrybObcej.CalaLatka,
            [Transport + "|Transport.Korek.PoKroku"] = TrybObcej.CalaLatka,
            [Transport + "|Transport.Korek.PoPozycji"] = TrybObcej.CalaLatka,
            [Transport + "|Transport.Samoloty.Przed"] = TrybObcej.CalaLatka,
            [Transport + "|Transport.Samoloty.Po"] = TrybObcej.CalaLatka,
            // Wielkość partii: tylko odczyt ustawień.
            [Transport + "|Transport.Wieksze.PoPartii"] = TrybObcej.Wolna,
            // Steady Taxes: numer dzielnicy budynku do zmiennej własnej wątku (ThreadStatic), potem zerowanie – bez wspólnych zapisów.
            ["pl.nerdtv.stalepodatki|StalePodatki.Dzielnice.PrzemyslPrefix"] = TrybObcej.Wolna,
            ["pl.nerdtv.stalepodatki|StalePodatki.Dzielnice.PrzemyslPostfix"] = TrybObcej.Wolna,
        };

        const string Lcr = "com.github.algernon-A.csl.lifecyclerebalancerevisited";
        const string Tmce = "Sleepy.TransferManagerCE";
        const string Transport = "pl.nerdtv.transport";

        // Metody pomocnicze innych modów, wstawione transpilerem w kod gry, które same zmieniają wspólne dane – zakładamy na nie
        // naszą blokadę (cała metoda), gdy pozwalamy na łatkę „Wolna”. Klucz: klasa.metoda łatki → typ i metoda pomocnicza.
        static readonly Dictionary<string, string[]> PomocnicyPodBlokada = new Dictionary<string, string[]>
        {
            ["PloppableRICO.SpecializationPatches"] = new[] { "PloppableRICO.SpecializationPatches", "CheckSpecial" },
            ["TransferManagerCore.TaxiAIPatch"] = new[] { "TransferManagerCore.TaxiAIPatch", "AddTaxiOffers" },
            // TMCE przestępczość: transpiler pomija kod gry ofert policji i na końcu woła AddCrimeOffer (czyta pojazdy-gości budynku,
            // mieszkańców, składa ofertę) – AddCrimeOffer pod blokadą.
            ["TransferManagerCore.CommonBuildingAIHandleCrime"] = new[] { "TransferManagerCore.CommonBuildingAIHandleCrime", "AddCrimeOffer" },
            // TMCE fabryki: transpiler podmienia oferty towarów na własne (czytają pojazdy budynku, Rerequest) – obie pod blokadą.
            ["TransferManagerCore.IndustrialBuildingAIGoodsPatch"] = new[] { "TransferManagerCore.IndustrialBuildingAIGoodsPatch", "AddIncomingOffer", "AddOutgoingOffer" },
            // Real Time 2.8: transpilery kroku budynku wstawiają IsBuildingWorking (może dopisać godziny pracy do słownika RT).
            [Rt2Bud + "CommercialBuildingAIPatch"] = new[] { "RealTime.CustomAI.RealTimeBuildingAI", "IsBuildingWorking" },
            [Rt2Bud + "IndustrialBuildingAIPatch"] = new[] { "RealTime.CustomAI.RealTimeBuildingAI", "IsBuildingWorking" },
            [Rt2Bud + "IndustrialExtractorAIPatch"] = new[] { "RealTime.CustomAI.RealTimeBuildingAI", "IsBuildingWorking" },
            [Rt2Bud + "OfficeBuildingAIPatch"] = new[] { "RealTime.CustomAI.RealTimeBuildingAI", "IsBuildingWorking" },
            [Rt2Bud + "PlayerBuildingAIPatch"] = new[] { Rt2Bud + "PlayerBuildingAIPatch", "IsBuildingWorkingSafe", "IsSchoolBuildingSafe" },
            // RT z deklaracją MultiCoreSafe: zakupy mieszkańca dopisują towar do jednostki sklepu (wspólna z kodem gry).
            ["RealTime.GameConnection.CitizenManagerConnection"] = new[] { "RealTime.GameConnection.CitizenManagerConnection", "ModifyUnitGoods" },
        };
        static readonly HashSet<string> pomocnicyZablokowani = new HashSet<string>();

        static bool ZablokujPomocnika(Type klasaLatki)
        {
            if (!PomocnicyPodBlokada.TryGetValue(klasaLatki.FullName, out var cel)) return true;
            for (int i = 1; i < cel.Length; i++)
            {
                if (pomocnicyZablokowani.Contains(cel[0] + "." + cel[i])) continue;
                try
                {
                    var t = klasaLatki.Assembly.GetType(cel[0], false);
                    var m = t == null ? null : AccessTools.Method(t, cel[i]);
                    if (m == null || harmonyObce == null) return false;
                    harmonyObce.Patch(m, prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BlokadaPrefix)) { priority = Priority.First },
                        finalizer: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BlokadaFinalizer)));
                    pomocnicyZablokowani.Add(cel[0] + "." + cel[i]);
                    Debug.Log("[Watki] Zgodność: " + cel[0] + "." + cel[i] + " pod blokadą (zmienia wspólne dane gry).");
                }
                catch (Exception e) { Debug.LogWarning("[Watki] Zgodność: blokada " + cel[i] + ": " + e.Message); return false; }
            }
            return true;
        }

        static readonly HashSet<MethodBase> obceZablokowane = new HashSet<MethodBase>();
        static readonly HashSet<MethodBase> latkiZablokowane = new HashSet<MethodBase>();
        static int latkiZablokowaneLog;
        static bool rt2Pomocnicy;
        static bool JestRt2Lokalizacja(Patch p) => p.owner == RealTime2 && p.PatchMethod != null &&
            p.PatchMethod.Name == "UpdateLocationPrefix" && p.PatchMethod.DeclaringType?.FullName == Rt2 + "ResidentAIPatch";

        // Cała metoda łatki innego moda pod naszą blokadą (poza fazą równoległą BlokadaPrefix nic nie robi).
        static bool ZablokujLatke(MethodInfo pm, string owner)
        {
            if (latkiZablokowane.Contains(pm)) return true;
            if (harmonyObce == null) return false;
            // Real Time 2.8: pomocnicy wstawiani transpilerami w krok budynku – pod blokadą zawsze (niezależnie od tego,
            // czy sprawdzanie natrafi na sam transpiler).
            if (owner == RealTime2 && !rt2Pomocnicy)
            {
                rt2Pomocnicy = true;
                foreach (var k in PomocnicyPodBlokada.Keys)
                    if (k.StartsWith(Rt2Bud)) { var t = pm.DeclaringType.Assembly.GetType(k, false); if (t != null) ZablokujPomocnika(t); }
            }
            try
            {
                harmonyObce.Patch(pm, prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BlokadaPrefix)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BlokadaFinalizer)));
                latkiZablokowane.Add(pm);
                if (latkiZablokowaneLog++ < 200) Debug.Log("[Watki] Zgodność: łatka " + owner + " " + pm.DeclaringType.Name + "." + pm.Name + " cała pod blokadą, metoda gry równolegle.");
                return true;
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Zgodność: blokada łatki " + owner + " " + pm.Name + ": " + e.Message); return false; }
        }

        // true = łatka sprawdzona, nie wyłącza etapu (PodBlokada: na metodzie gry zakładamy naszą blokadę wokół postfiksów).
        static int rtBezpieczny;   // 0 – nie sprawdzono, 1 – tak, 2 – nie
        internal static bool RtBezpieczny()
        {
            if (rtBezpieczny == 0)
            {
                rtBezpieczny = 2;
                try
                {
                    foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        var t = a.GetType("RealTime.Core.RealTimeMod", false);
                        var f = t?.GetField("MultiCoreSafe", BindingFlags.Public | BindingFlags.Static);
                        if (f != null && f.FieldType == typeof(bool) && (bool)f.GetValue(null)) { rtBezpieczny = 1; Debug.Log("[Watki] Zgodność: Real Time deklaruje MultiCoreSafe – jego łatki liczone równolegle."); break; }
                    }
                }
                catch (Exception e) { Debug.LogWarning("[Watki] Zgodność: MultiCoreSafe: " + e.Message); }
            }
            return rtBezpieczny == 1;
        }

        static bool RtMimoToWgTabeli(string klasa, string nazwa) =>
            nazwa == Rt2 + "ResidentAIPatch.SimulationStepPostfix";   // krok postaci: zostaje warunkowa blokada (ObcaBlokadaPostaci)

        // Keep the host's postfix-only lock specific to the reviewed sites.
        // A new callback, a different overload or an ordering constraint must
        // still go through the ordinary building compatibility fallback.
        static bool GuardBuildingPostfix(MethodBase target, Patch patch, Patches info)
        {
            if (patch.owner != "Sleepy.CallAgain" || target.IsStatic) return false;
            try
            {
                var fn = patch.PatchMethod;
                if (fn == null || !fn.IsStatic || fn.ReturnType != typeof(void) ||
                    fn.Module.ModuleVersionId != new Guid("a740f0cd-ad8e-4138-99e5-89bd18fbc29e")) return false;

                bool common = target.DeclaringType == typeof(CommonBuildingAI) && target.Name == "SimulationStep" &&
                    fn.DeclaringType?.FullName == "CallAgain.Patch.CommonBuildingAISimulationStepPatch" &&
                    fn.Name == "SimulationStepPostFix";
                bool residential = target.DeclaringType == typeof(ResidentialBuildingAI) && target.Name == "SimulationStepActive" &&
                    fn.DeclaringType?.FullName == "CallAgain.Patch.ResidentialBuildingAISimulationStepPatch" &&
                    fn.Name == "SimulationStepActive";
                if (!common && !residential) return false;

                var args = target.GetParameters();
                if (args.Length != 3 ||
                    (args[0].ParameterType != typeof(ushort) && args[0].ParameterType != typeof(uint)) ||
                    args[1].ParameterType != typeof(Building).MakeByRefType() ||
                    args[2].ParameterType != typeof(Building.Frame).MakeByRefType()) return false;
                return CanWrapSinglePostfix(args, patch, info);
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Call Again: " + e.Message); return false; }
        }

        // ObcaBlokada enters at Priority.First + 100 and exits in a finalizer.
        // Require one unmodified callback with the original argument layout.
        static bool CanWrapSinglePostfix(ParameterInfo[] args, Patch patch, Patches info)
        {
            if (info.Postfixes.Count != 1 || info.Postfixes[0] != patch || info.Finalizers.Count != 0 ||
                patch.priority >= Priority.First + 100 || patch.before?.Length > 0 || patch.after?.Length > 0) return false;
            var post = patch.PatchMethod.GetParameters();
            if (post.Length != args.Length) return false;
            for (int i = 0; i < args.Length; i++)
                if (post[i].ParameterType != args[i].ParameterType) return false;
            var other = Harmony.GetPatchInfo(patch.PatchMethod);
            return other == null || other.Owners.Count == 0;
        }

        static bool ObcaSprawdzona(MethodBase m, Patch p, Patches info)
        {
            var pm = p.PatchMethod;
            if (pm == null || pm.DeclaringType == null) return false;
            // RT 2.8 UpdateLocation: nie „cała łatka pod blokadą”, tylko blokada warunkowa w etapie F (TylkoRtLokalizacja).
            if (JestRt2Lokalizacja(p)) return false;
            string nazwa = pm.DeclaringType.FullName + "." + pm.Name;
            // RT z deklaracją MultiCoreSafe (słowniki/listy zsynchronizowane): łatki RT równolegle, bez blokady i bez pomocników –
            // poza tymi, które piszą do CUDZYCH obiektów (budynek główny parku, pojazdy) – te dalej wg tabeli niżej.
            if (p.owner == RealTime2 && RtBezpieczny() && !RtMimoToWgTabeli(pm.DeclaringType.FullName, nazwa)) return true;
            if (!SprawdzoneObce.TryGetValue(p.owner + "|" + nazwa, out var tryb) && !SprawdzoneObce.TryGetValue("*|" + nazwa, out tryb) &&
                !SprawdzoneObce.TryGetValue(p.owner + "|" + pm.DeclaringType.FullName + ".*", out tryb) &&
                !SprawdzoneObce.TryGetValue(p.owner + "|*", out tryb))
            {
                if (!GuardBuildingPostfix(m, p, info)) return false;
                tryb = TrybObcej.PodBlokada;
            }
            if (tryb == TrybObcej.Wolna) return ZablokujPomocnika(pm.DeclaringType);
            if (tryb == TrybObcej.CalaLatka)
                return (info.Transpilers == null || !info.Transpilers.Contains(p)) && ZablokujLatke(pm, p.owner);
            // Blokada otacza postfiksy: nasz postfiks z najwyższym priorytetem wchodzi pod blokadę, nasz finalizer ją zwalnia.
            // Łatka-prefiks albo transpiler „PodBlokada” – nie umiemy otoczyć samej łatki, więc jak dotąd.
            if (info.Postfixes == null || !info.Postfixes.Contains(p)) return false;
            if (obceZablokowane.Contains(m)) return true;
            if (harmonyObce == null) return false;
            try
            {
                // Krok postaci z ramką (ushort, ref CitizenInstance, ref Frame, bool) – wersja z warunkiem na flagi (patrz niżej).
                var par = m.GetParameters();
                bool postac = m.Name == "SimulationStep" && par.Length == 4 && par[1].Name == "citizenData" &&
                    par[1].ParameterType == typeof(CitizenInstance).MakeByRefType() && JestRealTime(p.owner);
                var klasa = postac ? typeof(ObcaBlokadaPostaci) : typeof(ObcaBlokada);
                harmonyObce.Patch(m,
                    prefix: new HarmonyMethod(klasa, "Prefix"),
                    postfix: new HarmonyMethod(klasa, "Postfix") { priority = Priority.First + 100 },
                    finalizer: new HarmonyMethod(klasa, "Finalizer"));
                obceZablokowane.Add(m);
                Debug.Log("[Watki] Zgodność: dopisek " + p.owner + " w " + m.DeclaringType.Name + "." + m.Name + " pod blokadą, metoda gry równolegle.");
                return true;
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Zgodność: blokada łatki " + p.owner + " (" + m.Name + "): " + e.Message); return false; }
        }

        static Harmony harmonyObce;

        // Realistic Population 2: wyliczenia Calculate… (domy, miejsca pracy, produkcja, odwiedzający) czytają pamięć podręczną
        // RealPop (zwykły Dictionary, przy pierwszym użyciu prefabu dopisuje wpis) – nie wolno jej czytać w trakcie dopisywania.
        // Pomiar 09.12 (1,43 mln): ~700 wejść/klatkę pod WSPÓLNĄ blokadą → kolejki do niej. Teraz osobna, własna blokada RealPop:
        // RealPop czeka tylko na RealPop. Wewnątrz nie ma wywołań metod pod wspólną blokadą (tylko obliczenia), więc kolejność
        // blokad zawsze: wspólna → RealPop, nigdy odwrotnie.
        const string RealPop = "algernon-A.csl.realpop2";
        static readonly object BlokadaRealPop = new object();

        // true = metoda dostała własną blokadę RealPop (zamiast wspólnej).
        static bool BlokadaWlasnaRealPop(MethodInfo m)
        {
            if (!m.Name.StartsWith("Calculate") || harmonyObce == null) return false;
            Patches info;
            try { info = Harmony.GetPatchInfo(m); } catch { return false; }
            if (info == null) return false;
            bool jest = false;
            foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                if (lista != null) foreach (var p in lista)
                {
                    if (p.owner == RealPop) { jest = true; continue; }
                    if (p.owner == harmonyObce.Id) continue;
                    return false;   // ktoś jeszcze łata – zostaje wspólna blokada
                }
            if (!jest) return false;
            try
            {
                harmonyObce.Patch(m,
                    prefix: new HarmonyMethod(typeof(BlokadaRP), nameof(BlokadaRP.Prefix)) { priority = Priority.First + 100 },
                    finalizer: new HarmonyMethod(typeof(BlokadaRP), nameof(BlokadaRP.Finalizer)));
                return true;
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Blokada RealPop " + m.DeclaringType.Name + "." + m.Name + ": " + e.Message); return false; }
        }

        // ── Real Time: ruch mieszkańca (ResidentAI.UpdateLocation zastąpiony harmonogramem RT) ──
        // Pomiar 09.12: ~3500 wywołań/klatkę pod wspólną blokadą, 1,37 ms/klatkę – główny hamulec z RT.
        // Kod RT (RealTimeResidentAI.UpdateLocation) dla zdecydowanej większości mieszkańców tylko ustala stan
        // (zapis do WŁASNEGO wpisu harmonogramu residentSchedules[id]) i kończy, bo „to jeszcze nie pora”
        // (TimeInfo.Now < ScheduledStateTime). Wtedy nie dotyka niczego wspólnego. Blokada tylko, gdy RT może coś zrobić:
        // martwy/chory/aresztowany, w drodze (Moving), bez budynku, ewakuacja, pusty/zwalniany, albo nadeszła pora.
        static Func<uint, DateTime> rtTerminMieszkanca;
        // Real Time 2.8: bez blokady tylko mieszkaniec W DOMU, którego pora jeszcze nie nadeszła – wtedy RealTimeResidentAI.UpdateLocation
        // ustawia stan AtHome we własnym wpisie harmonogramu i wychodzi (gałąź „w budynku” woła IsBuildingWorking, które potrafi
        // dopisać do słownika godzin pracy – ci idą pod wspólną blokadę). Reszta: WSPÓLNA blokada (2.8 czyta wiele słowników RT,
        // które łatki budynków zmieniają pod wspólną blokadą – osobna blokada RT nie wystarczy).
        static bool rt2Lokalizacja;

        internal static bool PrzygotujRtLokalizacje()
        {
            rtTerminMieszkanca = null;
            try
            {
                Type patch = null;
                rt2Lokalizacja = false;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { patch = a.GetType("RealTime.GameConnection.Patches.ResidentAIPatch", false); } catch { }
                    if (patch != null) break;
                    try { patch = a.GetType(Rt2 + "ResidentAIPatch", false); } catch { }
                    if (patch != null) { rt2Lokalizacja = true; break; }
                }
                var ai = patch?.GetProperty(rt2Lokalizacja ? "RealTimeResidentAI" : "RealTimeAI", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null);
                if (ai == null) return false;
                FieldInfo pole = null;
                for (var t = ai.GetType(); t != null && pole == null; t = t.BaseType)
                    pole = t.GetField("residentSchedules", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var tablica = pole?.GetValue(ai) as Array;
                if (tablica == null || tablica.Length < CitizenManager.MAX_CITIZEN_COUNT) return false;
                var termin = tablica.GetType().GetElementType().GetProperty("ScheduledStateTime");
                if (termin == null || termin.PropertyType != typeof(DateTime)) return false;
                var id = System.Linq.Expressions.Expression.Parameter(typeof(uint), "id");
                var el = System.Linq.Expressions.Expression.ArrayIndex(System.Linq.Expressions.Expression.Constant(tablica),
                    System.Linq.Expressions.Expression.Convert(id, typeof(int)));
                rtTerminMieszkanca = System.Linq.Expressions.Expression.Lambda<Func<uint, DateTime>>(
                    System.Linq.Expressions.Expression.Property(el, termin), id).Compile();
                return true;
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Real Time UpdateLocation – nie udało się odczytać harmonogramu: " + e.Message); return false; }
        }

        // true = RT na pewno tylko ustali stan i wyjdzie (bez blokady).
        static bool RtSpokojny(uint id, ref Citizen c)
        {
            var f = c.m_flags;
            if ((f & Citizen.Flags.Created) == 0) return false;
            if ((f & Citizen.Flags.DummyTraffic) != 0) return (f & (Citizen.Flags.Dead | Citizen.Flags.Sick | Citizen.Flags.Arrested | Citizen.Flags.Collapsed | Citizen.Flags.MovingIn)) == 0;
            if ((f & (Citizen.Flags.Dead | Citizen.Flags.Sick | Citizen.Flags.Arrested | Citizen.Flags.Collapsed | Citizen.Flags.MovingIn)) != 0) return false;
            if (c.CurrentLocation == Citizen.Location.Moving) return false;
            if (rt2Lokalizacja && c.CurrentLocation != Citizen.Location.Home) return false;
            ushort b = c.GetBuildingByLocation();
            if (b == 0) return false;
            if (((uint)ColossalFramework.Singleton<BuildingManager>.instance.m_buildings.m_buffer[b].m_flags & 32768u) != 0) return false;   // ten sam bit co w RT
            return ColossalFramework.Singleton<SimulationManager>.instance.m_currentGameTime < rtTerminMieszkanca(id);
        }

        // Gdy RT naprawdę działa (wysyła w drogę, zmienia plan): w fazie mieszkańców zamiast WSPÓLNEJ blokady – osobna blokada RT.
        // Dlaczego wolno: RT zmienia dane gry tylko przez metody gry (StartMoving, SetTarget, SetVisitplace, ModifyMaterialBuffer,
        // ReleaseCitizen, ReleasePath…), które same są pod wspólną blokadą; bezpośrednio pisze tylko do „swojego” mieszkańca,
        // jego instancji i liczników (bajt kłopotów dojazdu, liczba gości wydarzenia) – te chroni blokada RT (wszystkie wywołania
        // UpdateLocation w fazie idą przez nią). Kolejność blokad zawsze RT → wspólna: w fazie mieszkańców UpdateLocation nie jest
        // wołany spod wspólnej blokady (krok mieszkańca liczy się bez niej). Poza fazą mieszkańców – wspólna blokada jak dotąd.
        static readonly object BlokadaRT = new object();
        [ThreadStatic] static int rtGleb;

        internal static void BlokadaRtLokalizacjaPrefix(uint citizenID, ref Citizen data, out bool __state)
        {
            if (tryb == 3 && NaRobotniku && faza && rtTerminMieszkanca != null)
            {
                __state = false;
                if (RtSpokojny(citizenID, ref data)) { if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatRtBezBlokady); return; }
                if (rt2Lokalizacja) { if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatRtWlasna); BlokadaPrefix(out __state); return; }
                if (!Monitor.TryEnter(BlokadaRT))
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    Monitor.Enter(BlokadaRT);
                    Interlocked.Add(ref StatRtCzekanie, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                }
                rtGleb++;
                if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatRtWlasna);
                return;
            }
            BlokadaPrefix(out __state);
        }
        internal static long StatRtBezBlokady, StatRtWlasna, StatRtCzekanie;

        // Zwolnienie blokady RT – osobna klasa (własny __state): zapamiętuje głębokość przed wejściem.
        static class RtLokalizacjaKoniec
        {
            internal static void Prefix(out int __state) { __state = rtGleb; }
            internal static Exception Finalizer(Exception __exception, int __state)
            {
                if (rtGleb > __state) { rtGleb--; Monitor.Exit(BlokadaRT); }
                return __exception;
            }
        }

        internal static void ZalatajKoniecRt(MethodBase m)
        {
            harmonyObce.Patch(m,
                prefix: new HarmonyMethod(typeof(RtLokalizacjaKoniec), "Prefix") { priority = Priority.First + 200 },
                finalizer: new HarmonyMethod(typeof(RtLokalizacjaKoniec), "Finalizer"));
        }

        // Jedyna obca łatka to prefiks RT (zastępuje metodę) – wtedy wolno użyć blokady warunkowej.
        internal static bool TylkoRtLokalizacja(MethodBase m, HashSet<string> zgodni)
        {
            if (m.DeclaringType != typeof(ResidentAI) || m.Name != "UpdateLocation") return false;
            Patches info;
            try { info = Harmony.GetPatchInfo(m); } catch { return false; }
            if (info == null) return false;
            bool rt = false;
            foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                if (lista != null) foreach (var p in lista)
                {
                    if (zgodni.Contains(p.owner)) continue;
                    if (p.owner == RealTime && p.PatchMethod.DeclaringType.FullName == RtMiesz + "ResidentAI_UpdateLocation" && p.PatchMethod.Name == "Prefix") { rt = true; continue; }
                    if (JestRt2Lokalizacja(p)) { rt = true; continue; }
                    return false;
                }
            return rt && PrzygotujRtLokalizacje();
        }

        // ---------- Lifecycle Rebalance: starzenie (ResidentAI.UpdateAge) ----------
        // Prefiks LCR zastępuje UpdateAge. Coś robi (szkoła/praca, śmierć, statystyki, zwalnianie mieszkańców – wspólne dane)
        // TYLKO gdy citizenID % DataStore.LifeSpanMultiplier == Threading.Counter; pozostali od razu wychodzą (domyślnie 2 z 3).
        // Counter zmienia się w OnBeforeSimulationFrame (wątek symulacji, przed klatką) – w trakcie fazy F jest stały.
        // Blokada tylko dla „starzejących się” w tej klatce; reszta bez blokady. Poza fazą F – wspólna blokada jak dotąd.
        static Func<int> lcrMnoznik, lcrLicznik;
        internal static long StatLcrBezBlokady;

        internal static void BlokadaLcrStarzeniePrefix(uint citizenID, out bool __state)
        {
            if (tryb == 3 && NaRobotniku && faza && lcrMnoznik != null)
            {
                int mn = lcrMnoznik();
                if (mn > 0 && citizenID % (uint)mn != (uint)lcrLicznik()) { __state = false; if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatLcrBezBlokady); return; }
            }
            BlokadaPrefix(out __state);
        }

        internal static bool TylkoLcrStarzenie(MethodBase m, HashSet<string> zgodni)
        {
            if (m.DeclaringType != typeof(ResidentAI) || m.Name != "UpdateAge") return false;
            Patches info;
            try { info = Harmony.GetPatchInfo(m); } catch { return false; }
            if (info == null) return false;
            bool lcr = false;
            Assembly asm = null;
            foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                if (lista != null) foreach (var p in lista)
                {
                    if (zgodni.Contains(p.owner)) continue;
                    if (p.owner == Lcr && p.PatchMethod.DeclaringType.FullName == "LifecycleRebalance.ResidentAIPatches" && p.PatchMethod.Name == "UpdateAge" && info.Prefixes.Contains(p))
                    { lcr = true; asm = p.PatchMethod.DeclaringType.Assembly; continue; }
                    return false;
                }
            if (!lcr) return false;
            try
            {
                var ds = asm.GetType("LifecycleRebalance.DataStore", false);
                var th = asm.GetType("LifecycleRebalance.Threading", false);
                var fMn = ds?.GetField("LifeSpanMultiplier", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var pLi = th?.GetProperty("Counter", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (fMn == null || fMn.FieldType != typeof(int) || pLi == null || pLi.PropertyType != typeof(int) || pLi.GetGetMethod(true) == null) return false;
                lcrMnoznik = System.Linq.Expressions.Expression.Lambda<Func<int>>(System.Linq.Expressions.Expression.Field(null, fMn)).Compile();
                lcrLicznik = System.Linq.Expressions.Expression.Lambda<Func<int>>(System.Linq.Expressions.Expression.Property(null, pLi)).Compile();
                return true;
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Etap F: LCR UpdateAge – odczyt licznika: " + e.Message); lcrMnoznik = lcrLicznik = null; return false; }
        }

        static class BlokadaRP
        {
            internal static void Prefix(out bool __state)
            {
                __state = false;
                if (!(NaRobotniku && faza)) return;
                Monitor.Enter(BlokadaRealPop);
                __state = true;
            }

            internal static Exception Finalizer(Exception __exception, bool __state)
            {
                if (__state) Monitor.Exit(BlokadaRealPop);
                return __exception;
            }
        }

        // Osobna klasa: Harmony dzieli __state między łatkami z tej samej klasy – nie może się mieszać z BlokadaPrefix/BlokadaFinalizer.
        static class ObcaBlokada
        {
            internal static void Prefix(out bool __state) { __state = false; }

            internal static void Postfix(ref bool __state)
            {
                if (!(NaRobotniku && faza)) return;
                Wejdz();
                __state = true;
            }

            internal static void Wejdz()
            {
                if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatBlokady);
                if (Monitor.TryEnter(Blokada)) return;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Monitor.Enter(Blokada);
                Interlocked.Add(ref StatCzekanie, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                if (Scinki.TrybDewelopera) Interlocked.Increment(ref StatKonflikty);
            }

            internal static Exception Finalizer(Exception __exception, bool __state)
            {
                if (__state) Monitor.Exit(Blokada);
                return __exception;
            }
        }

        // Krok postaci Real Time (ResidentAI.SimulationStep z ramką): dopisek RT robi cokolwiek tylko dla czekających na
        // transport (flagi 0x400200 – ten sam warunek co w RT). Pomiar 09.12: blokada przy KAŻDYM mieszkańcu (~10 tys./klatkę)
        // podniosła czekanie na blokadę 7 → 22 ms i zbiła symulację do 34% celu ×3. Teraz blokada tylko gdy RT coś zrobi.
        static class ObcaBlokadaPostaci
        {
            internal static void Prefix(out bool __state) { __state = false; }

            internal static void Postfix(ref CitizenInstance citizenData, ref bool __state)
            {
                if (!(NaRobotniku && faza) || ((uint)citizenData.m_flags & 0x400200u) == 0) return;
                // RT (ProcessWaitingForTransport) cokolwiek zmienia tylko u znudzonego czekaniem, nie wsiadającego, przy liczniku & 63 == 1;
                // pozostali czekający (tysiące na klatkę) – bez blokady. Profil 09.12: 60–85 ms/kl. czekania na tę blokadę.
                const CitizenInstance.Flags maska = CitizenInstance.Flags.BoredOfWaiting | CitizenInstance.Flags.EnteringVehicle;
                if ((citizenData.m_flags & maska) != CitizenInstance.Flags.BoredOfWaiting || (citizenData.m_waitCounter & 0x3F) != 1) return;
                ObcaBlokada.Wejdz();
                __state = true;
            }

            internal static Exception Finalizer(Exception __exception, bool __state)
            {
                if (__state) Monitor.Exit(Blokada);
                return __exception;
            }
        }
    }
}
