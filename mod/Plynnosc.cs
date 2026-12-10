using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace Watki
{
    // Diagnostyka (tymczasowa): co zajmuje klatkę obrazu. Mierzy na wątku głównym RenderManager.LateUpdate
    // (przygotowanie rysowania) z podziałem na menedżery (BeginRenderingImpl/EndRenderingImpl) oraz resztę klatki
    // (rysowanie przez Unity, czekanie na kartę graficzną, interfejs, inne mody). Osobno klatki wolne (> 50 ms).
    internal static class Plynnosc
    {
        internal static bool Wlaczone = true;
        static readonly Dictionary<Type, int> indeks = new Dictionary<Type, int>();
        static readonly List<string> nazwy = new List<string>();
        static long[] suma = new long[64], sumaWolne = new long[64], wKlatce = new long[64];
        static long sumaLate, sumaLateWolne, lateWKlatce, sumaKlatek, sumaKlatekWolne, ostatniKoniec;
        static int klatek, wolnych;
        static long startOkna, startSek, maxSek, lateSek; static int klatekSek; static bool fokusSek = true;
        static readonly StringBuilder sekundy = new StringBuilder();
        static int watekGlowny = -1;

        internal static void Zastosuj(Harmony h)
        {
            if (!Scinki.TrybDewelopera) Wlaczone = false;   // tylko pomiary dewelopera – graczom nic nie łatamy
            if (!Wlaczone) return;
            var pre = new HarmonyMethod(typeof(Plynnosc), nameof(Przed));
            var postB = new HarmonyMethod(typeof(Plynnosc), nameof(PoBegin)); var postE = new HarmonyMethod(typeof(Plynnosc), nameof(PoEnd));
            foreach (var t in typeof(RenderManager).Assembly.GetTypes())
            {
                if (!typeof(IRenderableManager).IsAssignableFrom(t) || t.IsAbstract || t.IsGenericTypeDefinition) continue;
                foreach (var n in new[] { "BeginRenderingImpl", "EndRenderingImpl" })
                {
                    var m = t.GetMethod(n, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                    if (m == null) continue;
                    try { h.Patch(m, prefix: pre, postfix: n.StartsWith("End") ? postE : postB); } catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Płynność " + t.Name + "." + n + ": " + e.Message); }
                }
            }
            var lu = AccessTools.Method(typeof(RenderManager), "LateUpdate");
            if (lu != null) h.Patch(lu, prefix: new HarmonyMethod(typeof(Plynnosc), nameof(LatePrzed)), postfix: new HarmonyMethod(typeof(Plynnosc), nameof(LatePo)));
        }

        static int Indeks(object o, bool koniec)
        {
            var t = o.GetType();
            if (!indeks.TryGetValue(t, out int i))
            {
                i = nazwy.Count; if (i >= 32) return -1;
                indeks[t] = i; nazwy.Add(t.Name.Replace("Manager", ""));
            }
            return koniec ? i + 32 : i;
        }

        static void Przed(out long __state) { __state = Stopwatch.GetTimestamp(); }

        // Bez __originalMethod (globalna blokada Mono przy każdym wywołaniu) – osobne postfiksy dla Begin i End.
        static void PoBegin(object __instance, long __state) { Zapisz(__instance, __state, false); }
        static void PoEnd(object __instance, long __state) { Zapisz(__instance, __state, true); }

        static void Zapisz(object o, long start, bool koniec)
        {
            if (System.Threading.Thread.CurrentThread.ManagedThreadId != watekGlowny) return;
            int i = Indeks(o, koniec);
            if (i >= 0) wKlatce[i] += Stopwatch.GetTimestamp() - start;
        }

        static void LatePrzed(out long __state)
        {
            if (watekGlowny < 0) watekGlowny = System.Threading.Thread.CurrentThread.ManagedThreadId;
            __state = Stopwatch.GetTimestamp();
        }

        static void LatePo(long __state) { lateWKlatce += Stopwatch.GetTimestamp() - __state; }

        // Wołane co klatkę z Podglad.Update (pewne miejsce na wątku głównym) – liczy klatkę i co 10 s zapisuje wynik.
        internal static void Klatka()
        {
            if (!Wlaczone) return;
            if (watekGlowny < 0) watekGlowny = System.Threading.Thread.CurrentThread.ManagedThreadId;
            long teraz = Stopwatch.GetTimestamp();
            if (ostatniKoniec == 0) { ostatniKoniec = teraz; startOkna = teraz; Array.Clear(wKlatce, 0, 64); lateWKlatce = 0; return; }
            long klatka = teraz - ostatniKoniec; ostatniKoniec = teraz;
            bool wolna = klatka > Stopwatch.Frequency / 20;
            klatek++; sumaKlatek += klatka; sumaLate += lateWKlatce;
            // co sekundę: FPS / najdłuższa klatka ms / LateUpdate ms śr.; „!” = okno gry bez fokusu w tej sekundzie
            if (startSek == 0) startSek = teraz;
            klatekSek++; if (klatka > maxSek) maxSek = klatka; lateSek += lateWKlatce;
            if (!UnityEngine.Application.isFocused) fokusSek = false;
            if (teraz - startSek >= Stopwatch.Frequency)
            {
                double fs = Stopwatch.Frequency / 1000.0;
                sekundy.AppendFormat(" {0:F0}/{1:F0}/{2:F1}{3}", klatekSek * Stopwatch.Frequency / (double)(teraz - startSek), maxSek / fs, lateSek / fs / klatekSek, fokusSek ? "" : "!");
                startSek = teraz; klatekSek = 0; maxSek = 0; lateSek = 0; fokusSek = true;
            }
            if (wolna) { wolnych++; sumaKlatekWolne += klatka; sumaLateWolne += lateWKlatce; }
            for (int i = 0; i < 64; i++)
            {
                if (wKlatce[i] == 0) continue;
                suma[i] += wKlatce[i];
                if (wolna) sumaWolne[i] += wKlatce[i];
                wKlatce[i] = 0;
            }
            lateWKlatce = 0;
            if (teraz - startOkna < Stopwatch.Frequency * 10) return;
            Loguj();
            startOkna = teraz;
        }

        static void Loguj()
        {
            double f = Stopwatch.Frequency / 1000.0;
            var sb = new StringBuilder();
            sb.AppendFormat("[Watki] płynność: klatek {0}, klatka śr. {1:F1} ms, przygotowanie rysowania (LateUpdate) {2:F1} ms, reszta (Unity rysuje/karta/UI/mody) {3:F1} ms;",
                klatek, sumaKlatek / f / Math.Max(1, klatek), sumaLate / f / Math.Max(1, klatek), (sumaKlatek - sumaLate) / f / Math.Max(1, klatek));
            Dodaj(sb, suma, klatek, f);
            if (wolnych > 0)
            {
                sb.AppendFormat(" || WOLNE klatki (> 50 ms): {0}, śr. {1:F1} ms, LateUpdate {2:F1} ms, reszta {3:F1} ms;", wolnych,
                    sumaKlatekWolne / f / wolnych, sumaLateWolne / f / wolnych, (sumaKlatekWolne - sumaLateWolne) / f / wolnych);
                Dodaj(sb, sumaWolne, wolnych, f);
            }
            sb.Append(" || co sekundę FPS/maks. klatka ms/LateUpdate ms:").Append(sekundy.ToString()); sekundy.Length = 0;
            UnityEngine.Debug.Log(sb.ToString());
            Array.Clear(suma, 0, 64); Array.Clear(sumaWolne, 0, 64);
            klatek = wolnych = 0; sumaKlatek = sumaKlatekWolne = sumaLate = sumaLateWolne = 0;
        }

        static void Dodaj(StringBuilder sb, long[] s, int n, double f)
        {
            var l = new List<int>();
            for (int i = 0; i < 64; i++) if (s[i] > 0) l.Add(i);
            l.Sort((a, b) => s[b].CompareTo(s[a]));
            for (int k = 0; k < l.Count && k < 10; k++)
            {
                int i = l[k];
                sb.AppendFormat(" {0}{1} {2:F2};", i < nazwy.Count + 32 && (i & 31) < nazwy.Count ? nazwy[i & 31] : "?", i >= 32 ? ".End" : ".Begin", s[i] / f / Math.Max(1, n));
            }
        }
    }
}
