using System;
using System.Threading;
using ColossalFramework;
using UnityEngine;

namespace Watki
{
    // Zamiennik VehicleManager.SimulationStepImpl o identycznym działaniu, ale bez przeglądania pustych miejsc tablicy.
    // Gra przydziela numery pojazdów losowo z całej puli, więc przy 262 144 miejscach (Limit Changer) pętla
    // ExtraSimulationStep czytała co klatkę ćwierć miliona struktur, by znaleźć ~15 tys. pojazdów.
    // Mapa bitowa „Created” jest aktualizowana przy CreateVehicle, przebudowywana po wczytaniu i stale weryfikowana
    // porcjami (1024 miejsca na klatkę), a każdy pojazd i tak jest sprawdzany flagą – jak w grze.
    internal static class Pojazdy
    {
        internal static volatile bool Wlaczone = true;   // opcja użytkownika
        internal static volatile bool Aktywne;            // zgodność sprawdzona po wczytaniu
        internal static volatile bool Brudne = true;      // przebuduj mapę przed następnym krokiem

        private static long[] bity;
        private static Vehicle[] bufor;
        private static int weryfikacja;
        private static long dodane, usuniete, kroki;

        // ---------- łatki ----------

        internal static void Wczytano() => Brudne = true;

        // UWAGA: nie używać tu __args – Harmony po łatce zapisuje __args z powrotem do parametrów ref/out,
        // co zerowało numer nowego pojazdu (gra dostawała pojazd 0, a prawdziwy zostawał porzucony – pojazdy znikały).
        // Numer czytamy przez referencję; wersja 16- lub 32-bitowa wg sygnatury gry (Limit Changer poszerza numery do uint).
        internal static void UtworzonoPostfix16(bool __result, ref ushort vehicle)
        {
            if (__result) { Ustaw(vehicle); UstawExtra(vehicle); }
        }

        internal static void UtworzonoPostfix32(bool __result, ref uint vehicle)
        {
            if (__result) { Ustaw((int)vehicle); UstawExtra((int)vehicle); }
        }

        internal static bool KrokPrefix(VehicleManager __instance, int subStep)
        {
            if (!Wlaczone || !Aktywne) return true;
            var vm = __instance;

            // 1) Zaparkowane – bez zmian względem gry.
            if (vm.m_parkedUpdated)
            {
                int num = vm.m_updatedParked.Length;
                for (int i = 0; i < num; i++)
                {
                    ulong num2 = vm.m_updatedParked[i];
                    if (num2 == 0) continue;
                    vm.m_updatedParked[i] = 0uL;
                    for (int j = 0; j < 64; j++)
                    {
                        if ((num2 & (ulong)(1L << j)) != 0)
                        {
                            ushort num3 = (ushort)((i << 6) | j);
                            VehicleInfo info = vm.m_parkedVehicles.m_buffer[num3].Info;
                            vm.m_parkedVehicles.m_buffer[num3].m_flags &= 65531;
                            info.m_vehicleAI.UpdateParkedVehicle(num3, ref vm.m_parkedVehicles.m_buffer[num3]);
                        }
                    }
                }
                vm.m_parkedUpdated = false;
            }
            if (subStep == 0) return false;

            SimulationManager simulationManager = Singleton<SimulationManager>.instance;
            long tStart = System.Diagnostics.Stopwatch.GetTimestamp();
            // Kroki 2–3 policzone już w rundzie postaci tej klatki (PojazdyRownolegle.LaczRundy) – zostają statystyki.
            if (!PojazdyRownolegle.PoliczoneWczesnie(simulationManager.m_currentFrameIndex))
                KrokiPojazdow(vm, simulationManager, false);

            // 4) Statystyki ruchu – bez zmian względem gry.
            if ((simulationManager.m_currentFrameIndex & 0xFF) == 0)
            {
                uint num7 = vm.m_maxTrafficFlow / 100;
                if (num7 == 0) num7 = 1u;
                uint num8 = vm.m_totalTrafficFlow / num7;
                if (num8 > 100) num8 = 100u;
                vm.m_lastTrafficFlow = num8;
                vm.m_totalTrafficFlow = 0u;
                vm.m_maxTrafficFlow = 0u;
                vm.m_finalVehicleCount = vm.m_tempVehicleCount;
                vm.m_tempVehicleCount = 0u;
                StatisticsManager statisticsManager = Singleton<StatisticsManager>.instance;
                StatisticBase statisticBase = statisticsManager.Acquire<StatisticInt32>(StatisticType.TrafficFlow);
                statisticBase.Set((int)num8);
            }

            PojazdyRownolegle.StatKrokPoj += System.Diagnostics.Stopwatch.GetTimestamp() - tStart;
            if ((kroki & 4095) == 4095)
            {
                lock (extraZamek) extra = new byte[extra.Length];
                PrzebudujExtra(buf0(vm), bity);
            }
            return KrokKoniec();
        }

