using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Etap F (eksperymentalny): krok mieszkańców (ResidentAI.SimulationStep(uint, ref Citizen)) i gospodarstw domowych
    // (CitizenUnit.SimulationStep) z bieżącej porcji przeplotu liczony na kilku wątkach – kafelki 400 m wg DOMU, cztery fazy.
    // Rodzina mieszka w jednym budynku, więc członkowie rodziny i ich gospodarstwo liczą się zawsze na tym samym wątku, po kolei.
    // Wspólne dane:
    //  • metody menedżerów (oferty, tworzenie/usuwanie mieszkańców i postaci), dzielnic, Citizen/CitizenUnit (dom, praca, pojazd)
    //    – pod wspólną blokadą, jak w etapach C/D/E;
    //  • „x++ / x |= …” w kodzie ResidentAI (statystyki dzielnic, flagi innych osób) – transpiler z etapu E otacza je blokadą;
    //  • wyjście z domu (StartMoving), szukanie celu (FindVisitPlace…) – całe metody pod blokadą (dotykają postaci i tras);
    //  • turyści, bezdomni i mieszkańcy z AI z innych modów – po staremu, na wątku symulacji, po fazach.
    // Metody ResidentAI zmienione przez inne mody (np. Realistic Residents, Lifecycle Rebalance) liczą się w całości pod blokadą;
    // obca łatka na samym kroku mieszkańca/gospodarstwa – ta część zostaje sekwencyjna.
    internal static partial class PojazdyRownolegle
    {
        internal static volatile bool ObywateleWlaczone = true;   // 07.12 noc: awaria natywna (skok w niegotowy kod) – poprawione: bez __originalMethod + rozgrzewka; test A/B
        internal static bool ProbaObywateli = false;   // A/B 07.12: mieszkańcy 1,36 → 0,40 ms/klatkę
        private const int ROZGRZEWKA = 4096;
        private static int krokiRozgrzewki;            // pierwsze 4096 klatek po staremu: kod gry/łatek kompiluje się na jednym wątku
        internal static bool ObywateleAktywne, JednostkiAktywne;
        private static bool obywateleZepsute;
        internal static long StatFazyObywatele, StatObywateleSekw, StatObywateleN, StatObywateleReszta;

        // Prywatne kroki ResidentAI liczone w fazie mieszkańców bez całej blokady (zapisy do cudzych danych – przez transpiler/blokady metod).
        private static readonly HashSet<string> KrokiBezBlokady = new HashSet<string>
        {
            "UpdateAge", "UpdateHome", "UpdateHealth", "UpdateWellbeing", "UpdateWorkplace", "UpdateLocation", "Die",
            "FinishSchoolOrWork", "TryFindPartner", "TryMoveAwayFromHome", "TryMoveFamily", "DoRandomMove", "UnitHasChild",
            "FindHospital", "AttemptAutodidact",
        };
        private static readonly HashSet<MethodBase> kandydaciF = new HashSet<MethodBase>();
        private static readonly HashSet<MethodBase> wolneWFazie = new HashSet<MethodBase>();
        private static MethodInfo krokObywatela, krokJednostki;

        private static Citizen[] obywatele;
        private static CitizenUnit[] jednostki;
        private const int BIT_JEDNOSTKI = 1 << 30;
        private static long bledyObyw;
        private static bool obywRuszyly;   // fazy ruszyły – po błędzie nie liczyć porcji drugi raz po staremu

        static bool CzyKrokBezBlokady(MethodInfo m) => m.DeclaringType == typeof(ResidentAI) && KrokiBezBlokady.Contains(m.Name);

        // Wołane z etapu D przy zakładaniu blokad na metody AI postaci.
        static void ZalatajKrokMieszkanca(Harmony h, MethodInfo m, HarmonyMethod fin)
        {
            // Prefiks „wolny w fazie F”; metody, które okażą się łatane przez obce mody, SprawdzObywateli przełącza na zwykłą blokadę.
            harmonyF = h; finF = fin;
            Zalataj(h, m, new HarmonyMethod(typeof(PojazdyRownolegle), nameof(BlokadaMieszkWolnaPrefix)) { priority = Priority.First }, fin);
            try { h.Patch(m, transpiler: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(AtomTranspiler))); kandydaciF.Add(m); }
            catch (Exception e) { obywateleZepsute = true; Debug.LogWarning("[Watki] Etap F: transpiler " + m.Name + ": " + e.Message); }
        }

        // Bez __originalMethod (GetMethodFromHandle przy każdym wywołaniu z 15 wątków naraz – podejrzany o nocną awarię natywną).
        static void BlokadaMieszkWolnaPrefix(out bool __state)
        {
            if (tryb == 3 && NaRobotniku && faza) { __state = false; return; }
            BlokadaPrefix(out __state);
        }
        private static Harmony harmonyF;
        private static HarmonyMethod finF;

        // Settery Citizen (wiek, zdrowie, flagi) zmieniają tylko „this”; w fazie mieszkańców każdy mieszkaniec jest zmieniany
        // wyłącznie przez wątek jego kafla – bez blokady. Poza tą fazą – jak dotąd, pod wspólną blokadą.
        static void SetterObywatelaPrefix(out bool __state)
        {
            if (tryb == 3 && NaRobotniku && faza) { __state = false; return; }
            BlokadaPrefix(out __state);
        }

        internal static void ZastosujObywateli(Harmony h, HarmonyMethod pre, HarmonyMethod fin)
        {
            // Settery Citizen – w etapach C/D/E pod wspólną blokadą (jak dotąd), w fazie mieszkańców bez niej.
            // Najpierw, niezależnie od reszty etapu F – inaczej przy błędzie zostałyby bez blokady w fazach C/D/E.
            int settery = 0;
            foreach (var m in typeof(Citizen).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                if (m.Name.StartsWith("set_") && !zablokowane.Contains(m))
                {
                    try { h.Patch(m, prefix: new HarmonyMethod(typeof(PojazdyRownolegle), nameof(SetterObywatelaPrefix)) { priority = Priority.First }, finalizer: fin); zablokowane.Add(m); settery++; }
                    catch (Exception e) { Debug.LogWarning("[Watki] Etap F: setter " + m.Name + ": " + e.Message); }
                }

            // Statystyki miasta (Acquire(...).Add(1)) – samo dodanie było poza blokadą; krótka blokada (rzadkie wywołania).
            foreach (var t in typeof(StatisticBase).Assembly.GetTypes())
            {
                if (t == null || t.IsAbstract || !typeof(StatisticBase).IsAssignableFrom(t)) continue;
                foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    if ((m.Name == "Add" || m.Name == "Set") && m.GetParameters().Length == 1) Zalataj(h, m, pre, fin);
            }

            var refC = typeof(Citizen).MakeByRefType();
            var refU = typeof(CitizenUnit).MakeByRefType();
            krokObywatela = typeof(ResidentAI).GetMethod("SimulationStep", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, null, new[] { typeof(uint), refC }, null);
            krokJednostki = typeof(ResidentAI).GetMethod("SimulationStep", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, null, new[] { typeof(uint), refU }, null);
            if (krokObywatela == null || krokJednostki == null) { obywateleZepsute = true; Debug.LogWarning("[Watki] Etap F: brak kroku ResidentAI – nieaktywny"); return; }
            var trans = new HarmonyMethod(typeof(PojazdyRownolegle), nameof(AtomTranspiler));
            h.Patch(krokObywatela, transpiler: trans);
            h.Patch(krokJednostki, transpiler: trans);
            Debug.Log("[Watki] Etap F: kroków ResidentAI bez blokady w fazie " + kandydaciF.Count + ", setterów Citizen " + settery);
        }

        // Wołane przez Etap E: Citizen set_* nie bierzemy tam pod zwykłą blokadę – zrobi to ZastosujObywateli.
        static bool SetterObywatela(MethodInfo m) => m.DeclaringType == typeof(Citizen) && m.Name.StartsWith("set_");

        // Najstarszy mieszkaniec (statystyka): w grze „if (temp < wiek) temp = wiek” – zapis zamieniony na atomowe maksimum.
        static void MaxNajstarszy(CitizenManager cm, int wiek)
        {
            if (!(NaRobotniku && faza)) { cm.m_tempOldestOriginalResident = wiek; return; }
            lock (Blokada) if (cm.m_tempOldestOriginalResident < wiek) cm.m_tempOldestOriginalResident = wiek;
        }
        internal static readonly FieldInfo PoleNajstarszy = AccessTools.Field(typeof(CitizenManager), "m_tempOldestOriginalResident");

        // Mody, które same deklarują, że ich łatki na krokach mieszkańca są bezpieczne przy wielu wątkach
        // (publiczne statyczne pole bool „WielowatkowoBezpieczny” = true w klasie moda) – np. nasz Realistic Residents.
        // Real Time 2.8 (t1a2l) – pole „MultiCoreSafe” (wersja z zsynchronizowanymi słownikami; zgoda autora 09.12.2026).
        static readonly string[][] DeklarujacyF = { new[] { "pl.nerdtv.mieszkancy", "Mieszkancy.Mod" }, new[] { "RealTime", "RealTime.Core.RealTimeMod" } };

        static HashSet<string> ZgodniF(HashSet<string> zgodni)
        {
            var wynik = new HashSet<string>(zgodni);
            foreach (var d in DeklarujacyF)
            {
                try
                {
                    Type t = null;
                    foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) { t = a.GetType(d[1], false); if (t != null) break; }
                    var pole = t?.GetField("WielowatkowoBezpieczny", BindingFlags.Public | BindingFlags.Static)
                            ?? t?.GetField("MultiCoreSafe", BindingFlags.Public | BindingFlags.Static);
                    if (pole != null && pole.FieldType == typeof(bool) && (bool)pole.GetValue(null))
                    {
                        // RT: zakupy (CitizenUnit.m_goods sklepu) zmienia też kod gry pod naszą blokadą – ta sama blokada.
                        if (d[0] == "RealTime" && !ZablokujPomocnika(t.Assembly.GetType("RealTime.GameConnection.CitizenManagerConnection", true)))
                            throw new Exception("brak ModifyUnitGoods");
                        wynik.Add(d[0]);
                        Debug.Log("[Watki] Etap F: " + d[0] + " deklaruje łatki bezpieczne dla wielu wątków – liczone równolegle.");
                    }
                }
                catch (Exception e) { Debug.LogWarning("[Watki] Etap F: deklaracja " + d[0] + ": " + e.Message); }
            }
            return wynik;
        }

        static void SprawdzObywateli(HashSet<string> zgodni)
        {
            ObywateleAktywne = JednostkiAktywne = false;
            wolneWFazie.Clear();
            if (obywateleZepsute || krokObywatela == null) { Debug.LogWarning("[Watki] Etap F wyłączony – nie wszystkie łatki się założyły."); return; }
            if (!PrzeplotMieszkancowGotowy) { Debug.LogWarning("[Watki] Etap F wyłączony – działa tylko z przeplotem mieszkańców."); return; }
            var obce = new List<string>();
            bool Obca(MethodBase m)
            {
                Patches info;
                try { info = Harmony.GetPatchInfo(m); } catch { return true; }
                if (info == null) return false;
                bool jest = false;
                foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                    if (lista != null) foreach (var p in lista) if (!zgodni.Contains(p.owner) && !ObcaSprawdzona(m, p, info)) { jest = true; if (!obce.Contains(p.owner + " (" + m.Name + ")")) obce.Add(p.owner + " (" + m.Name + ")"); }
                return jest;
            }
            foreach (var m in kandydaciF) if (!Obca(m)) wolneWFazie.Add(m);
            // Łatane przez obce mody – zawsze pod blokadą (także w fazie F).
            var wolnyPre = AccessTools.Method(typeof(PojazdyRownolegle), nameof(BlokadaMieszkWolnaPrefix));
            foreach (var m in kandydaciF)
                if (!wolneWFazie.Contains(m) && harmonyF != null)
                {
                    try
                    {
                        harmonyF.Unpatch(m, wolnyPre);
                        bool rtWarunkowo = TylkoRtLokalizacja(m, zgodni) && harmonyObce != null;
                        if (rtWarunkowo) ZalatajKoniecRt(m);   // najpierw zwalnianie (przy błędzie – wyjątek, zostaje wspólna)
                        bool lcrWarunkowo = !rtWarunkowo && TylkoLcrStarzenie(m, zgodni);
                        harmonyF.Patch(m, prefix: new HarmonyMethod(typeof(PojazdyRownolegle),
                            rtWarunkowo ? nameof(BlokadaRtLokalizacjaPrefix) : lcrWarunkowo ? nameof(BlokadaLcrStarzeniePrefix) : NazwaBlokady) { priority = Priority.First });
                        if (rtWarunkowo) Debug.Log("[Watki] Etap F: Real Time UpdateLocation – blokada tylko gdy RT coś zmienia (harmonogram odczytany).");
                        if (lcrWarunkowo) Debug.Log("[Watki] Etap F: Lifecycle Rebalance UpdateAge – blokada tylko dla starzejących się w tej klatce.");
                    }
                    catch (Exception e) { obywateleZepsute = true; Debug.LogWarning("[Watki] Etap F: przełączenie blokady " + m.Name + ": " + e.Message); }
                }
            if (obywateleZepsute) { Debug.LogWarning("[Watki] Etap F wyłączony – błąd przełączania blokad."); return; }
            // Krok gospodarstwa woła CitizenUnit.SimulationStep → ResidentAI.SimulationStep(uint, ref CitizenUnit).
            ObywateleAktywne = !Obca(krokObywatela);
            JednostkiAktywne = !Obca(krokJednostki) && !Obca(AccessTools.Method(typeof(CitizenUnit), "SimulationStep"));
            if (obce.Count > 0) Debug.Log("[Watki] Etap F: pod blokadą / sekwencyjnie z powodu łatek innych modów: " + string.Join(", ", obce.ToArray()));
            if (ObywateleAktywne || JednostkiAktywne)
            {
                krokiRozgrzewki = 0;   // po każdym wczytaniu od nowa – łatki zakładają się ponownie
                var start = new List<MethodBase>(kandydaciF) { krokObywatela, krokJednostki, AccessTools.Method(typeof(CitizenUnit), "SimulationStep") };
                Przygotowanie.Skompiluj("Etap F", start.ToArray());
                StartRobotnikow();
                Debug.Log("[Watki] Etap F aktywny: mieszkańcy " + (ObywateleAktywne ? "tak" : "nie") + ", gospodarstwa " + (JednostkiAktywne ? "tak" : "nie") +
                    ", kroków bez blokady " + wolneWFazie.Count + "/" + kandydaciF.Count + ", wątków " + Watki + ".");
            }
            else Debug.LogWarning("[Watki] Etap F wyłączony – inne mody zmieniają krok mieszkańca i gospodarstwa.");
        }

        // Przeplot mieszkańców równolegle. Zwraca false, gdy trzeba liczyć po staremu (wtedy nic nie zostało policzone).
        static bool KrokObywateli(CitizenManager cm, int f)
        {
            if (!ObywateleWlaczone || !(ObywateleAktywne || JednostkiAktywne) || robotnicy == null) return false;
            // 4096 klatek = każdy mieszkaniec policzony raz po staremu. 09.12 skrócone do 512 – za mało: awaria natywna u DrBeast (15.12).
            if (krokiRozgrzewki < ROZGRZEWKA) { krokiRozgrzewki++; return false; }
            long tPrzyg = System.Diagnostics.Stopwatch.GetTimestamp();
            Citizen[] c = cm.m_citizens.m_buffer;
            CitizenUnit[] u = cm.m_units.m_buffer;
            Building[] b = Singleton<BuildingManager>.instance.m_buildings.m_buffer;
            int nc = (int)Math.Min(cm.m_citizens.m_size, (uint)c.Length);
            int nu = (int)Math.Min(cm.m_units.m_size, (uint)u.Length);
            int maks = (nc + 4095) / 4096 + (nu + 4095) / 4096 + 2;
            if (ids.Length < maks) ids = new int[maks];
            if (reszta.Length < maks) reszta = new int[maks];
            if (kafleTmp.Length < maks) kafleTmp = new int[maks];

            // Ten sam podział, który potem wypełniamy: liczenie, sumy, wpisanie (kolejność: mieszkańcy, potem gospodarstwa).
            // Kafel liczony raz (przebieg 0), w przebiegu 1 brany z kafleTmp w tej samej kolejności.
            naBok = NA_BOK; szerokosc = SZEROKOSC;
            Array.Clear(licznikPasa, 0, PASY);
            int n = 0, r = 0, t = 0;
            // Kafel każdego mieszkańca i gospodarstwa (odczyt danych domu – rozrzucone w pamięci) liczą robotnicy;
            // oba przebiegi biorą potem gotową tabelę w tej samej kolejności (wynik identyczny).
            int slotyC = nc > f ? (nc - f + 4095) / 4096 : 0, slotyU = nu > f ? (nu - f + 4095) / 4096 : 0;
            if (PodzialRownolegly && !Przejscie && slotyC + slotyU >= 256)
            {
                if (obywTab.Length < slotyC + slotyU) obywTab = new int[slotyC + slotyU];
                obF = f; obNc = nc; obNu = nu; obSlotyC = slotyC; obC = c; obU = u; obB = b;
                RownolegleDla((slotyC + slotyU + 63) >> 6, ObywKawalek);
                for (int przebieg = 0; przebieg < 2; przebieg++)
                {
                    if (przebieg == 1)
                    {
                        if (n < 32) return false;
                        poczatekPasa[0] = 0;
                        for (int p = 0; p < PASY; p++) poczatekPasa[p + 1] = poczatekPasa[p] + licznikPasa[p];
                        Array.Clear(licznikPasa, 0, PASY);
                        r = 0;
                    }
                    for (int s = 0; s < slotyC + slotyU; s++)
                    {
                        int k = obywTab[s];
                        if (k == POMIN) continue;
                        int id = s < slotyC ? f + (s << 12) : (f + ((s - slotyC) << 12)) | BIT_JEDNOSTKI;
                        if (k < 0) { if (przebieg == 1) reszta[r] = id; r++; continue; }
                        if (przebieg == 0) { licznikPasa[k]++; n++; }
                        else ids[poczatekPasa[k] + licznikPasa[k]++] = id;
                    }
                }
            }
            else
            for (int przebieg = 0; przebieg < 2; przebieg++)
            {
                if (przebieg == 1)
                {
                    if (n < 32) return false;   // za mało pracy – nie opłaca się
                    poczatekPasa[0] = 0;
                    for (int p = 0; p < PASY; p++) poczatekPasa[p + 1] = poczatekPasa[p] + licznikPasa[p];
                    Array.Clear(licznikPasa, 0, PASY);
                    r = 0; t = 0;
                }
                for (int i = f; i < nc; i += 4096)
                {
                    if ((c[i].m_flags & Citizen.Flags.Created) == 0) continue;
                    int k = przebieg == 0 ? (kafleTmp[t] = KafelObywatela(c, b, i)) : kafleTmp[t];
                    t++;
                    if (k < 0) { if (przebieg == 1) reszta[r] = i; r++; continue; }
                    if (przebieg == 0) { licznikPasa[k]++; n++; }
                    else ids[poczatekPasa[k] + licznikPasa[k]++] = i;
                }
                for (int j = f; j < nu; j += 4096)
                {
                    if ((u[j].m_flags & CitizenUnit.Flags.Created) == 0) continue;
                    // Gospodarstwo bez flagi Home (praca, wizyta, pojazd): krok gry od razu wraca – pomijamy (gdy nikt go nie łata).
                    if (JednostkiAktywne && (u[j].m_flags & CitizenUnit.Flags.Home) == 0) continue;
                    int k = przebieg == 0 ? (kafleTmp[t] = KafelJednostki(c, u, b, j)) : kafleTmp[t];
                    t++;
                    if (k < 0) { if (przebieg == 1) reszta[r] = j | BIT_JEDNOSTKI; r++; continue; }
                    if (przebieg == 0) { licznikPasa[k]++; n++; }
                    else ids[poczatekPasa[k] + licznikPasa[k]++] = j | BIT_JEDNOSTKI;
                }
            }

            obywatele = c; jednostki = u;
            obywRuszyly = true;
            tryb = 3;
            long tFaz = System.Diagnostics.Stopwatch.GetTimestamp();
            StatPrzygObyw += tFaz - tPrzyg;
            // Błąd jednego mieszkańca nie może wrócić do pętli gry (policzyłaby porcję drugi raz) – tylko wpis do logu.
            try { Fazy(); }
            catch (Exception e) { if (Interlocked.Increment(ref bledyObyw) <= 20) Debug.LogError("[Watki] Etap F – błąd mieszkańca na wątku roboczym: " + e); }
            finally { tryb = 0; StatFazyObywatele += System.Diagnostics.Stopwatch.GetTimestamp() - tFaz; }
            StatObywateleN += n; StatObywateleReszta += r;

            // Reszta (turyści, bezdomni, AI innych modów) – po staremu na wątku symulacji.
            for (int x = 0; x < r; x++)
            {
                int id = reszta[x];
                if ((id & BIT_JEDNOSTKI) != 0) { id &= ~BIT_JEDNOSTKI; if ((u[id].m_flags & CitizenUnit.Flags.Created) != 0) u[id].SimulationStep((uint)id); }
                else KrokObywatelaGry(cm, c, id);
            }
            return true;
        }

        static int[] reszta = new int[0], kafleTmp = new int[0];

        const int POMIN = int.MinValue;
        static int[] obywTab = new int[0];
        static int obF, obNc, obNu, obSlotyC; static Citizen[] obC; static CitizenUnit[] obU; static Building[] obB;
        static readonly Action<int> ObywKawalek = k0 =>
        {
            int od = k0 << 6, doo = Math.Min(od + 64, obSlotyC + (obNu > obF ? (obNu - obF + 4095) / 4096 : 0));
            Citizen[] c = obC; CitizenUnit[] u = obU; Building[] b = obB;
            for (int s = od; s < doo; s++)
            {
                if (s < obSlotyC)
                {
                    int i = obF + (s << 12);
                    obywTab[s] = i >= obNc || (c[i].m_flags & Citizen.Flags.Created) == 0 ? POMIN : KafelObywatela(c, b, i);
                }
                else
                {
                    int j = obF + ((s - obSlotyC) << 12);
                    if (j >= obNu || (u[j].m_flags & CitizenUnit.Flags.Created) == 0 || (JednostkiAktywne && (u[j].m_flags & CitizenUnit.Flags.Home) == 0)) obywTab[s] = POMIN;
                    else obywTab[s] = KafelJednostki(c, u, b, j);
                }
            }
        };

        static void KrokObywatelaGry(CitizenManager cm, Citizen[] c, int i)
        {
            if ((c[i].m_flags & Citizen.Flags.Created) == 0) return;
            CitizenInfo info = c[i].GetCitizenInfo((uint)i);
            if ((object)info == null) cm.ReleaseCitizen((uint)i);
            else info.m_citizenAI.SimulationStep((uint)i, ref c[i]);
        }

        // Kafel domu albo -1 (po staremu): tylko zwykli mieszkańcy z domem i AI dokładnie z gry.
        static int KafelObywatela(Citizen[] c, Building[] b, int i)
        {
            if (!ObywateleAktywne) return -1;
            ushort dom = c[i].m_homeBuilding;
            if (dom == 0 || dom >= b.Length || (c[i].m_flags & (Citizen.Flags.Tourist | Citizen.Flags.DummyTraffic)) != 0) return -1;
            CitizenInfo info = c[i].GetCitizenInfo((uint)i);
            if ((object)info == null || info.m_citizenAI == null || info.m_citizenAI.GetType() != typeof(ResidentAI)) return -1;
            return Kafel(b[dom].m_position);
        }

        static int KafelJednostki(Citizen[] c, CitizenUnit[] u, Building[] b, int j)
        {
            if (!JednostkiAktywne) return -1;
            ushort bud = u[j].m_building;
            if (bud == 0 || bud >= b.Length) return -1;
            // Krok gospodarstwa woła AI pierwszego mieszkańca – równolegle tylko, gdy to AI z gry.
            for (int i = 0; i < 5; i++)
            {
                uint o = u[j].GetCitizen(i);
                if (o == 0) continue;
                if (o >= c.Length) return -1;
                CitizenInfo info = c[o].GetCitizenInfo(o);
                if ((object)info == null) return Kafel(b[bud].m_position);   // gra nic nie zrobi
                return info.m_citizenAI.GetType() == typeof(ResidentAI) ? Kafel(b[bud].m_position) : -1;
            }
            return Kafel(b[bud].m_position);
        }

        static void PracujObywateli()
        {
            Citizen[] c = obywatele;
            CitizenUnit[] u = jednostki;
            var cm = Singleton<CitizenManager>.instance;
            while (true)
            {
                if (!WezPas(out int p)) return;
                try
                {
                    for (int x = poczatekPasa[p]; x < poczatekPasa[p + 1]; x++)
                    {
                        int id = ids[x];
                        try
                        {
                            if ((id & BIT_JEDNOSTKI) != 0)
                            {
                                id &= ~BIT_JEDNOSTKI;
                                if ((u[id].m_flags & CitizenUnit.Flags.Created) != 0) u[id].SimulationStep((uint)id);
                            }
                            else KrokObywatelaGry(cm, c, id);
                        }
                        catch (Exception e) { AtomPosprzataj(); if (pierwszyBlad == null) pierwszyBlad = e; }
                    }
                }
                finally { ZakonczPas(p); }
            }
        }
    }
}
