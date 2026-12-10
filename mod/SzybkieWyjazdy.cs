using System;
using System.Collections.Generic;
using System.Reflection;
using ColossalFramework;
using ColossalFramework.Math;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // CarAI.CheckOverlap(Segment3, ushort, float) – czy miejsce wyjazdu auta jest zajęte (woła je CarAI.TrySpawn co klatkę,
    // dopóki auto nie wyjedzie). Pomiar 09.12 (1 Million 3.0, ×3, po wczytaniu): ~576 aut/klatkę czekało na miejsce,
    // każde sprawdzało ~390 pojazdów (225 tys. sprawdzeń/klatkę) – to była większość pracy pojazdów i powód wolnego
    // rozpędu po wczytaniu (PassengerCarAI 39–55 µs/auto zamiast 6,7).
    // Gra przechodzi całą listę nawet po znalezieniu kolizji i dla każdego pojazdu liczy odległość odcinków.
    // Tu: ten sam wynik – najpierw tani test prostokątów (odległość odcinków < 2 m wymaga, by prostokąty
    // powiększone o 2 m się nakładały), a po pierwszej kolizji koniec (wynik to tylko tak/nie, bez skutków ubocznych).
    // Gdy inny mod łata tę metodę – działa oryginał.
    internal static class SzybkieWyjazdy
    {
        internal const string Wlasciciel = "pl.nerdtv.watki.wyjazdy";
        static MethodInfo metoda;
        static volatile bool wolna;
        internal static long Wywolan, Pominietych;
        const int PAMIEC = 65536;
        static readonly int[] pamiec = new int[PAMIEC];   // miejsce wyjazdu -> ostatnio blokujący pojazd

        internal static void Zastosuj(Harmony h, HashSet<string> zgodni)
        {
            if (metoda == null)
            {
                metoda = AccessTools.Method(typeof(CarAI), "CheckOverlap", new[] { typeof(Segment3), typeof(ushort), typeof(float) });
                if (metoda == null) { Debug.LogWarning("[Watki] Szybkie wyjazdy: brak CarAI.CheckOverlap – zostaje oryginał."); return; }
                h.Patch(metoda, prefix: new HarmonyMethod(typeof(SzybkieWyjazdy), nameof(Prefiks)) { priority = Priority.Last });
            }
            wolna = true;
            var info = Harmony.GetPatchInfo(metoda);
            if (info != null)
                foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                    if (lista != null) foreach (var p in lista) if (p.owner != Wlasciciel && !zgodni.Contains(p.owner)) wolna = false;
            Debug.Log("[Watki] Szybkie wyjazdy aut (CarAI.CheckOverlap): " + (wolna ? "włączone" : "wyłączone – metodę łata inny mod"));
        }

        static bool Prefiks(Segment3 segment, ushort ignoreVehicle, float maxVelocity, ref bool __result)
        {
            if (!wolna) return true;
            __result = Sprawdz(segment, ignoreVehicle, maxVelocity);
            return false;
        }

        static bool Sprawdz(Segment3 segment, ushort ignoreVehicle, float maxVelocity)
        {
            VehicleManager vm = Singleton<VehicleManager>.instance;
            Vehicle[] buf = vm.m_vehicles.m_buffer;
            ushort[] grid = vm.m_vehicleGrid;
            Vector3 mn = segment.Min(), mx = segment.Max();
            int x0 = Mathf.Max((int)((mn.x - 10f) / 32f + 270f), 0);
            int z0 = Mathf.Max((int)((mn.z - 10f) / 32f + 270f), 0);
            int x1 = Mathf.Min((int)((mx.x + 10f) / 32f + 270f), 539);
            int z1 = Mathf.Min((int)((mx.z + 10f) / 32f + 270f), 539);
            // Prostokąt powiększony o 2 m (+ zapas na zaokrąglenia) – poza nim odległość odcinków jest na pewno >= 2 m.
            float ax0 = mn.x - 2.01f, ay0 = mn.y - 2.01f, az0 = mn.z - 2.01f, ax1 = mx.x + 2.01f, ay1 = mx.y + 2.01f, az1 = mx.z + 2.01f;
            float maxV2 = maxVelocity * maxVelocity;
            // 10.12: auto stojące w kolejce do wyjazdu pyta co klatkę o to samo miejsce – zwykle blokuje je wciąż ten sam pojazd.
            // Najpierw sprawdzamy ten jeden (te same warunki co niżej); dopiero gdy odjechał – cała okolica. Wpis to tylko
            // podpowiedź (zawsze sprawdzana od nowa), więc wątki mogą go nadpisywać. Numer jako int – bez rzutowania na ushort.
            int klucz = (((int)(segment.a.x * 8f) * 73856093) ^ ((int)(segment.a.z * 8f) * 19349663)) & (PAMIEC - 1);
            int ost = pamiec[klucz];
            if (ost != 0 && ost < buf.Length && (buf[ost].m_flags & (Vehicle.Flags.Created | Vehicle.Flags.Spawned)) == (Vehicle.Flags.Created | Vehicle.Flags.Spawned) &&
                (ignoreVehicle == 0 || (ost != ignoreVehicle && buf[ost].m_leadingVehicle != ignoreVehicle && buf[ost].m_trailingVehicle != ignoreVehicle)))
            {
                Segment3 so = buf[ost].m_segment;
                if (Mathf.Max(so.a.x, so.b.x) >= ax0 && Mathf.Min(so.a.x, so.b.x) <= ax1 &&
                    Mathf.Max(so.a.z, so.b.z) >= az0 && Mathf.Min(so.a.z, so.b.z) <= az1 &&
                    Mathf.Max(so.a.y, so.b.y) >= ay0 && Mathf.Min(so.a.y, so.b.y) <= ay1)
                {
                    float uo, vo;
                    if (segment.DistanceSqr(so, out uo, out vo) < 4f)
                    {
                        VehicleInfo io = buf[ost].Info;
                        if (io != null && !io.m_isLargeVehicle && io.m_vehicleType != VehicleInfo.VehicleType.Bicycle &&
                            buf[ost].GetLastFrameData().m_velocity.sqrMagnitude < maxV2)
                            return true;
                    }
                }
            }
            for (int i = z0; i <= z1; i++)
            {
                for (int j = x0; j <= x1; j++)
                {
                    ushort id = grid[i * 540 + j];
                    int licz = 0;
                    while (id != 0)
                    {
                        ushort nast = buf[id].m_nextGridVehicle;
                        if (ignoreVehicle == 0 || (id != ignoreVehicle && buf[id].m_leadingVehicle != ignoreVehicle && buf[id].m_trailingVehicle != ignoreVehicle))
                        {
                            Segment3 s = buf[id].m_segment;
                            if (Mathf.Max(s.a.x, s.b.x) >= ax0 && Mathf.Min(s.a.x, s.b.x) <= ax1 &&
                                Mathf.Max(s.a.z, s.b.z) >= az0 && Mathf.Min(s.a.z, s.b.z) <= az1 &&
                                Mathf.Max(s.a.y, s.b.y) >= ay0 && Mathf.Min(s.a.y, s.b.y) <= ay1)
                            {
                                float u, v;
                                if (segment.DistanceSqr(s, out u, out v) < 4f)
                                {
                                    VehicleInfo info = buf[id].Info;
                                    if (info != null && info.m_vehicleType != VehicleInfo.VehicleType.Bicycle &&
                                        buf[id].GetLastFrameData().m_velocity.sqrMagnitude < maxV2)
                                    { pamiec[klucz] = id; return true; }
                                }
                            }
                        }
                        id = nast;
                        if (++licz > 16384) { CODebugBase<LogChannel>.Error(LogChannel.Core, "Invalid list detected!\n" + Environment.StackTrace); break; }
                    }
                }
            }
            return false;
        }
    }
}