        static Vehicle[] buf0(VehicleManager vm) => vm.m_vehicles.m_buffer;

        // Kroki 2 (ExtraSimulationStep) i 3 (SimulationStep porcji). wczesnie = wołane z rundy postaci (CitizenManager):
        // wtedy krok 3 tylko przygotowuje listy pojazdów do wspólnej rundy, zamiast liczyć. Zwraca true, gdy przygotowano.
        internal static bool KrokiPojazdow(VehicleManager vm, SimulationManager simulationManager, bool wczesnie)
        {
            Vehicle[] buf = vm.m_vehicles.m_buffer;
            if (Brudne || !ReferenceEquals(buf, bufor)) Przebuduj(buf);
            Weryfikuj(buf);

            Vector3 physicsLodRefPos = simulationManager.m_simulationView.m_position + simulationManager.m_simulationView.m_direction * 1000f;
            long[] b = bity;
            int porcja = (int)(vm.m_vehicles.m_size >> 4);
            int num4 = (int)(simulationManager.m_currentFrameIndex & 0xF);
            int num5 = num4 * porcja;
            int num6 = (num4 + 1) * porcja - 1;
            // Wcześnie: najpierw sprawdź, czy pojazdów wystarczy na wspólną rundę – inaczej wszystko zostaje na swoim miejscu.
            if (wczesnie && !PojazdyRownolegle.MoznaWczesnie(buf, b, num5, num6)) return false;

            // 2) ExtraSimulationStep rosnąco po numerze (jak w grze), ale tylko dla pojazdów, których AI ją ma
            //    (osobna mapa bitowa; reszta pojazdów ma pustą metodę z VehicleAI).
            long tStart = System.Diagnostics.Stopwatch.GetTimestamp();
            long[] be = bityExtra;
            for (int w = 0; w < be.Length; w++)
            {
                long x = be[w];
                while (x != 0)
                {
                    int bit = Ntz(x);
                    int k = (w << 6) | bit;
                    if ((buf[k].m_flags & Vehicle.Flags.Created) != 0 && MaExtra(buf[k].m_infoIndex))
                    {
                        VehicleInfo info2 = buf[k].Info;
                        info2.m_vehicleAI.ExtraSimulationStep((ushort)k, ref buf[k]);
                    }
                    else WyczyscBit(be, k);
                    x = bit == 63 ? 0 : be[w] & (-1L << (bit + 1));
                }
            }
            PojazdyRownolegle.StatExtra += System.Diagnostics.Stopwatch.GetTimestamp() - tStart;

            // 3) SimulationStep dla 1/16 tablicy (ta sama porcja co w grze / Limit Changerze: m_size / 16).
            if (wczesnie) return PojazdyRownolegle.PrzygotujWczesnie(buf, b, num5, num6, physicsLodRefPos, simulationManager.m_currentFrameIndex);
            bool rownolegle = PojazdyRownolegle.Krok(buf, b, num5, num6, physicsLodRefPos);
            for (int w = num5 >> 6; !rownolegle && w <= num6 >> 6; w++)
            {
                long x = b[w];
                while (x != 0)
                {
                    int bit = Ntz(x);
                    int l = (w << 6) | bit;
                    if ((buf[l].m_flags & Vehicle.Flags.Created) != 0 && buf[l].m_leadingVehicle == 0)
                    {
                        VehicleInfo info3 = buf[l].Info;
                        if (Healkit == null)
                            info3.m_vehicleAI.SimulationStep((ushort)l, ref buf[l], physicsLodRefPos);
                        else
                        {
                            try { info3.m_vehicleAI.SimulationStep((ushort)l, ref buf[l], physicsLodRefPos); }
                            catch (Exception e) { ZglosJakHealkit(info3.m_vehicleAI, l, e); }
                        }
                    }
                    x = bit == 63 ? 0 : b[w] & (-1L << (bit + 1));
                }
            }
            return false;
        }

