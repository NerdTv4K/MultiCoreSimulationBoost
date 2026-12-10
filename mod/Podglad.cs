using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using ColossalFramework;
using ColossalFramework.UI;
using UnityEngine;

namespace Watki
{
    // Zbieranie danych do okna podglądu wątków (Alt+W): czas procesora każdego wątku gry (z Windows, w tle),
    // zajętość wątku symulacji, prędkość symulacji, klatki obrazu i odśmiecanie pamięci. Okno: OknoWatkow (styl NerdTV).
    public sealed class Podglad : MonoBehaviour
    {
        // Widoczność NIE jest zapamiętywana: po każdym wczytaniu miasta okno ukryte (pozycja okna – zapamiętywana).
        private static bool widoczny;
        internal static bool Widoczny
        {
            get => widoczny;
            set { widoczny = value; }
        }

        internal static void ZapiszPozycje(Vector3 p)
        {
            PlayerPrefs.SetFloat("Watki.OknoX", p.x); PlayerPrefs.SetFloat("Watki.OknoY", p.y); PlayerPrefs.Save();
        }

        internal static Vector3? WczytajPozycje()
        {
            if (!PlayerPrefs.HasKey("Watki.OknoX")) return null;
            return new Vector3(PlayerPrefs.GetFloat("Watki.OknoX"), PlayerPrefs.GetFloat("Watki.OknoY"));
        }

        // ---------- dane z wątku symulacji i ścieżek (łatki) ----------
        internal static long symulacjaZajety;            // ticki Stopwatch spędzone w SimulationManager.SimulationStep
        internal static uint watekSymulacji, watekGlowny;
        internal static readonly int[] watkiSciezek = new int[32];
        [ThreadStatic] static bool zgloszonySciezki;

        // ---------- kto pracuje na którym rdzeniu (bity: 1 symulacja, 2 robotnicy, 4 trasy, 8 mapy wpływów, 16 obraz) ----------
        internal const int MAXR = 64;
        internal static readonly int[] Kto = new int[MAXR];
        internal static int RdzenSym, RdzenGlowny, RdzenPomocnika;
        internal static readonly int[] RdzenSciezki = new int[32];
        [ThreadStatic] static int slotSciezki;

        // Zwraca numer rdzenia + 1 (0 = nieznany). Wyścig przy |= może zgubić bit – to tylko podgląd.
        internal static int Zaznacz(int bit)
        {
            int c = (int)GetCurrentProcessorNumber();
            if (c < MAXR) Kto[c] |= bit;
            return c + 1;
        }

        internal static void SymulacjaPrefix(out long __state)
        {
            if (watekSymulacji == 0) watekSymulacji = GetCurrentThreadId();
            bool granica = ((ColossalFramework.Singleton<SimulationManager>.instance.m_currentFrameIndex + 1) & 4095) == 0;
            if (granica && odlozone != null) { var a = odlozone; odlozone = null; try { a(); } catch (Exception e) { UnityEngine.Debug.LogError("[Watki] zmiana opcji: " + e.Message); } }
            if (zmienProbe && granica)
            {
                // Próba A/B (tryb dewelopera): wszystkie części wielowątkowe na zmianę wł./wył. – TYLKO na granicy pełnego cyklu
                // (4096 klatek = cykl mieszkańców, 16 cykli budynków). Przełączenie w środku cyklu zmieniało kolejkę budynków/mieszkańców
                // (przeplot ↔ porcje gry): część domów liczona 2×, część wcale → populacja w grze skakała 2 mln / 800 tys. (08.12).
                zmienProbe = false;
                bool v = !PojazdyRownolegle.Wlaczone;
                PojazdyRownolegle.Wlaczone = PojazdyRownolegle.PostacieWlaczone = PojazdyRownolegle.BudynkiWlaczone = PojazdyRownolegle.ObywateleWlaczone = v;
                Rownolegle.Wlaczone = v;
            }
            RdzenSym = Zaznacz(1);
            if (Petle.Wlaczone) Petle.Krok();
            __state = Stopwatch.GetTimestamp();
        }

