using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Kod gry i łatek kompiluje się przy pierwszym wywołaniu. Gdy kilka wątków trafi naraz w metodę, która dopiero powstaje,
    // stare Mono potrafi skoczyć w niegotowy kod – gra znika bez śladu (07.12 u nas, 15.12 zgłoszenie DrBeast).
    // Dlatego przed włączeniem wątków kompilujemy z góry, na jednym wątku, całe drzewo wywołań razem z łatkami innych modów.
    internal static class Przygotowanie
    {
        const int MAKS_METOD = 6000, MAKS_MS = 4000;

        internal static void Skompiluj(string etap, params MethodBase[] poczatek)
        {
            var zegar = System.Diagnostics.Stopwatch.StartNew();
            var byly = new HashSet<MethodBase>();
            var kolejka = new Queue<MethodBase>();
            void Dodaj(MethodBase m) { if (m != null && byly.Count < MAKS_METOD && Nadaje(m) && byly.Add(m)) kolejka.Enqueue(m); }

            foreach (var m in poczatek) Dodaj(m);
            // Własne metody robotników i blokad.
            foreach (var m in typeof(PojazdyRownolegle).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (Nadaje(m) && byly.Add(m)) Kompiluj(m);

            int gotowe = 0, bledy = 0; bool limit = false;
            while (kolejka.Count > 0)
            {
                if (zegar.ElapsedMilliseconds > MAKS_MS) { limit = true; break; }
                var m = kolejka.Dequeue();
                if (Kompiluj(m)) gotowe++; else bledy++;
                try
                {
                    var info = Harmony.GetPatchInfo(m);
                    if (info != null)
                        foreach (var lista in new[] { info.Prefixes, info.Postfixes, info.Finalizers })
                            if (lista != null) foreach (var p in lista) Dodaj(p.PatchMethod);
                }
                catch { }
                try
                {
                    foreach (var i in PatchProcessor.ReadMethodBody(m))
                        if ((i.Key == OpCodes.Call || i.Key == OpCodes.Callvirt || i.Key == OpCodes.Newobj) && i.Value is MethodBase cel) Dodaj(cel);
                }
                catch { }   // metoda bez treści albo z brakującym modem – pozostaje zwykła rozgrzewka
            }
            Debug.Log("[Watki] " + etap + ": kod przygotowany z góry na jednym wątku – metod " + gotowe + ", pominiętych " + bledy +
                (limit ? ", przerwane limitem czasu" : "") + ", " + zegar.ElapsedMilliseconds + " ms.");
        }

        static bool Kompiluj(MethodBase m)
        {
            try { m.MethodHandle.GetFunctionPointer(); return true; } catch { return false; }
        }

        // Tylko kod gry i modów, bez metod ogólnych (osobna wersja dla każdego typu), abstrakcyjnych i natywnych.
        static bool Nadaje(MethodBase m)
        {
            var t = m.DeclaringType;
            if (t == null || m.IsAbstract || m.ContainsGenericParameters || m.IsGenericMethod || t.IsGenericType) return false;
            if ((m.GetMethodImplementationFlags() & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0 || (m.Attributes & MethodAttributes.PinvokeImpl) != 0) return false;
            string a = t.Assembly.GetName().Name;
            return !(a == "mscorlib" || a.StartsWith("System") || a.StartsWith("UnityEngine") || a.StartsWith("Mono.") || a.StartsWith("0Harmony") || a.StartsWith("CitiesHarmony"));
        }
    }
}