        static bool KrokKoniec()
        {
            if (++kroki % 16384 == 0 && dodane > 0)
                Debug.LogWarning("[Watki] Weryfikacja dopisała " + dodane + " pojazdów spoza CreateVehicle (usunięte nieaktualne: " + usuniete + ").");
            return false;
        }

        // ExtraSimulationStep nadpisują tylko nieliczne AI (w grze: trolejbusy); dla reszty to puste wywołanie.
        // Pamięć podręczna wg numeru prefabu: 0 = nie sprawdzono, 1 = ma własną, 2 = pusta z VehicleAI.
        // Czyszczona przy przebudowie i co 4096 kroków (gdyby mod podmienił AI w trakcie gry).
        private static byte[] extra = new byte[0];
        private static long[] bityExtra = new long[0];    // pojazdy, dla których trzeba wołać ExtraSimulationStep
        private static readonly object extraZamek = new object();

        // Z postfiksu CreateVehicle (dowolny wątek) i z weryfikacji.
        private static void UstawExtra(int k)
        {
            Vehicle[] buf = bufor;
            long[] be = bityExtra;
            if (buf == null || k <= 0 || k >= buf.Length || (k >> 6) >= be.Length) return;   // przy przebudowie i tak policzone
            if (!MaExtra(buf[k].m_infoIndex)) return;
            long m = 1L << (k & 63), s;
            do { s = be[k >> 6]; if ((s & m) != 0) return; }
            while (Interlocked.CompareExchange(ref be[k >> 6], s | m, s) != s);
        }

        private static void WyczyscBit(long[] b, int k)
        {
            long m = 1L << (k & 63), s;
            do { s = b[k >> 6]; if ((s & m) == 0) return; }
            while (Interlocked.CompareExchange(ref b[k >> 6], s & ~m, s) != s);
        }

        // Pełne przeliczenie (po wczytaniu i co 4096 kroków razem z czyszczeniem pamięci podręcznej – gdyby mod zmienił AI).
        private static void PrzebudujExtra(Vehicle[] buf, long[] b)
        {
            var nowe = new long[b.Length];
            for (int w = 0; w < b.Length; w++)
            {
                long x = b[w];
                while (x != 0)
                {
                    int bit = Ntz(x);
                    int k = (w << 6) | bit;
                    if ((buf[k].m_flags & Vehicle.Flags.Created) != 0 && MaExtra(buf[k].m_infoIndex)) nowe[w] |= 1L << bit;
                    x &= x - 1;
                }
            }
            bityExtra = nowe;
        }