        internal static void SymulacjaPostfix(long __state) => symulacjaZajety += Stopwatch.GetTimestamp() - __state;

        internal static void SciezkaPrefix()
        {
            if (zgloszonySciezki)
            {
                if (slotSciezki > 0) RdzenSciezki[slotSciezki - 1] = Zaznacz(4);
                return;
            }
            zgloszonySciezki = true;
            int t = (int)GetCurrentThreadId();
            for (int i = 0; i < watkiSciezek.Length; i++)
                if (Interlocked.CompareExchange(ref watkiSciezek[i], t, 0) == 0 || watkiSciezek[i] == t) { slotSciezki = i + 1; return; }
        }

        // ---------- obciążenie każdego wątku procesora (Windows) i typ rdzenia (P/E w procesorach hybrydowych) ----------
        [StructLayout(LayoutKind.Sequential)]
        struct SPPI { public long Idle, Kernel, User, Dpc, Interrupt; public uint IntCount; }
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int klasa, [Out] SPPI[] buf, int dl, out int zwrocono);
        [DllImport("kernel32.dll")] static extern bool GetLogicalProcessorInformationEx(int rel, IntPtr buf, ref uint dl);
        [DllImport("kernel32.dll")] internal static extern uint GetCurrentProcessorNumber();

        internal int IleRdzeni;
        internal readonly float[] Obciazenie = new float[MAXR];   // 0–100, wygładzone
        internal readonly bool[] Wydajny = new bool[MAXR];        // rdzeń P (przy procesorze bez podziału: wszystkie true)
        internal readonly int[] NrRdzenia = new int[MAXR];        // fizyczny rdzeń danego wątku procesora
        internal bool Hybrydowy;
        internal static long MaskaP, MaskaWszystkie;   // maski wątków procesora: rdzenie P (0 = brak podziału) i wszystkie
        internal readonly int[] KtoPokaz = new int[MAXR];
        SPPI[] sppi, sppiPop;

