using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Diagnostyka (tylko tryb dewelopera): które części kroku auta osobowego są drogie.
    // Pomiar 09.12 (1 Million 3.0, ×3): po wczytaniu PassengerCarAI 39–55 µs/auto (35–54 ms/klatkę, suma wątków),
    // po rozpędzeniu 6,7 µs/auto – przy tej samej liczbie aut. Czasy wliczają metody wołane w środku.
    internal static class PomiarAut
    {
        internal const string Wlasciciel = "pl.nerdtv.watki.pomiaraut";
        static readonly Dictionary<MethodBase, int> indeks = new Dictionary<MethodBase, int>();
        static readonly List<string> nazwy = new List<string>();
        static long[] n = new long[0], t = new long[0];
        static uint klatkaOd;
        internal static bool Aktywny;
        internal static bool Wlacz = false;

        static readonly HashSet<string> Metody = new HashSet<string> {
            "SimulationStep", "CheckOtherVehicles", "CheckOtherVehicle", "CheckOverlap", "CheckCitizen", "ParkVehicle", "FindParkingSpace",
            "FindParkingSpaceBuilding", "FindParkingSpaceRoadSide", "FindParkingSpaceProp", "UpdateBuildingTargetPositions",
            "UpdatePathTargetPositions", "CalculateSegmentPosition", "StartPathFind", "PathfindSuccess", "PathfindFailure", "InvalidPath",
            "ArriveAtDestination", "CanLeave", "NeedStopAtNode", "UpdateNodeTargetPos", "CalculateTargetSpeed", "TrySpawn", "GetDriverInstance",
            "SimulationStepBlown", "SimulationStepFloating", "CalculateTargetPoint", "ArriveAtTarget", "UnloadPassengers" };

        internal static void Zastosuj(Harmony h)
        {
            var pre = new HarmonyMethod(typeof(PomiarAut), nameof(Przed)) { priority = Priority.First + 2 };
            var fin = new HarmonyMethod(typeof(PomiarAut), nameof(Po));
            var lista = new List<MethodInfo>();
            foreach (var typ in new[] { typeof(VehicleAI), typeof(CarAI), typeof(PassengerCarAI) })
                foreach (var m in typ.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (Metody.Contains(m.Name) && !m.IsAbstract && !m.IsGenericMethodDefinition && m.GetMethodBody() != null) lista.Add(m);
            foreach (var m in lista)
            {
                indeks[m] = nazwy.Count;
                nazwy.Add(m.DeclaringType.Name + "." + m.Name + "(" + m.GetParameters().Length + ")");
            }
            n = new long[nazwy.Count]; t = new long[nazwy.Count];
            int ok = 0;
            foreach (var m in lista)
            {
                try { h.Patch(m, prefix: pre, finalizer: fin); ok++; }
                catch (Exception e) { Debug.LogWarning("[Watki] Pomiar aut " + m.Name + ": " + e.Message); }
            }
            Aktywny = true;
            Debug.Log("[Watki] Pomiar aut: założony na " + ok + " metod.");
        }

        static void Przed(out long __state) { __state = System.Diagnostics.Stopwatch.GetTimestamp(); }
        static Exception Po(Exception __exception, long __state, MethodBase __originalMethod)
        {
            int i;
            if (__originalMethod != null && indeks.TryGetValue(__originalMethod, out i))
            {
                Interlocked.Increment(ref n[i]);
                Interlocked.Add(ref t[i], System.Diagnostics.Stopwatch.GetTimestamp() - __state);
            }
            return __exception;
        }

        internal static string Statystyka()
        {
            uint kl = ColossalFramework.Singleton<SimulationManager>.instance.m_currentFrameIndex;
            double klatek = Math.Max(1, (double)(kl - klatkaOd)); klatkaOd = kl;
            double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            var kol = new List<int>(); for (int i = 0; i < nazwy.Count; i++) kol.Add(i);
            kol.Sort((a, b) => t[b].CompareTo(t[a]));
            var sb = new System.Text.StringBuilder("auta (z wywołaniami w środku, suma wątków): ");
            int k = 0;
            foreach (int i in kol)
            {
                if (k++ >= 14 || n[i] == 0) break;
                sb.AppendFormat("{0} {1:F2} ms/kl ({2:F0}/kl, {3:F1} µs); ", nazwy[i], t[i] * f / klatek, n[i] / klatek, t[i] * f * 1000 / n[i]);
            }
            for (int i = 0; i < nazwy.Count; i++) { n[i] = 0; t[i] = 0; }
            return sb.ToString();
        }
    }
}