        private static bool MaExtra(ushort indeks)
        {
            byte[] e = extra;
            byte s = indeks < e.Length ? e[indeks] : (byte)0;
            if (s != 0) return s == 1;
            lock (extraZamek)
            {
                if (indeks >= extra.Length)
                {
                    var n = new byte[Math.Max(indeks + 1, extra.Length * 2)];
                    Array.Copy(extra, n, extra.Length);
                    extra = n;
                }
                var info = PrefabCollection<VehicleInfo>.GetPrefab(indeks);
                var ai = info != null ? info.m_vehicleAI : null;
                bool ma = true;   // w razie wątpliwości – wywołaj, jak w grze
                if (ai != null)
                {
                    int znalezione = 0;
                    bool wlasna = false;
                    foreach (var m in ai.GetType().GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                    {
                        if (m.Name != "ExtraSimulationStep" || m.GetParameters().Length != 2) continue;
                        znalezione++;
                        if (m.DeclaringType != typeof(VehicleAI) || HarmonyLib.Harmony.GetPatchInfo(m) != null) wlasna = true;
                    }
                    ma = znalezione != 1 || wlasna;
                }
                s = ma ? (byte)1 : (byte)2;
                extra[indeks] = s;
            }
            return s == 1;
        }

        // Typ HealkitMod.HealkitException, gdy Healkit łata tę metodę (wtedy błąd jednego pojazdu nie przerywa pętli).
        internal static Type Healkit;

        // To samo zgłoszenie co w Healkit (VehicleManagerPatch.SimulationStep): okno błędu z opcją wyciszenia dla assetu.
        internal static void ZglosZWatku(VehicleAI ai, int id, Exception inner)
        {
            lock (PojazdyRownolegle.Blokada) ZglosJakHealkit(ai, id, inner);
        }

        private static void ZglosJakHealkit(VehicleAI ai, int id, Exception inner)
        {
            try
            {
                string nazwa = ai.m_info != null ? ai.m_info.name : "?";
                string info = "An exception occured during VehicleAI simulation step.\nAsset: " + nazwa + "\nVehicleID: " + id + "\nType: " + ai.GetType().Name + "\nSeverity: High";
                var ex = (Exception)Activator.CreateInstance(Healkit, info, inner);
                Healkit.GetField("m_uniqueData")?.SetValue(ex, nazwa);
                Healkit.GetField("m_supperessMsg")?.SetValue(ex, "Suppress similar exceptions caused by this asset");
                ColossalFramework.UI.UIView.ForwardException(ex);
            }
            catch (Exception e) { Debug.LogException(e); }
        }

        // ---------- mapa bitowa ----------

        private static void Przebuduj(Vehicle[] buf)
        {
            extra = new byte[0];
            // Pojazd 0 jest w grze zarezerwowany (nigdy nie istnieje). Starsza wersja Watki przez błąd mogła na nim zapisać dane –
            // czyszczenie przywraca stan jak w grze.
            if (buf.Length > 0 && (buf[0].m_flags != 0 || buf[0].m_nextOwnVehicle != 0 || buf[0].m_nextGuestVehicle != 0))
            {
                buf[0] = default(Vehicle);
                Debug.Log("[Watki] Wyczyszczono pojazd 0 (pozostałość po błędzie starszej wersji).");
            }
            var nowe = new long[(buf.Length + 63) >> 6];
            for (int k = 1; k < buf.Length; k++)
                if ((buf[k].m_flags & Vehicle.Flags.Created) != 0) nowe[k >> 6] |= 1L << (k & 63);
            bity = nowe;
            bufor = buf;
            PrzebudujExtra(buf, nowe);
            weryfikacja = 0;
            Brudne = false;
        }

        // Porcja 1024 miejsc na krok: dopisuje pojazdy utworzone poza CreateVehicle i czyści zwolnione.
        private static void Weryfikuj(Vehicle[] buf)
        {
            long[] b = bity;
            int start = weryfikacja, koniec = Math.Min(start + 1024, buf.Length);
            for (int k = start; k < koniec; k++)
            {
                bool jest = (buf[k].m_flags & Vehicle.Flags.Created) != 0;
                long m = 1L << (k & 63);
                bool bit = (b[k >> 6] & m) != 0;
                if (jest == bit) continue;
                if (jest) { Ustaw(k); UstawExtra(k); dodane++; }
                else { Wyczysc(k); usuniete++; }
            }
            weryfikacja = koniec >= buf.Length ? 0 : koniec;
        }

        private static void Ustaw(int k)
        {
            long[] b = bity;
            if (b == null || k <= 0 || (k >> 6) >= b.Length) { Brudne = true; return; }
            long m = 1L << (k & 63), s;
            do { s = b[k >> 6]; if ((s & m) != 0) return; }
            while (Interlocked.CompareExchange(ref b[k >> 6], s | m, s) != s);
        }

        private static void Wyczysc(int k)
        {
            long[] b = bity;
            long m = 1L << (k & 63), s;
            do { s = b[k >> 6]; if ((s & m) == 0) return; }
            while (Interlocked.CompareExchange(ref b[k >> 6], s & ~m, s) != s);
        }

        private static readonly int[] DeBruijn =
        {
            0, 1, 48, 2, 57, 49, 28, 3, 61, 58, 50, 42, 38, 29, 17, 4, 62, 55, 59, 36, 53, 51, 43, 22, 45, 39, 33, 30, 24, 18, 12, 5,
            63, 47, 56, 27, 60, 41, 37, 16, 54, 35, 52, 21, 44, 32, 23, 11, 46, 26, 40, 15, 34, 20, 31, 10, 25, 14, 19, 9, 13, 8, 7, 6
        };

        private static int Ntz(long x) => DeBruijn[(int)((ulong)((x & -x) * 0x03F79D71B4CB0A89L) >> 58)];
    }
}