        void TypyRdzeni()
        {
            IleRdzeni = Mathf.Min(SystemInfo.processorCount, MAXR);
            for (int i = 0; i < MAXR; i++) Wydajny[i] = true;
            uint dl = 0;
            GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref dl);
            if (dl == 0) return;
            IntPtr b = Marshal.AllocHGlobal((int)dl);
            try
            {
                if (!GetLogicalProcessorInformationEx(0, b, ref dl)) return;
                var klasy = new int[MAXR];
                int min = 255, max = 0, rdzen = 0;
                for (int o = 0; o < dl;)
                {
                    int rozmiar = Marshal.ReadInt32(b, o + 4);
                    int klasa = Marshal.ReadByte(b, o + 9);
                    long maska = Marshal.ReadInt64(b, o + 32);
                    int grupa = Marshal.ReadInt16(b, o + 40);
                    if (grupa == 0)
                        for (int i = 0; i < MAXR; i++)
                            if ((maska & (1L << i)) != 0) { klasy[i] = klasa; NrRdzenia[i] = rdzen; }
                    if (klasa < min) min = klasa;
                    if (klasa > max) max = klasa;
                    rdzen++;
                    if (rozmiar <= 0) break;
                    o += rozmiar;
                }
                Hybrydowy = max > min;
                long p = 0, w = 0;
                for (int i = 0; i < MAXR; i++)
                {
                    Wydajny[i] = !Hybrydowy || klasy[i] == max;
                    if (i < IleRdzeni) { w |= 1L << i; if (Hybrydowy && klasy[i] == max) p |= 1L << i; }
                }
                MaskaWszystkie = w; MaskaP = p;
            }
            finally { Marshal.FreeHGlobal(b); }
        }

        void ObciazenieRdzeni()
        {
            int n = IleRdzeni;
            if (n <= 0) return;
            if (sppi == null) { sppi = new SPPI[n]; sppiPop = new SPPI[n]; }
            if (NtQuerySystemInformation(8, sppi, n * Marshal.SizeOf(typeof(SPPI)), out _) != 0) return;
            for (int i = 0; i < n; i++)
            {
                long razem = (sppi[i].Kernel - sppiPop[i].Kernel) + (sppi[i].User - sppiPop[i].User);   // Kernel zawiera Idle
                long wolne = sppi[i].Idle - sppiPop[i].Idle;
                if (sppiPop[i].Kernel != 0 && razem > 0)
                {
                    float v = Mathf.Clamp(100f * (razem - wolne) / razem, 0f, 100f);
                    Obciazenie[i] = v;   // wygładza okno (co klatkę obrazu)
                }
                sppiPop[i] = sppi[i];
            }
        }

        // ---------- wiersze wątków gry dla okna ----------
        // Kolumny paska: 0 pojazdy, 1 piesi, 2 budynki, 3 mieszkańcy, 4 czekanie na blokadę, 5 czekanie na resztę wątków (koniec fazy), 6 reszta (inna praca tego wątku).
        internal const int KOL = 7;
        internal const int MAXWIERSZY = 64;
        internal int IleWierszy;
        internal readonly string[] NazwaWiersza = new string[MAXWIERSZY];
        internal readonly float[] Pasek = new float[MAXWIERSZY * KOL];   // 0–1 czasu, wygładzone
        internal readonly float[] CpuWiersza = new float[MAXWIERSZY];    // % jednego wątku procesora (Windows)
        internal readonly int[] RdzenWiersza = new int[MAXWIERSZY];      // numer + 1
        internal readonly int[] RodzajWiersza = new int[MAXWIERSZY];     // 0 symulacja, 1 robotnik, 2 mapy, 3 trasy, 4 obraz
        readonly long[] pracaPop = new long[64 * 8];
        readonly uint[] tidWiersza = new uint[MAXWIERSZY];

        float CpuWatku(uint t)
        {
            if (t == 0) return 0;
            for (int i = 0; i < ileW; i++) if (tid[i] == t && zywy[i]) return proc[i];
            return 0;
        }

        void Wiersze(double sek)
        {
            int r = 0;
            int robotnikow = Mathf.Min(PojazdyRownolegle.Watki, 64);
            double tik = System.Diagnostics.Stopwatch.Frequency * sek;
            for (int n = 0; n < robotnikow && r < MAXWIERSZY - 8; n++, r++)
            {
                NazwaWiersza[r] = n == 0 ? Mod.T("Symulacja", "Simulation") : Mod.T("Robotnik ", "Worker ") + n;
                RodzajWiersza[r] = n == 0 ? 0 : 1;
                tidWiersza[r] = n == 0 ? watekSymulacji : PojazdyRownolegle.WatkiRobotnikow[n];
                RdzenWiersza[r] = n == 0 ? RdzenSym : PojazdyRownolegle.RdzenWatku[n];
                float[] f = new float[KOL];
                for (int k = 0; k < 6; k++)
                {
                    long v = PojazdyRownolegle.PracaWatku[n * 8 + k];
                    f[k] = (float)((v - pracaPop[n * 8 + k]) / tik);
                    pracaPop[n * 8 + k] = v;
                }
                // Czekanie na blokadę jest częścią czasu fazy – odejmij je od faz proporcjonalnie.
                float fazy = f[0] + f[1] + f[2] + f[3];
                if (fazy > 0) { float s = Mathf.Max(0, fazy - f[4]) / fazy; for (int k = 0; k < 4; k++) f[k] *= s; }
                float cpu = CpuWatku(tidWiersza[r]) / 100f;
                float zajete = n == 0 ? Mathf.Min(SymProc / 100f, 1f) : cpu;
                f[6] = Mathf.Max(0, zajete - (fazy > 0 ? fazy : 0) - f[5]);
                Wygladz(r, f);
                CpuWiersza[r] = cpu * 100f;
            }
            Prosty(ref r, Mod.T("Mapy wpływów", "Influence maps"), 2, Rownolegle.WatekPomocnika, RdzenPomocnika);
            for (int s = 0; s < watkiSciezek.Length; s++)
                if (watkiSciezek[s] != 0) Prosty(ref r, Mod.T("Trasy ", "Pathfinding ") + (s + 1), 3, (uint)watkiSciezek[s], RdzenSciezki[s]);
            Prosty(ref r, Mod.T("Obraz i interfejs", "Rendering & UI"), 4, watekGlowny, RdzenGlowny);
            IleWierszy = r;
        }

        void Prosty(ref int r, string nazwa, int rodzaj, uint t, int rdzen)
        {
            if (r >= MAXWIERSZY) return;
            NazwaWiersza[r] = nazwa; RodzajWiersza[r] = rodzaj; tidWiersza[r] = t; RdzenWiersza[r] = rdzen;
            float cpu = CpuWatku(t) / 100f;
            var f = new float[KOL];
            f[6] = Mathf.Min(cpu, 1f);
            Wygladz(r, f);
            CpuWiersza[r] = cpu * 100f;
            r++;
        }

        void Wygladz(int r, float[] f)
        {
            for (int k = 0; k < KOL; k++) Pasek[r * KOL + k] = Mathf.Clamp01(f[k]);
        }

        // ---------- WinAPI: czas procesora każdego wątku ----------
        [StructLayout(LayoutKind.Sequential)]
        struct THREADENTRY32 { public uint dwSize, cntUsage, th32ThreadID, th32OwnerProcessID; public int tpBasePri, tpDeltaPri; public uint dwFlags; }
        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll")] static extern bool Thread32First(IntPtr snap, ref THREADENTRY32 e);
        [DllImport("kernel32.dll")] static extern bool Thread32Next(IntPtr snap, ref THREADENTRY32 e);
        [DllImport("kernel32.dll")] static extern IntPtr OpenThread(uint access, bool inherit, uint tid);
        [DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr h, out long c, out long e, out long k, out long u);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();

        internal const int HIST = 120;   // 120 próbek × 0,5 s = ostatnia minuta
        const int MAXW = 512;
        readonly uint[] tid = new uint[MAXW];
        readonly long[] cpuPop = new long[MAXW];
        readonly float[] proc = new float[MAXW];
        readonly bool[] zywy = new bool[MAXW];
        int ileW;
        uint pid;
        float doProbki, doWierszy;
        long ostatnieWiersze;
        long ostatniSample, symPop;
        uint klatkaPop;
        int gcPop;
        float czasKlatekSuma; int klatek; float klatkaMax;

        // Dane dla okna.
        internal readonly float[] HistSym = new float[HIST], HistKlatka = new float[HIST];
        internal readonly bool[] HistGC = new bool[HIST];
        private int hPoz;
        internal float ProcesSuma, SymProc, PredkoscProc, Fps, KlatkaMaxOst;
        internal static double ProcesSumaStat; internal static int ProcesSumaN;   // średnie zużycie CPU całej gry (do prób A/B)
        internal int GcMinuta;
        // Wygładzone obciążenie stałych grup: 0 symulacja, 1 główny, 2 mapy wpływów, 3 pojazdy (suma pomocniczych),
        // 4–7 ścieżki 1–4, 8 pozostałe wątki gry.
        internal readonly float[] Gladkie = new float[6];
        private readonly float[] surowe = new float[6];
        internal int WatkiTras;

        internal int Indeks(int k) => (hPoz + k) % HIST;   // k = 0 najstarsza próbka

        private OknoWatkow okno;
        private Thread tlo;
        private volatile bool koniecTla;

        void Start()
        {
            pid = GetCurrentProcessId();
            watekGlowny = GetCurrentThreadId();
            widoczny = false;   // 09.12 (prośba): po wczytaniu miasta podgląd zawsze ukryty – włącza się Alt+W lub w opcjach
            ostatniSample = Stopwatch.GetTimestamp();
            symPop = symulacjaZajety;
            klatkaPop = Singleton<SimulationManager>.instance.m_currentFrameIndex;
            gcPop = GC.CollectionCount(0);
            try { TypyRdzeni(); } catch { IleRdzeni = Mathf.Min(SystemInfo.processorCount, MAXR); }
            tlo = new Thread(PetlaTla) { IsBackground = true, Name = "Watki: podglad", Priority = System.Threading.ThreadPriority.BelowNormal };
            tlo.Start();
        }

        void OnDestroy()
        {
            koniecTla = true;
            if (okno != null) Destroy(okno.gameObject);
            okno = null;
        }

        void Update()
        {
            Plynnosc.Klatka();
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) || Input.GetKey(KeyCode.AltGr);
            if (alt && Input.GetKeyDown(KeyCode.W)) Widoczny = !Widoczny;
            // Diagnostyka dewelopera: Alt+K – kamera na najcięższy kafel pieszych (u graczy skrót nieaktywny).
            if (Scinki.TrybDewelopera && alt && Input.GetKeyDown(KeyCode.K))
            {
                var kam = ToolsModifierControl.cameraController;
                var cel = PojazdyRownolegle.NajciezszyKafel;
                if (kam != null && cel != Vector3.zero) { kam.m_targetPosition = cel; kam.m_targetSize = 300f; }
            }

            if (widoczny && okno == null)
            {
                okno = (OknoWatkow)UIView.GetAView().AddUIComponent(typeof(OknoWatkow));
                okno.Dane = this;
            }
            if (okno != null && okno.isVisible != widoczny) okno.isVisible = widoczny;

            RdzenGlowny = Zaznacz(16);
            float dt = Time.unscaledDeltaTime;
            czasKlatekSuma += dt; klatek++; if (dt > klatkaMax) klatkaMax = dt;
            doProbki += dt;
            doWierszy += dt;
            if (doWierszy >= 0.25f)
            {
                long tw = Stopwatch.GetTimestamp();
                double sw = (tw - ostatnieWiersze) / (double)Stopwatch.Frequency;
                ostatnieWiersze = tw; doWierszy = 0;
                if (sw > 0 && sw < 5) Wiersze(sw);
            }
            if (doProbki >= 0.5f)
            {
                Probka();
                doProbki = 0;
                if (okno != null && widoczny) okno.Odswiez();
            }
        }

        // Odczyt czasu procesora wątków trwa ~20 ms (Windows wylicza wszystkie wątki systemu) – dlatego na osobnym wątku w tle,
        // raz na sekundę i tylko przy otwartym oknie. Wątek główny gry nigdy na to nie czeka.
        void PetlaTla()
        {
            long poprzednio = Stopwatch.GetTimestamp();
            while (!koniecTla)
            {
                Thread.Sleep(250);
                // Przy zamkniętym oknie raz na sekundę (dla wpisu „obraz” w logu), przy otwartym 4 razy na sekundę.
                if (!widoczny && ++takt % 4 != 0) continue;
                long teraz = Stopwatch.GetTimestamp();
                double sek = (teraz - poprzednio) / (double)Stopwatch.Frequency;
                poprzednio = teraz;
                try { CzasWatkow(sek); } catch { }
                try { ObciazenieRdzeni(); } catch { }
            }
        }

        int takt;

        void CzasWatkow(double sek)
        {
            for (int i = 0; i < ileW; i++) zywy[i] = false;
            IntPtr snap = CreateToolhelp32Snapshot(0x4, 0);
            float suma = 0;
            if (snap != IntPtr.Zero && snap.ToInt64() != -1)
            {
                var e = new THREADENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(THREADENTRY32)) };
                bool ok = Thread32First(snap, ref e);
                while (ok)
                {
                    if (e.th32OwnerProcessID == pid)
                    {
                        IntPtr h = OpenThread(0x0800, false, e.th32ThreadID);
                        if (h != IntPtr.Zero)
                        {
                            if (GetThreadTimes(h, out _, out _, out long k, out long u))
                            {
                                int i = Wpis(e.th32ThreadID);
                                if (i >= 0)
                                {
                                    long cpu = k + u;
                                    proc[i] = cpuPop[i] == 0 ? 0 : (float)((cpu - cpuPop[i]) / 1e7 / sek * 100.0);
                                    cpuPop[i] = cpu;
                                    zywy[i] = true;
                                    suma += proc[i];
                                }
                            }
                            CloseHandle(h);
                        }
                    }
                    ok = Thread32Next(snap, ref e);
                }
                CloseHandle(snap);
            }
            for (int i = 0; i < ileW; i++) if (!zywy[i]) { proc[i] = 0; cpuPop[i] = 0; }
            ProcesSuma = suma;
            ProcesSumaStat += suma; ProcesSumaN++;

            Array.Clear(surowe, 0, surowe.Length);
            int tras = 0;
            for (int s = 0; s < watkiSciezek.Length; s++) if (watkiSciezek[s] != 0) tras++;
            WatkiTras = tras;
            for (int i = 0; i < ileW; i++)
            {
                if (!zywy[i]) continue;
                uint t = tid[i];
                int g = 5;
                if (t == watekSymulacji) g = 0;
                else if (t == watekGlowny) g = 1;
                else if (t == Rownolegle.WatekPomocnika) g = 2;
                else if (Array.IndexOf(PojazdyRownolegle.WatkiRobotnikow, t) > 0) g = 3;
                else if (Array.IndexOf(watkiSciezek, (int)t) >= 0) g = 4;
                surowe[g] += proc[i];
            }
            for (int g = 0; g < Gladkie.Length; g++) Gladkie[g] += (surowe[g] - Gladkie[g]) * 0.4f;
        }

        int Wpis(uint t)
        {
            for (int i = 0; i < ileW; i++) if (tid[i] == t) return i;
            for (int i = 0; i < ileW; i++) if (!zywy[i] && cpuPop[i] == 0) { tid[i] = t; return i; }
            if (ileW >= MAXW) return -1;
            tid[ileW] = t; return ileW++;
        }

        void Probka()
        {
            long teraz = Stopwatch.GetTimestamp();
            double sek = (teraz - ostatniSample) / (double)Stopwatch.Frequency;
            if (sek <= 0) return;
            ostatniSample = teraz;

            long sym = symulacjaZajety;
            SymProc = (float)((sym - symPop) / (double)Stopwatch.Frequency / sek * 100.0);
            symPop = sym;
            var sm = Singleton<SimulationManager>.instance;
            uint kl = sm.m_currentFrameIndex;
            float cel = sm.FinalSimulationSpeed / Time.fixedDeltaTime;
            PredkoscProc = cel > 0 ? (float)((kl - klatkaPop) / sek / cel * 100.0) : 0;
            klatkaPop = kl;
            Fps = klatek > 0 ? klatek / czasKlatekSuma : 0;
            KlatkaMaxOst = klatkaMax * 1000f;
            int gc = GC.CollectionCount(0);

            HistSym[hPoz] = Mathf.Min(SymProc, 100f);
            HistKlatka[hPoz] = KlatkaMaxOst;
            HistGC[hPoz] = gc != gcPop;
            hPoz = (hPoz + 1) % HIST;
            gcPop = gc;
            czasKlatekSuma = 0; klatek = 0; klatkaMax = 0;
            for (int i = 0; i < MAXR; i++) { KtoPokaz[i] = Kto[i]; Kto[i] = 0; }
            int n = 0;
            for (int i = 0; i < HIST; i++) if (HistGC[i]) n++;
            GcMinuta = n;
            LogObrazu(sek, gc);
        }

        // Co 10 s do logu: FPS (średnie i najniższe z próbek 0,5 s), najdłuższa klatka, obciążenie wątku obrazu i symulacji,
        // odśmiecanie, kamera. Żeby spadek FPS dało się potem znaleźć w output_log.txt.
        // Próba A/B słabych procesorów (Watki.txt proba_watkow=True, tylko tryb dewelopera): co okres logu przełącz wielowątkowość.
        internal static bool ProbaWatkow;

        // Zmiana opcji etapów wielowątkowych w trakcie gry: stosowana na granicy pełnego cyklu (jak próba A/B wyżej),
        // żeby żaden budynek ani mieszkaniec nie był w tym cyklu policzony 2× albo pominięty. Bez wczytanego miasta – od razu.
        static volatile Action odlozone;
        internal static void NaGranicyCyklu(Action a)
        {
            bool gra = false;
            try { gra = ColossalFramework.Singleton<LoadingManager>.instance.m_loadingComplete && watekSymulacji != 0; } catch { }
            if (!gra) { a(); return; }
            var poprz = odlozone;
            odlozone = poprz == null ? a : () => { poprz(); a(); };
        }
        static uint Populacja()
        {
            try { return ColossalFramework.Singleton<DistrictManager>.instance.m_districts.m_buffer[0].m_populationData.m_finalCount; }
            catch { return 0; }
        }
        static volatile bool zmienProbe;
        readonly System.Text.StringBuilder logPredkosc = new System.Text.StringBuilder();
        float logCzas, logFpsSuma, logFpsMin = 9999f, logKlatkaMax, logSymMax; int logN, logGc0 = -1;
        void LogObrazu(double sek, int gc)
        {
            if (logGc0 < 0) logGc0 = gc;
            logCzas += (float)sek; logFpsSuma += Fps; logN++;
            if (Fps < logFpsMin) logFpsMin = Fps;
            if (KlatkaMaxOst > logKlatkaMax) logKlatkaMax = KlatkaMaxOst;
            if (SymProc > logSymMax) logSymMax = SymProc;
            logPredkosc.Append(logPredkosc.Length == 0 ? "" : " ").Append(Mathf.RoundToInt(PredkoscProc));
            if (logCzas < 10f) return;
            if (!Scinki.TrybDewelopera) { logCzas = 0; logFpsSuma = 0; logFpsMin = 9999f; logKlatkaMax = 0; logSymMax = 0; logN = 0; logGc0 = gc; logPredkosc.Length = 0; return; }
            string kam = "";
            try
            {
                var c = ToolsModifierControl.cameraController;
                if (c != null) kam = string.Format(", kamera odległość {0:F0} m, pozycja ({1:F0}, {2:F0})", c.m_currentSize, c.m_currentPosition.x, c.m_currentPosition.z);
            }
            catch { }
            // Kolejki tras: ile zleceń czeka w każdym wątku tras (czy warto dokładać kolejne wątki).
            try
            {
                var pf = typeof(PathManager).GetField("m_pathfinds", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(ColossalFramework.Singleton<PathManager>.instance) as PathFind[];
                if (pf != null)
                {
                    var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < pf.Length; i++) sb.Append(i == 0 ? "" : "/").Append(pf[i] == null ? -1 : pf[i].m_queuedPathFindCount);
                    long hr = HamulecTras.StatRazy, hc = HamulecTras.StatCzekanie; HamulecTras.StatRazy = 0; HamulecTras.StatCzekanie = 0;
                    UnityEngine.Debug.Log("[Watki] trasy: wątków " + pf.Length + " (pracowało " + WatkiTras + "), kolejki " + sb +
                        string.Format(", hamulec tras w okresie: {0} razy, razem {1:F0} ms, pracuje śr. {2:F1}, robotników do {3}", hr, hc * 1000.0 / System.Diagnostics.Stopwatch.Frequency, TrasyTmpe.SredniaTras, TrasyTmpe.LimitDynamiczny)); TrasyTmpe.Loguj();
                }
            }
            catch { }
            UnityEngine.Debug.Log(string.Format("[Watki] obraz: FPS średnio {0:F0}, najniżej {1:F0}, najdłuższa klatka {2:F0} ms, wątek obrazu {3:F0}%, symulacja {4:F0}%, cała gra {5:F1} wątku, odśmiecań {6}{7}",
                logFpsSuma / logN, logFpsMin, logKlatkaMax, CpuWatku(watekGlowny), Mathf.Min(logSymMax, 100f), ProcesSuma / 100f, gc - logGc0, kam));
            UnityEngine.Debug.Log("[Watki] prędkość symulacji co 0,5 s (% celu): " + logPredkosc + "  [wielowątkowość " + (PojazdyRownolegle.Wlaczone ? "WŁ" : "wył") + ", CPU " + LimitProcesora.Cpu + ", populacja " + Populacja() + "]"); logPredkosc.Length = 0;
            if (ProbaWatkow) zmienProbe = true;
            logCzas = 0; logFpsSuma = 0; logFpsMin = 9999f; logKlatkaMax = 0; logSymMax = 0; logN = 0; logGc0 = gc;
        }
    }
}
