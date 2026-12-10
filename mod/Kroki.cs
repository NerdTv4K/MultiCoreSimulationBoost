using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Lekki pomiar (diagnostyka): ile ms na krok symulacji zabiera każdy menedżer symulacji (ISimulationManager.SimulationStep)
    // i cały krok. Około 20 odczytów zegara na krok. Co ~1800 kroków jeden wpis w output_log.
    internal static class Kroki
    {
        static Harmony h;
        static readonly Dictionary<MethodBase, int> indeks = new Dictionary<MethodBase, int>();
        static string[] nazwy = new string[0];
        static long[] suma = new long[0];
        static long sumaKroku, liczbaKrokow, startOkna;
        static uint klatkaStart;
        static int menedzerowN;

        internal static void Zaloz()
        {
            if (h != null) return;
            try
            {
                h = new Harmony(Latki.ID);   // ten sam właściciel co reszta moda – inaczej sprawdzanie zgodności uzna to za obcy mod
                var lista = new List<MethodInfo>();
                foreach (var t in typeof(SimulationManager).Assembly.GetTypes())
                {
                    if (t == null || t.IsAbstract || t.IsInterface || t.ContainsGenericParameters || !typeof(ISimulationManager).IsAssignableFrom(t)) continue;
                    var m = t.GetMethod("SimulationStepImpl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, new[] { typeof(int) }, null);
                    if (m != null && !m.IsAbstract) lista.Add(m);
                }
                // Menedżery symulacji dodane przez mody (zarejestrowane w SimulationManager.m_managers, spoza gry).
                try
                {
                    var wszystkie = new StringBuilder("[Watki] Kroki: zarejestrowane menedżery:");
                    var fl = AccessTools.Field(typeof(SimulationManager), "m_managers").GetValue(null);
                    var buf = (Array)fl.GetType().GetField("m_buffer").GetValue(fl);
                    int size = (int)fl.GetType().GetField("m_size").GetValue(fl);
                    for (int i = 0; i < size && i < buf.Length; i++)
                    {
                        var o = buf.GetValue(i);
                        if (o != null) wszystkie.Append(' ').Append(o.GetType().Assembly.GetName().Name).Append(':').Append(o.GetType().Name).Append(';');
                        if (o == null || o.GetType().Assembly == typeof(SimulationManager).Assembly) continue;
                        for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
                        {
                            if (t.ContainsGenericParameters || t.Assembly == typeof(SimulationManager).Assembly) break;
                            var m = t.GetMethod("SimulationStepImpl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, new[] { typeof(int) }, null)
                                 ?? t.GetMethod("SimulationStep", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, new[] { typeof(int) }, null);
                            if (m != null && !m.IsAbstract) { if (!lista.Contains(m)) lista.Add(m); break; }
                        }
                    }
                    UnityEngine.Debug.Log(wszystkie.ToString());
                }
                catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Kroki: menedżery modów: " + e.Message); }
                int menedzerow = lista.Count;
                menedzerowN = menedzerow;
                // Rozszerzenia wątków modów (IThreadingExtension) – wołane w kroku symulacji poza menedżerami.
                var ext = typeof(ICities.IThreadingExtension);
                string[] metody = { "OnBeforeSimulationTick", "OnBeforeSimulationFrame", "OnAfterSimulationFrame", "OnAfterSimulationTick" };
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type[] typy;
                    try { typy = a.GetTypes(); } catch (ReflectionTypeLoadException e) { typy = e.Types; } catch { continue; }
                    foreach (var t in typy)
                    {
                        if (t == null || t.IsAbstract || t.IsInterface || t.ContainsGenericParameters || !ext.IsAssignableFrom(t)) continue;
                        foreach (var nm in metody)
                        {
                            var m = t.GetMethod(nm, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                            if (m != null && !m.IsAbstract && m.GetMethodBody() != null && m.GetMethodBody().GetILAsByteArray().Length > 2) lista.Add(m);
                        }
                    }
                }
                int modow = lista.Count;
                // Reszta kroku poza menedżerami: zadania z kolejki (AsyncTaskBase.Execute), teren, wywołania rozszerzeń (razem).
                foreach (var nm in metody) { var m = AccessTools.Method(typeof(ThreadingWrapper), nm); if (m != null) lista.Add(m); }
                foreach (var nm in new[] { "BeginUpdateArea", "EndUpdateArea" }) { var m = AccessTools.Method(typeof(TerrainModify), nm); if (m != null) lista.Add(m); }
                nazwy = new string[lista.Count];
                suma = new long[lista.Count];
                zagniezdzone = new bool[lista.Count];
                for (int i = menedzerow; i < modow; i++) zagniezdzone[i] = true;
                var pre = new HarmonyMethod(typeof(Kroki), nameof(Przed)) { priority = 1000 };
                var post = new HarmonyMethod(typeof(Kroki), nameof(Po)) { priority = -1000 };
                for (int i = 0; i < lista.Count; i++)
                {
                    indeks[lista[i]] = i;
                    nazwy[i] = i < menedzerow || i >= modow ? lista[i].DeclaringType.Name + (i >= modow ? "." + lista[i].Name : "")
                        + (i < menedzerow && lista[i].DeclaringType.Assembly != typeof(SimulationManager).Assembly ? "(" + lista[i].DeclaringType.Assembly.GetName().Name + ")" : "")
                        : "mod " + lista[i].DeclaringType.Assembly.GetName().Name + ":" + lista[i].DeclaringType.Name + "." + lista[i].Name.Replace("OnBeforeSimulation", "Przed").Replace("OnAfterSimulation", "Po");
                    try { h.Patch(lista[i], prefix: pre, postfix: post); } catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Kroki: " + nazwy[i] + ": " + e.Message); }
                }
                // Cała pętla menedżerów (od końca OnBeforeSimulationFrame do początku OnAfterSimulationFrame).
                h.Patch(AccessTools.Method(typeof(ThreadingWrapper), "OnBeforeSimulationFrame"), postfix: new HarmonyMethod(typeof(Kroki), nameof(PetlaStart)) { priority = Priority.Last });
                h.Patch(AccessTools.Method(typeof(ThreadingWrapper), "OnAfterSimulationFrame"), prefix: new HarmonyMethod(typeof(Kroki), nameof(PetlaKoniec)) { priority = Priority.First + 2 });
                foreach (var t in typeof(AsyncTaskBase).Assembly.GetTypes())
                {
                    if (t == null || t.IsAbstract || t.ContainsGenericParameters || !typeof(AsyncTaskBase).IsAssignableFrom(t)) continue;
                    var m = t.GetMethod("Execute", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (m == null || m.IsAbstract) continue;
                    try { h.Patch(m, prefix: pre, postfix: new HarmonyMethod(typeof(Kroki), nameof(ZadaniePo)) { priority = Priority.Last }); }
                    catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Kroki: " + t.Name + ".Execute: " + e.Message); }
                }
                h.Patch(AccessTools.Method(typeof(SimulationManager), "SimulationStep"),
                    prefix: new HarmonyMethod(typeof(Kroki), nameof(KrokPrzed)) { priority = 1000 },
                    postfix: new HarmonyMethod(typeof(Kroki), nameof(KrokPo)) { priority = -1000 });
                try
                {
                    var info = Harmony.GetPatchInfo(AccessTools.Method(typeof(SimulationManager), "SimulationStep"));
                    if (info != null)
                    {
                        var s = new StringBuilder("[Watki] Kroki: łatki na SimulationManager.SimulationStep:");
                        foreach (var p in info.Prefixes) s.Append(" pre ").Append(p.owner).Append(':').Append(p.PatchMethod.DeclaringType.Name).Append('.').Append(p.PatchMethod.Name).Append(';');
                        foreach (var p in info.Postfixes) s.Append(" post ").Append(p.owner).Append(':').Append(p.PatchMethod.DeclaringType.Name).Append('.').Append(p.PatchMethod.Name).Append(';');
                        foreach (var p in info.Transpilers) s.Append(" trans ").Append(p.owner).Append(';');
                        UnityEngine.Debug.Log(s.ToString());
                    }
                }
                catch { }
                startOkna = Stopwatch.GetTimestamp(); klatkaStart = SimulationManager.instance.m_currentFrameIndex;
                UnityEngine.Debug.Log("[Watki] Kroki: mierzonych menedżerów " + menedzerow + ", metod rozszerzeń modów " + (lista.Count - menedzerow));
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Kroki: " + e.Message); }
        }

        static void Przed(out long __state) => __state = Stopwatch.GetTimestamp();

        static bool[] zagniezdzone = new bool[0];
        [ThreadStatic] static bool wKroku;
        static readonly Dictionary<string, long> zadania = new Dictionary<string, long>();
        static long sumaZadan, tPetli, sumaPetli;
        static void PetlaStart() { if (wKroku) tPetli = Stopwatch.GetTimestamp(); }
        static void PetlaKoniec() { if (wKroku && tPetli != 0) { sumaPetli += Stopwatch.GetTimestamp() - tPetli; tPetli = 0; } }
        static readonly FieldInfo fAkcja = AccessTools.Field(typeof(AsyncAction), "m_Action");

        static void ZadaniePo(long __state, AsyncTaskBase __instance)
        {
            if (!wKroku) return;
            long d = Stopwatch.GetTimestamp() - __state;
            sumaZadan += d;
            string k = __instance?.name ?? "?";
            try
            {
                if (__instance is AsyncAction && fAkcja != null)
                {
                    var del = fAkcja.GetValue(__instance) as Delegate;
                    if (del != null) k = del.Method.DeclaringType?.Assembly.GetName().Name + ":" + del.Method.DeclaringType?.Name + "." + del.Method.Name;
                }
            }
            catch { }
            zadania.TryGetValue(k, out long v); zadania[k] = v + d;
        }

        static void Po(long __state, MethodBase __originalMethod)
        {
            if (!wKroku) return;
            if (indeks.TryGetValue(__originalMethod, out int i)) suma[i] += Stopwatch.GetTimestamp() - __state;
        }

        static void KrokPrzed(out long __state) { wKroku = true; __state = Stopwatch.GetTimestamp(); }

        // Najdłuższy pojedynczy krok w okresie (przycinki): ile trwał, numer klatki w cyklu 256 i co go zjadło.
        static long[] przedKrokiem = new long[0];
        static long maksKrok, maksSumaZadan, przedZadania; static int maksKlatka, ileDlugich; static string maksCo = "";
        static int gcStart = -1;

        static void KrokPo(long __state)
        {
            long dl = Stopwatch.GetTimestamp() - __state;
            sumaKroku += dl;
            wKroku = false;
            ++liczbaKrokow;
            if (przedKrokiem.Length != suma.Length) przedKrokiem = new long[suma.Length];
            if (dl > Stopwatch.Frequency / 50) ileDlugich++;   // > 20 ms
            if (dl > Stopwatch.Frequency * 35 / 1000) Teren.OstatniDlugiKrok = Stopwatch.GetTimestamp();
            if (dl > maksKrok)
            {
                maksKrok = dl; maksKlatka = (int)(SimulationManager.instance.m_currentFrameIndex & 0xFF);
                maksSumaZadan = sumaZadan - przedZadania;
                var lista = new List<KeyValuePair<int, long>>();
                for (int i = 0; i < suma.Length; i++) if (!zagniezdzone[i]) lista.Add(new KeyValuePair<int, long>(i, suma[i] - przedKrokiem[i]));
                lista.Sort((a, b) => b.Value.CompareTo(a.Value));
                var s = new StringBuilder();
                double ff = Stopwatch.Frequency / 1000.0;
                for (int i = 0; i < lista.Count && i < 5; i++) s.AppendFormat(" {0} {1:F1};", nazwy[lista[i].Key], lista[i].Value / ff);
                maksCo = s.ToString();
            }
            Array.Copy(suma, przedKrokiem, suma.Length); przedZadania = sumaZadan;
            uint kl = SimulationManager.instance.m_currentFrameIndex;
            if (kl - klatkaStart < 1800) return;
            double f = Stopwatch.Frequency / 1000.0, n = kl - klatkaStart;
            double sek = (Stopwatch.GetTimestamp() - startOkna) / (double)Stopwatch.Frequency;
            var kol = new List<int>();
            for (int i = 0; i < suma.Length; i++) kol.Add(i);
            kol.Sort((a, b) => suma[b].CompareTo(suma[a]));
            double zm = 0;
            var sb = new StringBuilder();
            sb.AppendFormat("[Watki] Kroki/klatkę: wywołań {2:F0}, klatek/s {1:F0}, czas na klatkę {0:F2} ms; menedżery:", sumaKroku / f / n, n / Math.Max(0.001, sek), liczbaKrokow);
            foreach (int i in kol)
            {
                double ms = suma[i] / f / n;
                if (!zagniezdzone[i]) zm += ms;
                if (ms >= 0.05) sb.AppendFormat(" {0} {1:F2};", nazwy[i], ms);
            }
            double zad = sumaZadan / f / n;
            sb.AppendFormat(" | zadania z kolejki {0:F2} ms:", zad);
            var lz = new List<KeyValuePair<string, long>>(zadania);
            lz.Sort((a, b) => b.Value.CompareTo(a.Value));
            for (int i = 0; i < lz.Count && i < 8; i++) sb.AppendFormat(" {0} {1:F2};", lz[i].Key, lz[i].Value / f / n);
            sb.AppendFormat(" | reszta niezmierzona {0:F2} ms", sumaKroku / f / n - zm - zad);
            double sm = 0;
            for (int i = 0; i < menedzerowN; i++) sm += suma[i] / f / n;
            sb.AppendFormat(" | pętla menedżerów razem {0:F2} ms (suma menedżerów {1:F2})", sumaPetli / f / n, sm);
            sumaPetli = 0;
            zadania.Clear(); sumaZadan = 0;
            if (PojazdyRownolegle.ProbaPetli && PojazdyRownolegle.PetlaDozwolona)
            {
                sb.Append(" | PRÓBA pusta pętla: " + (PojazdyRownolegle.PomijajPetleGry ? "POMIJANA" : "gry"));
                PojazdyRownolegle.PomijajPetleGry = !PojazdyRownolegle.PomijajPetleGry;
            }
            if (PojazdyRownolegle.ProbaTlumu)
            {
                sb.Append(" | PRÓBA tłum: " + (PojazdyRownolegle.RozpraszajTlum ? "ROZPROSZONY" : "w kaflu") + " (kafli z tłumem " + PojazdyRownolegle.StatTlum + ")");
                PojazdyRownolegle.StatTlum = 0;
                PojazdyRownolegle.RozpraszajTlum = !PojazdyRownolegle.RozpraszajTlum;
            }
            if (PojazdyRownolegle.ProbaRdzeni && Podglad.MaskaP != 0)
            {
                sb.Append(" | PRÓBA rdzenie: " + (PojazdyRownolegle.TrybRdzeni == 1 ? "TYLKO P" : "wszystkie"));
                PojazdyRownolegle.TrybRdzeni = 1 - PojazdyRownolegle.TrybRdzeni;
            }
            if (PojazdyRownolegle.ProbaMmb && PojazdyRownolegle.MmbDozwolone)
            {
                sb.Append(" | PRÓBA MMB: " + (PojazdyRownolegle.SzybkieMmb ? "BUDYNEK" : "wspólna"));
                PojazdyRownolegle.SzybkieMmb = !PojazdyRownolegle.SzybkieMmb;
            }
            if (PojazdyRownolegle.ProbaOfert && PojazdyRownolegle.OfertyDozwolone)
            {
                sb.Append(" | PRÓBA oferty: " + (PojazdyRownolegle.SzybkieOferty ? "TOWAR" : "wspólna"));
                PojazdyRownolegle.SzybkieOferty = !PojazdyRownolegle.SzybkieOferty;
            }
            if (PojazdyRownolegle.ProbaLimitu)
            {
                double cpu = Podglad.ProcesSumaN > 0 ? Podglad.ProcesSumaStat / Podglad.ProcesSumaN / 100.0 : 0;
                Podglad.ProcesSumaStat = 0; Podglad.ProcesSumaN = 0;
                sb.Append(" | PRÓBA robotników: " + (PojazdyRownolegle.LimitRobotnikow < 64 ? "LIMIT " + PojazdyRownolegle.LimitRobotnikow : "wszyscy") +
                    string.Format(", cała gra {0:F1} wątku", cpu));
                PojazdyRownolegle.LimitRobotnikow = PojazdyRownolegle.LimitRobotnikow < 64 ? 64 : PojazdyRownolegle.LimitProby;
            }
            if (PojazdyRownolegle.ProbaLaczenia)
            {
                sb.Append(" | PRÓBA rundy: " + (PojazdyRownolegle.LaczRundy ? "ŁĄCZONE" : "osobno"));
                PojazdyRownolegle.LaczRundy = !PojazdyRownolegle.LaczRundy;
            }
            UnityEngine.Debug.Log(sb.ToString());
            int gc = GC.CollectionCount(0);
            UnityEngine.Debug.Log(string.Format("[Watki] najdłuższy krok: {0:F1} ms (klatka {1}/256, kroków > 20 ms: {2}, GC w okresie: {3}, zadania {4:F1} ms):{5}",
                maksKrok / f, maksKlatka, ileDlugich, gcStart < 0 ? 0 : gc - gcStart, maksSumaZadan / f, maksCo));
            Teren.Loguj(n);
            gcStart = gc; maksKrok = 0; ileDlugich = 0; maksCo = "";
            Array.Clear(przedKrokiem, 0, przedKrokiem.Length); przedZadania = 0;
            Array.Clear(suma, 0, suma.Length);
            sumaKroku = 0; liczbaKrokow = 0; startOkna = Stopwatch.GetTimestamp(); klatkaStart = kl;
        }
    }
}
