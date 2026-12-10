using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace Watki
{
    // Diagnostyka (tymczasowa): przeliczanie terenu na końcu kroku symulacji (TerrainModify.EndUpdateArea).
    // Ile trwa, jak duży obszar, który menedżer terenu zjada czas i kto zlecił zmiany (TerrainModify.UpdateArea).
    internal static class Teren
    {
        internal static bool Wlaczone = false;   // diagnostyka zacinania – tylko do badań
        static Harmony h;
        static readonly Dictionary<MethodBase, int> indeks = new Dictionary<MethodBase, int>();
        static readonly List<string> nazwy = new List<string>();
        static long[] suma = new long[0];
        static long sumaImpl, maksImpl, ileImpl, sumaKomorek, maksKomorek;
        static readonly Dictionary<string, int> zleceniodawcy = new Dictionary<string, int>();
        static int zlecen;

        internal static void Zaloz()
        {
            if (!Wlaczone) return;
            try { ZalozMiernik(); } catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Miernik: " + e.Message); }
            if (h != null) return;
            try
            {
                h = new Harmony(Latki.ID);
                var pre = new HarmonyMethod(typeof(Teren), nameof(Przed));
                var post = new HarmonyMethod(typeof(Teren), nameof(Po));
                var fl = AccessTools.Field(typeof(TerrainManager), "m_managers").GetValue(null);
                var buf = (Array)fl.GetType().GetField("m_buffer").GetValue(fl);
                int size = (int)fl.GetType().GetField("m_size").GetValue(fl);
                var metody = new List<MethodInfo>();
                for (int i = 0; i < size && i < buf.Length; i++)
                {
                    var o = buf.GetValue(i);
                    if (o == null) continue;
                    foreach (var nm in new[] { "TerrainUpdated", "AfterTerrainUpdate" })
                    {
                        var m = AccessTools.Method(o.GetType(), nm, new[] { typeof(TerrainArea), typeof(TerrainArea), typeof(TerrainArea) });
                        if (m == null || m.IsAbstract || indeks.ContainsKey(m)) continue;
                        indeks[m] = nazwy.Count; nazwy.Add(m.DeclaringType.Name + "." + nm); metody.Add(m);
                    }
                }
                suma = new long[nazwy.Count];
                foreach (var m in metody)
                    try { h.Patch(m, prefix: pre, postfix: post); } catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Teren: " + m.Name + ": " + e.Message); }
                try
                {
                    h.Patch(AccessTools.Method(typeof(WaterSimulation), "SimulateWater"),
                        prefix: new HarmonyMethod(typeof(Teren), nameof(WodaPrzed)), postfix: new HarmonyMethod(typeof(Teren), nameof(WodaPo)));
                    h.Patch(AccessTools.Method(typeof(TerrainManager), "EndRenderingImpl"),
                        prefix: new HarmonyMethod(typeof(Teren), nameof(RenderPrzed)), postfix: new HarmonyMethod(typeof(Teren), nameof(RenderPo)));
                    // Wszystkie menedżery rysujące: który robi klatkę 340 ms.
                    var rl = RenderManager.instance;
                    var rf = AccessTools.Field(typeof(RenderManager), "m_renderables").GetValue(null);
                    var rb = (Array)rf.GetType().GetField("m_buffer").GetValue(rf);
                    int rs = (int)rf.GetType().GetField("m_size").GetValue(rf);
                    var rset = new HashSet<MethodBase>();
                    for (int i = 0; i < rs; i++)
                    {
                        var o = rb.GetValue(i); if (o == null) continue;
                        for (var ty = o.GetType(); ty != null && ty != typeof(object); ty = ty.BaseType)
                            foreach (var nm in new[] { "BeginRenderingImpl", "EndRenderingImpl", "BeginOverlayImpl", "EndOverlayImpl", "UndergroundOverlayImpl" })
                            {
                                var m = ty.GetMethod(nm, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                                if (m == null || m.IsAbstract || !rset.Add(m)) continue;
                                try { h.Patch(m, prefix: new HarmonyMethod(typeof(Teren), nameof(WodaPrzed)), postfix: new HarmonyMethod(typeof(Teren), nameof(RysPo))); } catch { }
                            }
                    }
                    foreach (var nm in new[] { "UpdateCameraInfo", "UpdateColorMap", "LateUpdate" })
                        try { h.Patch(AccessTools.Method(typeof(RenderManager), nm), prefix: new HarmonyMethod(typeof(Teren), nameof(WodaPrzed)), postfix: new HarmonyMethod(typeof(Teren), nameof(RysPo))); }
                        catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Teren RM." + nm + ": " + e.Message); }
                    UnityEngine.Debug.Log("[Watki] Teren: metod rysujących " + rset.Count);
                    h.Patch(AccessTools.Method(typeof(WaterSimulation), "SetCurrentWaterFrame"),
                        prefix: new HarmonyMethod(typeof(Teren), nameof(WodaPrzed)), postfix: new HarmonyMethod(typeof(Teren), nameof(RamkaPo)));
                    h.Patch(AccessTools.Method(typeof(WaterSimulation), "SimulationStep"),
                        prefix: new HarmonyMethod(typeof(Teren), nameof(WodaPrzed)), postfix: new HarmonyMethod(typeof(Teren), nameof(CzekaPo)));
                }
                catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Teren woda: " + e.Message); }
                h.Patch(AccessTools.Method(typeof(TerrainModify), "UpdateAreaImplementation"),
                    prefix: new HarmonyMethod(typeof(Teren), nameof(ImplPrzed)), postfix: new HarmonyMethod(typeof(Teren), nameof(ImplPo)));
                h.Patch(AccessTools.Method(typeof(TerrainModify), "UpdateArea", new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool), typeof(bool) }),
                    prefix: new HarmonyMethod(typeof(Teren), nameof(Zlecenie)));
                // Pojedyncze elementy: ile wywołań i czasu na przeliczenie + kto je łata.
                var sb = new StringBuilder("[Watki] Teren: łatki elementów:");
                foreach (var m in new MethodInfo[] {
                    AccessTools.Method(typeof(NetSegment), "TerrainUpdated"), AccessTools.Method(typeof(NetNode), "TerrainUpdated"),
                    AccessTools.Method(typeof(Building), "TerrainUpdated", new[] { typeof(ushort), typeof(float), typeof(float), typeof(float), typeof(float) }),
                    AccessTools.Method(typeof(NetSegment), "AfterTerrainUpdate"), AccessTools.Method(typeof(NetNode), "AfterTerrainUpdate") })
                {
                    if (m == null) continue;
                    var info = Harmony.GetPatchInfo(m);
                    sb.Append(' ').Append(m.DeclaringType.Name).Append('.').Append(m.Name).Append('[');
                    if (info != null) foreach (var o in info.Owners) sb.Append(o).Append(',');
                    sb.Append(']');
                    if (!indeks.ContainsKey(m)) { indeks[m] = nazwy.Count; nazwy.Add(m.DeclaringType.Name + "." + m.Name); }
                    try { h.Patch(m, prefix: new HarmonyMethod(typeof(Teren), nameof(ElemPrzed)), postfix: new HarmonyMethod(typeof(Teren), nameof(ElemPo))); } catch { }
                }
                Array.Resize(ref suma, nazwy.Count); Array.Resize(ref ile, nazwy.Count);
                UnityEngine.Debug.Log(sb.ToString());
                UnityEngine.Debug.Log("[Watki] Teren (diagnostyka): metod " + metody.Count);
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[Watki] Teren: " + e.Message); }
        }

        static void Przed(out long __state) => __state = Stopwatch.GetTimestamp();
        static void Po(long __state, MethodBase __originalMethod)
        {
            if (indeks.TryGetValue(__originalMethod, out int i)) suma[i] += Stopwatch.GetTimestamp() - __state;
        }

        static long[] ile = new long[0];
        static void ElemPrzed(out long __state) => __state = Stopwatch.GetTimestamp();
        static void ElemPo(long __state, MethodBase __originalMethod)
        {
            if (indeks.TryGetValue(__originalMethod, out int i)) { suma[i] += Stopwatch.GetTimestamp() - __state; ile[i]++; }
        }

        static void ImplPrzed(out long __state)
        {
            __state = Stopwatch.GetTimestamp();
            var a = TerrainManager.instance.m_heightsModified; var b = TerrainManager.instance.m_surfaceModified; var c = TerrainManager.instance.m_zonesModified;
            long k = Pole(a) + Pole(b) + Pole(c);
            sumaKomorek += k; if (k > maksKomorek) maksKomorek = k;
        }
        static long Pole(TerrainArea t) => t.m_maxX < t.m_minX || t.m_maxZ < t.m_minZ ? 0 : (long)(t.m_maxX - t.m_minX + 1) * (t.m_maxZ - t.m_minZ + 1);

        // Klatki obrazu (wątek Unity): ile długich i ile z nich zaraz po przeliczeniu terenu / długim kroku symulacji.
        internal static long OstatniTeren, OstatniDlugiKrok;
        static long ostatniaKlatka, maksKlatka; static int dlugie, poTerenie, poKroku, klatekObrazu;
        static long ostatniaPamiec, gcZwolniono, przyrost; static int gcIle, dlugieGc;
        // Podział długiej klatki: [koniec poprzedniej klatki -> Update] (FixedUpdate, karta/Present), [Update -> LateUpdate] (skrypty),
        // [LateUpdate -> koniec klatki] (rysowanie).
        static long tUpdate, tLate, tKoniec, czFixed, czSkrypty, czRys; static int ileFixed, maksFixed, fixedWKlatce;
        internal sealed class Miernik : UnityEngine.MonoBehaviour
        {
            void Start() { StartCoroutine(KoniecKlatki()); }
            System.Collections.IEnumerator KoniecKlatki()
            {
                var w = new UnityEngine.WaitForEndOfFrame();
                while (true) { yield return w; tKoniec = Stopwatch.GetTimestamp(); }
            }
            void FixedUpdate() { fixedWKlatce++; }
            void LateUpdate() { tLate = Stopwatch.GetTimestamp(); }
            void Update()
            {
                long t = Stopwatch.GetTimestamp();
                if (tUpdate != 0 && t - tUpdate > Stopwatch.Frequency / 10 && tLate > tUpdate && tKoniec > tLate)
                {
                    // klatka > 100 ms: rozbij ją na części
                    czSkrypty += tLate - tUpdate; czRys += tKoniec - tLate; czFixed += t - tKoniec; ileFixed++;
                    if (fixedWKlatce > maksFixed) maksFixed = fixedWKlatce;
                }
                fixedWKlatce = 0; tUpdate = t;
                if (ostatniaKlatka != 0)
                {
                    long d = t - ostatniaKlatka; klatekObrazu++;
                    if (d > maksKlatka) maksKlatka = d;
                    long mem = GC.GetTotalMemory(false);
                    bool zebrano = ostatniaPamiec > 0 && mem < ostatniaPamiec - (16L << 20);
                    if (zebrano) { gcIle++; gcZwolniono += ostatniaPamiec - mem; }
                    else if (mem > ostatniaPamiec) przyrost += mem - ostatniaPamiec;
                    ostatniaPamiec = mem;
                    if (d > Stopwatch.Frequency / 40)   // > 25 ms
                    {
                        dlugie++;
                        if (zebrano) dlugieGc++;
                        if (t - OstatniTeren < Stopwatch.Frequency / 5) poTerenie++;
                        if (t - OstatniDlugiKrok < Stopwatch.Frequency / 5) poKroku++;
                    }
                }
                ostatniaKlatka = t;
            }
        }
        internal static void ZalozMiernik()
        {
            if (UnityEngine.GameObject.Find("WatkiMiernik") != null) return;
            new UnityEngine.GameObject("WatkiMiernik").AddComponent<Miernik>();
        }

        // Wątek wody: czas jednego przebiegu SimulateWater i ile symulacja czeka na wodę (WaterSimulation.SimulationStep).
        static long wodaSuma, wodaMaks, wodaIle, czekaSuma, czekaMaks, czekaDlugie;
        static void WodaPrzed(out long __state) => __state = Stopwatch.GetTimestamp();
        static void WodaPo(long __state)
        {
            long d = Stopwatch.GetTimestamp() - __state;
            wodaSuma += d; wodaIle++; if (d > wodaMaks) wodaMaks = d;
        }
        // Wątek obrazu: odświeżanie płatów terenu/wody (TerrainManager.EndRenderingImpl) – ile płatów naraz i jak długo.
        static long renSuma, renMaks, renDlugie; static int renPlatyMaks, renPlatyPrzyMaks;
        static void RenderPrzed(out long __state) => __state = Stopwatch.GetTimestamp();
        static void RenderPo(long __state)
        {
            long d = Stopwatch.GetTimestamp() - __state;
            renSuma += d; if (d > Stopwatch.Frequency / 50) renDlugie++;
            int pl = 0;
            try
            {
                uint r = OstatniRender, t = SimulationManager.instance.m_referenceFrameIndex + 32;
                pl = (int)Math.Min(81u, (t - r) * 81u / 64u);
                OstatniRender = t;
            }
            catch { }
            if (pl > renPlatyMaks) renPlatyMaks = pl;
            if (d > renMaks) { renMaks = d; renPlatyPrzyMaks = pl; }
        }
        static uint OstatniRender;
        static readonly Dictionary<string, long[]> rys = new Dictionary<string, long[]>();   // [maks, suma, razy > 50 ms]
        static void RysPo(long __state, MethodBase __originalMethod)
        {
            long d = Stopwatch.GetTimestamp() - __state;
            string k = __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
            lock (rys)
            {
                long[] v; if (!rys.TryGetValue(k, out v)) rys[k] = v = new long[3];
                if (d > v[0]) v[0] = d; v[1] += d; if (d > Stopwatch.Frequency / 20) v[2]++;
            }
        }
        static long rmMaks, rmDlugie;
        static void RmPo(long __state)
        {
            long d = Stopwatch.GetTimestamp() - __state;
            if (d > rmMaks) rmMaks = d; if (d > Stopwatch.Frequency / 40) rmDlugie++;
        }
        static long ramkaSuma, ramkaMaks, ramkaRender, ramkaRenderMaks;
        static void RamkaPo(long __state, bool waitRendering)
        {
            long d = Stopwatch.GetTimestamp() - __state;
            ramkaSuma += d; if (d > ramkaMaks) ramkaMaks = d;
            if (waitRendering) { ramkaRender += d; if (d > ramkaRenderMaks) ramkaRenderMaks = d; }
        }
        static void CzekaPo(long __state)
        {
            long d = Stopwatch.GetTimestamp() - __state;
            czekaSuma += d; if (d > czekaMaks) czekaMaks = d;
            if (d > Stopwatch.Frequency / 50) czekaDlugie++;
        }

        static void ImplPo(long __state)
        {
            OstatniTeren = Stopwatch.GetTimestamp();
            long d = Stopwatch.GetTimestamp() - __state;
            sumaImpl += d; ileImpl++; if (d > maksImpl) maksImpl = d;
        }

        // Kto zleca zmianę terenu: pierwszy kod spoza TerrainModify i Harmony na stosie (tylko co 4. zlecenie – stos jest drogi).
        static void Zlecenie()
        {
            if ((++zlecen & 3) != 0) return;
            try
            {
                var st = new StackTrace(1, false);
                for (int i = 0; i < st.FrameCount && i < 12; i++)
                {
                    var m = st.GetFrame(i).GetMethod();
                    if (m == null || m.DeclaringType == null) continue;
                    var t = m.DeclaringType;
                    if (t == typeof(TerrainModify) || t == typeof(Teren) || m.Name.Contains("_Patch")) continue;
                    string k = t.Name + "." + m.Name;
                    zleceniodawcy.TryGetValue(k, out int v); zleceniodawcy[k] = v + 1;
                    break;
                }
            }
            catch { }
        }

        internal static void Loguj(double klatek)
        {
            if (h == null || klatek <= 0) return;
            double f = Stopwatch.Frequency / 1000.0;
            var sb = new StringBuilder();
            sb.AppendFormat("[Watki] teren: przeliczeń {0}, średnio {1:F2} ms/klatkę, najdłuższe {2:F1} ms, komórek średnio {3:F0} / maks {4};",
                ileImpl, sumaImpl / f / klatek, maksImpl / f, ileImpl == 0 ? 0 : sumaKomorek / (double)ileImpl, maksKomorek);
            var kol = new List<int>(); for (int i = 0; i < suma.Length; i++) kol.Add(i);
            kol.Sort((a, b) => suma[b].CompareTo(suma[a]));
            for (int i = 0; i < kol.Count && i < 10; i++) if (suma[kol[i]] > 0)
                sb.AppendFormat(" {0} {1:F1} ms/przel.{2};", nazwy[kol[i]], ileImpl == 0 ? 0 : suma[kol[i]] / f / ileImpl,
                    ile.Length > kol[i] && ile[kol[i]] > 0 ? string.Format(" (×{0}, {1:F3} ms/szt.)", ile[kol[i]], suma[kol[i]] / f / ile[kol[i]]) : "");
            var lz = new List<KeyValuePair<string, int>>(zleceniodawcy);
            lz.Sort((a, b) => b.Value.CompareTo(a.Value));
            sb.Append(" | zlecają (próbka 1/4):");
            for (int i = 0; i < lz.Count && i < 6; i++) sb.AppendFormat(" {0} {1};", lz[i].Key, lz[i].Value);
            UnityEngine.Debug.Log(sb.ToString());
            UnityEngine.Debug.Log(string.Format("[Watki] obraz: klatek {0}, najdłuższa {1:F1} ms, dłuższych niż 25 ms: {2} (do 0,2 s po przeliczeniu terenu: {3}, po długim kroku symulacji: {4})",
                klatekObrazu, maksKlatka / f, dlugie, poTerenie, poKroku));
            UnityEngine.Debug.Log(string.Format("[Watki] woda: przebiegów {0}, średnio {1:F1} ms, najdłuższy {2:F1} ms; symulacja czekała na wodę łącznie {3:F1} ms, najdłużej {4:F1} ms, razy > 20 ms: {5}",
                wodaIle, wodaIle == 0 ? 0 : wodaSuma / f / wodaIle, wodaMaks / f, czekaSuma / f, czekaMaks / f, czekaDlugie));
            UnityEngine.Debug.Log(string.Format("[Watki] woda czeka (w przebiegach): łącznie {0:F1} ms, najdłużej {1:F1} ms; z tego na obraz {2:F1} ms, najdłużej {3:F1} ms",
                ramkaSuma / f, ramkaMaks / f, ramkaRender / f, ramkaRenderMaks / f));
            ramkaSuma = ramkaMaks = ramkaRender = ramkaRenderMaks = 0;
            UnityEngine.Debug.Log(string.Format("[Watki] płaty terenu (obraz): łącznie {0:F1} ms, najdłużej {1:F1} ms (płatów ok. {2}), razy > 20 ms: {3}, najwięcej płatów naraz: {4}",
                renSuma / f, renMaks / f, renPlatyPrzyMaks, renDlugie, renPlatyMaks));
            renSuma = renMaks = renDlugie = 0; renPlatyMaks = renPlatyPrzyMaks = 0;
            UnityEngine.Debug.Log(string.Format("[Watki] GC: sprzątań {0}, zwolniono {1} MB, przybyło {2} MB, długich klatek ze sprzątaniem: {3}, sterta {4} MB",
                gcIle, gcZwolniono >> 20, przyrost >> 20, dlugieGc, ostatniaPamiec >> 20));
            gcIle = dlugieGc = 0; gcZwolniono = przyrost = 0;
            UnityEngine.Debug.Log(string.Format("[Watki] klatki > 100 ms: {0}; średnio skrypty {1:F1} ms, rysowanie {2:F1} ms, między klatkami (karta/FixedUpdate) {3:F1} ms, FixedUpdate w klatce maks {4}; symulacja w kroku wody łącznie {5:F1} ms, najdłużej {6:F1} ms",
                ileFixed, ileFixed == 0 ? 0 : czSkrypty / f / ileFixed, ileFixed == 0 ? 0 : czRys / f / ileFixed, ileFixed == 0 ? 0 : czFixed / f / ileFixed, maksFixed,
                Woda.CzekaSuma / f, Woda.CzekaMaks / f));
            List<KeyValuePair<string, long[]>> lr; lock (rys) { lr = new List<KeyValuePair<string, long[]>>(rys); rys.Clear(); }
            lr.Sort((a, b) => b.Value[0].CompareTo(a.Value[0]));
            var sr = new StringBuilder("[Watki] rysowanie (najdłużej / razy > 50 ms):");
            for (int i = 0; i < lr.Count && i < 8; i++) sr.AppendFormat(" {0} {1:F1} ms/{2};", lr[i].Key, lr[i].Value[0] / f, lr[i].Value[2]);
            UnityEngine.Debug.Log(sr.ToString());
            ileFixed = maksFixed = 0; czSkrypty = czRys = czFixed = 0; Woda.CzekaSuma = Woda.CzekaMaks = 0;
            wodaSuma = wodaMaks = wodaIle = czekaSuma = czekaMaks = czekaDlugie = 0;
            klatekObrazu = dlugie = poTerenie = poKroku = 0; maksKlatka = 0;
            Array.Clear(suma, 0, suma.Length); Array.Clear(ile, 0, ile.Length);
            sumaImpl = maksImpl = ileImpl = sumaKomorek = maksKomorek = 0; zleceniodawcy.Clear();
        }
    }
}
