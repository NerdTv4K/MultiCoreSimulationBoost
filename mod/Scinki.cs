using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using ColossalFramework;
using HarmonyLib;
using ICities;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Watki
{
    // Rejestrator ścinek (diagnostyka): mierzy czas metod Update/LateUpdate/OnGUI wszystkich MonoBehaviour (gra + mody),
    // rozszerzeń wątków modów i kroków menedżerów symulacji. Każdą klatkę obrazu > ProgKlatki ms i każdy krok symulacji
    // > ProgKroku ms zapisuje do output_log z rozbiciem na winowajców. Osobny wątek-strażnik wykrywa zatrzymania
    // całego procesu (odśmiecanie zatrzymuje wszystkie wątki) – wtedy wiadomo, ile z klatki zjadło GC.
    internal static class Scinki
    {
        // Tryb dewelopera: plik Watki_pomiary.txt w folderze danych gry (localApplicationData) – pomiary bez klikania w opcjach.
        // Bez sztywnych ścieżek; u graczy pliku nie ma, więc rejestrator jest wyłączony.
        internal static readonly bool TrybDewelopera = PlikDewelopera();
        internal static bool Wlaczone = TrybDewelopera;

        static bool PlikDewelopera()
        {
            try { return System.IO.File.Exists(System.IO.Path.Combine(ColossalFramework.IO.DataLocation.localApplicationData, "Watki_pomiary.txt")); }
            catch { return false; }
        }
        const string ID = "nerdtv.watki.scinki";
        const float ProgKlatki = 50f, ProgKroku = 150f;

        static Harmony h;
        static int watekGlowny, watekSym = -1;
        static readonly double msNaTik = 1000.0 / Stopwatch.Frequency;

        // Dane wątku głównego (tylko on je dotyka).
        static readonly Dictionary<MethodBase, long> klatka = new Dictionary<MethodBase, long>();
        static readonly Dictionary<MethodBase, double> sumaScinek = new Dictionary<MethodBase, double>();
        // Dane wątku symulacji.
        static readonly Dictionary<MethodBase, long> krok = new Dictionary<MethodBase, long>();
        static readonly Dictionary<MethodBase, double> sumaKrokow = new Dictionary<MethodBase, double>();
        static long krokStart;
        internal static int ScinekSym, ScinekKlatek, ScinekGc, ScinekPauza;

        internal struct Pomiar { public long T, M; }

        // Pamięć: zgrubny przyrost sterty (GetTotalMemory) w trakcie metody, na każdym wątku. Inne wątki dokładają tło
        // proporcjonalne do czasu – dlatego w podsumowaniu liczy się nadmiar ponad średnie tempo całej gry.
        internal sealed class Pam { public double Ms, Mb; public long Wywolan; }
        static readonly Dictionary<MethodBase, Pam> pamiec = new Dictionary<MethodBase, Pam>();
        static long pamOstatnio; static int pamGc; static double pamSuma, pamCzas; static long pamStart;

        static void Przed(out Pomiar __state)
        {
            __state.M = GC.GetTotalMemory(false);
            __state.T = Stopwatch.GetTimestamp();
        }

        static void Po(Pomiar __state, MethodBase __originalMethod)
        {
            long d = Stopwatch.GetTimestamp() - __state.T;
            long dm = GC.GetTotalMemory(false) - __state.M;
            if (dm < 0) dm = 0;   // w środku było odśmiecanie
            lock (pamiec)
            {
                if (!pamiec.TryGetValue(__originalMethod, out var p)) pamiec[__originalMethod] = p = new Pam();
                p.Ms += d * msNaTik; p.Mb += dm / 1048576.0; p.Wywolan++;
            }
            PoCzas(d, __originalMethod);
        }

        static void PoCzas(long d, MethodBase __originalMethod)
        {
            int t = Thread.CurrentThread.ManagedThreadId;
            Dictionary<MethodBase, long> s = t == watekGlowny ? klatka : t == watekSym ? krok : null;
            if (s == null) return;
            s.TryGetValue(__originalMethod, out long v);
            s[__originalMethod] = v + d;
        }

        static readonly Dictionary<MethodBase, long> wszystkieKroki = new Dictionary<MethodBase, long>();
        static bool wypelnienieZalogowane;
        static int Dlugie60, Dlugie100;
        static readonly double[] C16Ms = new double[4], C4kMs = new double[4];
        static readonly int[] C16N = new int[4], C4kN = new int[4];
        internal static readonly double[] CwiartkaMs = new double[4];
        internal static readonly int[] CwiartkaN = new int[4];

        static void KrokPrzed()
        {
            watekSym = Thread.CurrentThread.ManagedThreadId;
            krok.Clear();
            krokStart = Stopwatch.GetTimestamp();
        }

        static void KrokPo()
        {
            long koniec = Stopwatch.GetTimestamp();
            double ms = (koniec - krokStart) * msNaTik;
            // Równomierność: średni czas kroku w ćwiartkach cyklu 256 klatek (porcje budynków/mieszkańców).
            int cw = (int)((Singleton<SimulationManager>.instance.m_currentFrameIndex & 255) >> 6);
            CwiartkaMs[cw] += ms; CwiartkaN[cw]++;
            uint fr = Singleton<SimulationManager>.instance.m_currentFrameIndex;
            C16Ms[(fr & 15) >> 2] += ms; C16N[(fr & 15) >> 2]++;
            if (ms > 60) Dlugie60++; if (ms > 100) Dlugie100++;
            C4kMs[(fr & 4095) >> 10] += ms; C4kN[(fr & 4095) >> 10]++;
            lock (wszystkieKroki) foreach (var kv in krok) { wszystkieKroki.TryGetValue(kv.Key, out long v); wszystkieKroki[kv.Key] = v + kv.Value; }
            if (ms < ProgKroku) return;
            ScinekSym++;
            double pauza = Pauzy(krokStart, koniec);
            var sb = new StringBuilder();
            sb.AppendFormat("[Watki] ścinka symulacji: krok {0:F0} ms (klatka sym. {1}, pauza procesu/GC {2:F0} ms):",
                ms, Singleton<SimulationManager>.instance.m_currentFrameIndex & 255, pauza);
            foreach (var kv in krok.OrderByDescending(k => k.Value).Take(8))
            {
                double m = kv.Value * msNaTik;
                sb.AppendFormat(" {0} {1:F1};", Nazwa(kv.Key), m);
                lock (sumaKrokow) { sumaKrokow.TryGetValue(kv.Key, out double v); sumaKrokow[kv.Key] = v + m; }
            }
            Debug.Log(sb.ToString());
        }

        static readonly string[] MetodyUnity = { "Update", "LateUpdate", "FixedUpdate", "OnGUI", "OnPreCull", "OnPreRender", "OnPostRender", "OnRenderObject", "OnRenderImage",
            "FpsBoosterUpdate", "FpsBoosterLateUpdate", "FpsBoosterFixedUpdate", "UpdateComponents", "LateUpdateComponents", "UpdateInput", "OnRebuildRenderData", "RenderComponent" };
        static readonly string[] MetodyRozszerzen = { "OnUpdate", "OnBeforeSimulationTick", "OnAfterSimulationTick", "OnBeforeSimulationFrame", "OnAfterSimulationFrame" };
        static readonly string[] MetodyRenderu = { "BeginRenderingImpl", "EndRenderingImpl", "BeginOverlayImpl", "EndOverlayImpl", "UndergroundOverlayImpl", "LateUpdateData", "UpdateData" };

        internal static void Wlacz()
        {
            if (!Wlaczone || h != null) return;
            watekGlowny = Thread.CurrentThread.ManagedThreadId;
            h = new Harmony(ID);
            var przed = new HarmonyMethod(typeof(Scinki), nameof(Przed)) { priority = Priority.First };
            var po = new HarmonyMethod(typeof(Scinki), nameof(Po)) { priority = Priority.Last };
            h.Patch(AccessTools.Method(typeof(SimulationManager), "SimulationStep"),
                prefix: new HarmonyMethod(typeof(Scinki), nameof(KrokPrzed)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(Scinki), nameof(KrokPo)) { priority = Priority.Last });

            int n = 0, bledy = 0;
            const BindingFlags W = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string an = asm.GetName().Name;
                if (an.StartsWith("UnityEngine") || an.StartsWith("System") || an == "mscorlib" || an.StartsWith("Mono.") || an.Contains("Harmony")) continue;
                Type[] typy;
                try { typy = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { typy = e.Types; } catch { continue; }
                foreach (var t in typy)
                {
                    if (t == null || t.ContainsGenericParameters || t == typeof(Scinki)) continue;
                    string[] nazwy;
                    try
                    {
                        if (typeof(MonoBehaviour).IsAssignableFrom(t)) nazwy = MetodyUnity;
                        else if (typeof(IThreadingExtension).IsAssignableFrom(t)) nazwy = MetodyRozszerzen;
                        else nazwy = null;
                    }
                    catch { continue; }
                    var lista = new List<MethodInfo>();
                    try
                    {
                        foreach (var m in t.GetMethods(W))
                        {
                            if (m.IsAbstract || m.ContainsGenericParameters || (m.Attributes & MethodAttributes.PinvokeImpl) != 0 ||
                                (m.GetMethodImplementationFlags() & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0) continue;
                            bool sym = m.Name == "SimulationStepImpl" || (m.Name == "SimulationStep" && typeof(ISimulationManager).IsAssignableFrom(t));
                            if (sym || (nazwy != null && Array.IndexOf(nazwy, m.Name) >= 0) ||
                                (typeof(IRenderableManager).IsAssignableFrom(t) && Array.IndexOf(MetodyRenderu, m.Name) >= 0))
                                lista.Add(m);
                        }
                    }
                    catch { continue; }
                    foreach (var m in lista)
                    {
                        try { h.Patch(m, prefix: przed, postfix: po); n++; }
                        catch { bledy++; }
                    }
                }
            }
            // Dodatkowo (pamięć/czas na dowolnym wątku): wyszukiwanie tras, tworzenie pojazdów i ludzi, przybysze z zewnątrz.
            var typy2 = new[] { typeof(PathFind), typeof(VehicleManager), typeof(CitizenManager), typeof(CitizenManager), typeof(OutsideConnectionAI),
                typeof(PathManager), typeof(TransferManager), typeof(TransferManager) };
            var nazwy2 = new[] { "PathFindImplementation", "CreateVehicle", "CreateCitizenInstance", "CreateCitizen", "StartConnectionTransferImpl",
                "CreatePath", "AddIncomingOffer", "AddOutgoingOffer" };
            // Interfejs (tylko wątek główny): skąd śmieci w UIView.LateUpdate/Render.
            var ui = new[] { "ColossalFramework.UI.UIView:Render", "ColossalFramework.UI.UIView:GatherMaterials", "ColossalFramework.UI.UIView:CompileMasterBuffer",
                "ColossalFramework.UI.UIView:GetDrawCallBuffer", "ColossalFramework.UI.UIView:ResetDrawCalls", "ColossalFramework.UI.UIView:UpdateRenderOrder",
                "ColossalFramework.UI.UIView:GetTopLevelComponents", "ColossalFramework.UI.UIView:ProcessRenderData", "ColossalFramework.UI.UIView:UpdateRenderSettings",
                "ColossalFramework.UI.UIComponent:Render", "ColossalFramework.UI.UIComponent:GetBounds", "ColossalFramework.UI.UIRenderData:Merge",
                "ColossalFramework.UI.UIRenderData:ApplyTransform", "ColossalFramework.UI.UIView:LateUpdate", "ColossalFramework.UI.UIView:Update" };
            var asmUi = typeof(ColossalFramework.UI.UIView).Assembly;
            foreach (var s in ui)
            {
                var cz = s.Split(':');
                var typ = asmUi.GetType(cz[0]);
                if (typ == null) continue;
                foreach (var m in typ.GetMethods(W))
                    if (m.Name == cz[1] && !m.IsAbstract && !m.ContainsGenericParameters)
                        try { h.Patch(m, prefix: przed, postfix: po); n++; } catch { bledy++; }
            }
            // Rysowanie miasta w RenderManager.LateUpdate (u graczy z FPS Booster – pod jego nazwą): co w środku zjada klatkę.
            var asmGra = typeof(RenderManager).Assembly;
            // 09.12: bez RenderGroup.Render/MegaRenderGroup.Render/UpdateBuildingColors – wołane setki razy na klatkę, sam pomiar zjadał FPS.
            foreach (var s in new[] { "RenderManager:UpdateColorMap", "RenderManager:UpdateCameraInfo", "InfoManager:UpdateInfoMode" })
            {
                var cz = s.Split(':');
                var typ = asmGra.GetType(cz[0]);
                if (typ == null) continue;
                foreach (var m in typ.GetMethods(W))
                    if (m.Name == cz[1] && !m.IsAbstract && !m.ContainsGenericParameters)
                        try { h.Patch(m, prefix: przed, postfix: po); n++; } catch { bledy++; }
            }
            foreach (var typ in asmUi.GetTypes())
                if (typ.Name == "ClipRegion")
                    foreach (var m in typ.GetMethods(W))
                        if (!m.IsAbstract && !m.ContainsGenericParameters && (m.Name == "PerformClipping" || m.Name == "Obtain" || m.Name.StartsWith("Clip")))
                            try { h.Patch(m, prefix: przed, postfix: po); n++; } catch { bledy++; }
            // Pula UIRenderData: kto bierze z pustej puli (nowy obiekt = śmieci) i kto oddaje.
            try
            {
                var typRd = typeof(ColossalFramework.UI.UIRenderData);
                polePuli = typRd.GetField("m_Pool", BindingFlags.Static | BindingFlags.NonPublic);
                h.Patch(typRd.GetMethod("Obtain", BindingFlags.Static | BindingFlags.Public, null, Type.EmptyTypes, null),
                    prefix: new HarmonyMethod(typeof(Scinki), nameof(ObtainPrefix)));
                h.Patch(typRd.GetMethod("Release", BindingFlags.Instance | BindingFlags.Public),
                    prefix: new HarmonyMethod(typeof(Scinki), nameof(ReleasePrefix)));
            }
            catch (Exception e) { Debug.Log("[Watki] pula UIRenderData: " + e.Message); }
            // Wyłączone: GetTotalMemory bierze blokadę GC – na 18 wątkach roboczych krok pojazdów rósł z ~2 do ~9 ms.
            if (false)
            for (int k = 0; k < typy2.Length; k++)
                foreach (var m in typy2[k].GetMethods(W))
                    if (m.Name == nazwy2[k] && !m.IsAbstract)
                        try { h.Patch(m, prefix: przed, postfix: po); n++; } catch { bledy++; }
            Debug.Log("[Watki] Rejestrator ścinek: mierzonych metod " + n + ", nieudanych " + bledy);
            Straznik.Start();
        }

        static FieldInfo polePuli;
        static readonly Dictionary<string, int> pulaNowe = new Dictionary<string, int>(), pulaOddane = new Dictionary<string, int>();
        static int pulaObtain;

        static string Wolajacy(int poziom)
        {
            var m = new StackFrame(poziom, false).GetMethod();
            return m == null ? "?" : m.DeclaringType?.Name + "." + m.Name;
        }

        static void ObtainPrefix()
        {
            if (Thread.CurrentThread.ManagedThreadId != watekGlowny) return;
            pulaObtain++;
            var q = polePuli?.GetValue(null) as System.Collections.ICollection;
            if (q != null && q.Count > 0) return;
            string w = Wolajacy(3) + " <- " + Wolajacy(4);
            pulaNowe.TryGetValue(w, out int v); pulaNowe[w] = v + 1;
        }

        static void ReleasePrefix()
        {
            if (Thread.CurrentThread.ManagedThreadId != watekGlowny) return;
            string w = Wolajacy(3);
            pulaOddane.TryGetValue(w, out int v); pulaOddane[w] = v + 1;
        }

        static void LogujPule()
        {
            if (pulaObtain == 0) return;
            var sb = new StringBuilder("[Watki] pula UIRenderData/min: wzięć " + pulaObtain + "; NOWE (pusta pula):");
            foreach (var kv in pulaNowe.OrderByDescending(k => k.Value).Take(8)) sb.AppendFormat(" {0} {1};", kv.Key, kv.Value);
            sb.Append(" | ODDANE:");
            foreach (var kv in pulaOddane.OrderByDescending(k => k.Value).Take(8)) sb.AppendFormat(" {0} {1};", kv.Key, kv.Value);
            var q = polePuli?.GetValue(null) as System.Collections.ICollection;
            sb.Append(" | w puli teraz " + (q?.Count ?? -1));
            Debug.Log(sb.ToString());
            pulaNowe.Clear(); pulaOddane.Clear(); pulaObtain = 0;
        }

        internal static void Wylacz()
        {
            Straznik.Stop();
            if (h != null) { h.UnpatchAll(ID); h = null; }
        }

        static string Nazwa(MethodBase m)
        {
            var t = m.DeclaringType;
            string a = t.Assembly.GetName().Name;
            return (a == "Assembly-CSharp" || a == "ColossalManaged" ? "" : a + ":") + t.Name + "." + m.Name;
        }

        // Wywoływane na końcu każdej klatki obrazu przez Rejestrator.
        static long poprzKoniec;
        static int gcPop;
        static int klatekPo;
        internal static void KoniecKlatki()
        {
            long teraz = Stopwatch.GetTimestamp();
            int gc = GC.CollectionCount(0);
            long mem = GC.GetTotalMemory(false);
            if (pamStart == 0) pamStart = teraz;
            else if (gc == pamGc && mem > pamOstatnio) pamSuma += (mem - pamOstatnio) / 1048576.0;
            pamOstatnio = mem; pamGc = gc;
            if (poprzKoniec != 0 && ++klatekPo > 30)
            {
                double ms = (teraz - poprzKoniec) * msNaTik;
                if (ms >= ProgKlatki)
                {
                    ScinekKlatek++;
                    double pauza = Pauzy(poprzKoniec, teraz);
                    if (gc != gcPop) ScinekGc++;
                    if (pauza > 0) ScinekPauza++;
                    double zmierzone = 0;
                    var sb = new StringBuilder();
                    foreach (var kv in klatka.OrderByDescending(k => k.Value).Take(10))
                    {
                        double m = kv.Value * msNaTik;
                        if (m < 0.5) break;
                        sb.AppendFormat(" {0} {1:F1};", Nazwa(kv.Key), m);
                        sumaScinek.TryGetValue(kv.Key, out double v); sumaScinek[kv.Key] = v + m;
                    }
                    foreach (var kv in klatka) zmierzone += kv.Value * msNaTik;
                    Debug.Log(string.Format("[Watki] ścinka obrazu {0:F0} ms: GC {1}, pauza procesu {2:F0} ms, suma mierzonych {3:F0} ms (część zagnieżdżona), dt Unity {4:F0} ms:{5}",
                        ms, gc - gcPop, pauza, zmierzone, Time.unscaledDeltaTime * 1000f, sb));
                }
            }
            gcPop = gc;
            poprzKoniec = teraz;
            klatka.Clear();
        }

        internal static void Podsumuj()
        {
            try { LogujPule(); } catch (Exception e) { Debug.Log("[Watki] pula: " + e.Message); }
            try { Debug.Log("[Watki] " + KoloryBudynkow.Statystyka()); } catch { }
            try { Debug.Log("[Watki] " + ListyPostaci.Statystyka()); } catch { }
            try { if (PojazdyRownolegle.pomiarPorazek) Debug.Log("[Watki] " + PomiarPorazek.Statystyka()); } catch { }
            try { if (PomiarAut.Aktywny) Debug.Log("[Watki] " + PomiarAut.Statystyka()); } catch { }
            try { ProfilObcych.Loguj(); } catch (Exception e) { Debug.Log("[Watki] profil łatek: " + e.Message); }
            Debug.Log(string.Format("[Watki] Krok symulacji wg ćwiartek cyklu (klatki 0-63 / 64-127 / 128-191 / 192-255): {0:F1} / {1:F1} / {2:F1} / {3:F1} ms",
                CwiartkaMs[0] / Math.Max(1, CwiartkaN[0]), CwiartkaMs[1] / Math.Max(1, CwiartkaN[1]), CwiartkaMs[2] / Math.Max(1, CwiartkaN[2]), CwiartkaMs[3] / Math.Max(1, CwiartkaN[3])));
            Debug.Log(string.Format("[Watki] Krok wg cyklu 16 klatek (pojazdy, postacie): {0:F1} / {1:F1} / {2:F1} / {3:F1} ms; wg cyklu 4096 (mieszkańcy): {4:F1} / {5:F1} / {6:F1} / {7:F1} ms",
                C16Ms[0] / Math.Max(1, C16N[0]), C16Ms[1] / Math.Max(1, C16N[1]), C16Ms[2] / Math.Max(1, C16N[2]), C16Ms[3] / Math.Max(1, C16N[3]),
                C4kMs[0] / Math.Max(1, C4kN[0]), C4kMs[1] / Math.Max(1, C4kN[1]), C4kMs[2] / Math.Max(1, C4kN[2]), C4kMs[3] / Math.Max(1, C4kN[3])));
            Array.Clear(C16Ms, 0, 4); Array.Clear(C16N, 0, 4);
            Array.Clear(C4kMs, 0, 4); Array.Clear(C4kN, 0, 4);
            Debug.Log("[Watki] Kroki symulacji dłuższe niż 60 ms: " + Dlugie60 + ", dłuższe niż 100 ms: " + Dlugie100 + " (na minutę)");
            Dlugie60 = Dlugie100 = 0;
            if (!wypelnienieZalogowane)
            {
                wypelnienieZalogowane = true;
                try
                {
                    var vm = Singleton<VehicleManager>.instance; var cm = Singleton<CitizenManager>.instance; var bmg = Singleton<BuildingManager>.instance;
                    int mv = 0, mi = 0, mc = 0, mu = 0, mb = 0;
                    for (int i = 0; i < vm.m_vehicles.m_buffer.Length; i++) if ((vm.m_vehicles.m_buffer[i].m_flags & Vehicle.Flags.Created) != 0) mv = i;
                    for (int i = 0; i < cm.m_instances.m_buffer.Length; i++) if ((cm.m_instances.m_buffer[i].m_flags & CitizenInstance.Flags.Created) != 0) mi = i;
                    for (int i = 0; i < cm.m_citizens.m_buffer.Length; i++) if ((cm.m_citizens.m_buffer[i].m_flags & Citizen.Flags.Created) != 0) mc = i;
                    for (int i = 0; i < cm.m_units.m_buffer.Length; i++) if ((cm.m_units.m_buffer[i].m_flags & CitizenUnit.Flags.Created) != 0) mu = i;
                    for (int i = 0; i < bmg.m_buildings.m_buffer.Length; i++) if ((bmg.m_buildings.m_buffer[i].m_flags & Building.Flags.Created) != 0) mb = i;
                    Debug.Log(string.Format("[Watki] Wypełnienie tablic (najwyższy numer / rozmiar): pojazdy {0}/{1}, postacie {2}/{3}, mieszkańcy {4}/{5}, gospodarstwa {6}/{7}, budynki {8}/{9}",
                        mv, vm.m_vehicles.m_size, mi, cm.m_instances.m_size, mc, cm.m_citizens.m_size, mu, cm.m_units.m_size, mb, bmg.m_buildings.m_size));
                }
                catch (Exception e) { Debug.Log("[Watki] Wypełnienie tablic: " + e.Message); }
            }
            int kroki = CwiartkaN[0] + CwiartkaN[1] + CwiartkaN[2] + CwiartkaN[3];
            Array.Clear(CwiartkaMs, 0, 4); Array.Clear(CwiartkaN, 0, 4);
            lock (wszystkieKroki)
            {
                if (kroki > 0)
                {
                    var sbk = new StringBuilder("[Watki] Krok symulacji – średnio na krok (ms, z zagnieżdżeniami):");
                    foreach (var kv in wszystkieKroki.OrderByDescending(k => k.Value).Take(14))
                        sbk.AppendFormat(" {0} {1:F2};", Nazwa(kv.Key), kv.Value * msNaTik / kroki);
                    Debug.Log(sbk.ToString());
                }
                wszystkieKroki.Clear();
            }
            var sb = new StringBuilder();
            sb.AppendFormat("[Watki] Podsumowanie ścinek: klatek obrazu > {0} ms: {1} (z GC: {2}, z pauzą procesu: {3}); kroków symulacji > {4} ms: {5}. Najczęstsi winowajcy obrazu:",
                ProgKlatki, ScinekKlatek, ScinekGc, ScinekPauza, ProgKroku, ScinekSym);
            foreach (var kv in sumaScinek.OrderByDescending(k => k.Value).Take(10)) sb.AppendFormat(" {0} {1:F0};", Nazwa(kv.Key), kv.Value);
            sb.Append(" | symulacji:");
            lock (sumaKrokow)
                foreach (var kv in sumaKrokow.OrderByDescending(k => k.Value).Take(10)) sb.AppendFormat(" {0} {1:F0};", Nazwa(kv.Key), kv.Value);
            sb.AppendFormat(" | pauzy procesu: {0}, łącznie {1:F0} ms, najdłuższa {2:F0} ms", Straznik.Liczba, Straznik.Suma, Straznik.Max);
            Debug.Log(sb.ToString());

            // Pamięć: tempo całej gry i metody z największym nadmiarem przydziałów ponad tło (tło = tempo × czas metody).
            double sek = (Stopwatch.GetTimestamp() - pamStart) * msNaTik / 1000.0;
            double tempo = sek > 0 ? pamSuma / sek : 0;   // MB/s
            var p2 = new StringBuilder();
            p2.AppendFormat("[Watki] Pamięć: gra przydziela {0:F1} MB/s (sterta {1:F0} MB, GC razem {2}). Najwięcej ponad tło [MB nadmiaru / MB / ms / wywołań]:",
                tempo, GC.GetTotalMemory(false) / 1048576.0, GC.CollectionCount(0));
            lock (pamiec)
            {
                foreach (var kv in pamiec.OrderByDescending(k => k.Value.Mb - k.Value.Ms / 1000.0 * tempo).Take(15))
                    p2.AppendFormat(" {0} {1:F1}/{2:F1}/{3:F0}/{4};", Nazwa(kv.Key), kv.Value.Mb - kv.Value.Ms / 1000.0 * tempo, kv.Value.Mb, kv.Value.Ms, kv.Value.Wywolan);
                pamiec.Clear();
            }
            pamSuma = 0; pamStart = Stopwatch.GetTimestamp();
            Debug.Log(p2.ToString());
        }

        // Suma pauz procesu (ms) zachodzących na przedział [od, do].
        static double Pauzy(long od, long doo)
        {
            double s = 0;
            var b = Straznik.Bufor;
            for (int i = 0; i < b.Length; i++)
            {
                var p = b[i];
                if (p.Koniec <= od || p.Start >= doo) continue;
                s += (Math.Min(p.Koniec, doo) - Math.Max(p.Start, od)) * msNaTik;
            }
            return s;
        }

        // Wątek-strażnik: śpi po 1 ms; przerwa > 25 ms oznacza zatrzymanie procesu (GC stop-the-world lub zamrożenie systemu).
        internal static class Straznik
        {
            internal struct Pauza { public long Start, Koniec; }
            internal static readonly Pauza[] Bufor = new Pauza[64];
            static int poz;
            internal static int Liczba; internal static double Suma, Max;
            static Thread w; static volatile bool stop;

            internal static void Start()
            {
                if (w != null) return;
                stop = false;
                w = new Thread(Petla) { IsBackground = true, Name = "Watki: straznik scinek", Priority = System.Threading.ThreadPriority.Highest };
                w.Start();
            }
            internal static void Stop() { stop = true; w = null; }

            static void Petla()
            {
                long prog = (long)(25 / msNaTik);
                long pop = Stopwatch.GetTimestamp();
                while (!stop)
                {
                    Thread.Sleep(1);
                    long t = Stopwatch.GetTimestamp();
                    if (t - pop > prog)
                    {
                        Bufor[poz] = new Pauza { Start = pop, Koniec = t };
                        poz = (poz + 1) % Bufor.Length;
                        double ms = (t - pop) * msNaTik;
                        Liczba++; Suma += ms; if (ms > Max) Max = ms;
                    }
                    pop = t;
                }
            }
        }
    }

    // Komponent zamykający klatkę (koniec klatki po wyrenderowaniu) i co minutę wypisujący podsumowanie.
    public sealed class Rejestrator : MonoBehaviour
    {
        float doPodsumowania = 60f;
        void Start() => StartCoroutine(Petla());
        IEnumerator Petla()
        {
            var k = new WaitForEndOfFrame();
            while (true)
            {
                yield return k;
                Scinki.KoniecKlatki();
                doPodsumowania -= Time.unscaledDeltaTime;
                if (doPodsumowania <= 0) { doPodsumowania = 60f; Scinki.Podsumuj(); }
            }
        }
    }
}

