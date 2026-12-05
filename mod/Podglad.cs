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
        // Stan zapamiętywany między uruchomieniami gry (PlayerPrefs – tylko z wątku głównego).
        private static bool widoczny;
        internal static bool Widoczny
        {
            get => widoczny;
            set { widoczny = value; PlayerPrefs.SetInt("Watki.Podglad", value ? 1 : 0); PlayerPrefs.Save(); }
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

        internal static void SymulacjaPrefix(out long __state)
        {
            if (watekSymulacji == 0) watekSymulacji = GetCurrentThreadId();
            __state = Stopwatch.GetTimestamp();
        }

        internal static void SymulacjaPostfix(long __state) => symulacjaZajety += Stopwatch.GetTimestamp() - __state;

        internal static void SciezkaPrefix()
        {
            if (zgloszonySciezki) return;
            zgloszonySciezki = true;
            int t = (int)GetCurrentThreadId();
            for (int i = 0; i < watkiSciezek.Length; i++)
                if (Interlocked.CompareExchange(ref watkiSciezek[i], t, 0) == 0 || watkiSciezek[i] == t) return;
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
        float doProbki;
        long ostatniSample, symPop;
        uint klatkaPop;
        int gcPop;
        float czasKlatekSuma; int klatek; float klatkaMax;

        // Dane dla okna.
        internal readonly float[] HistSym = new float[HIST], HistKlatka = new float[HIST];
        internal readonly bool[] HistGC = new bool[HIST];
        private int hPoz;
        internal float ProcesSuma, SymProc, PredkoscProc, Fps, KlatkaMaxOst;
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
            widoczny = PlayerPrefs.GetInt("Watki.Podglad", 0) == 1;
            ostatniSample = Stopwatch.GetTimestamp();
            symPop = symulacjaZajety;
            klatkaPop = Singleton<SimulationManager>.instance.m_currentFrameIndex;
            gcPop = GC.CollectionCount(0);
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
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) || Input.GetKey(KeyCode.AltGr);
            if (alt && Input.GetKeyDown(KeyCode.W)) Widoczny = !Widoczny;

            if (widoczny && okno == null)
            {
                okno = (OknoWatkow)UIView.GetAView().AddUIComponent(typeof(OknoWatkow));
                okno.Dane = this;
            }
            if (okno != null && okno.isVisible != widoczny) okno.isVisible = widoczny;

            float dt = Time.unscaledDeltaTime;
            czasKlatekSuma += dt; klatek++; if (dt > klatkaMax) klatkaMax = dt;
            doProbki += dt;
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
                Thread.Sleep(1000);
                if (!widoczny) { poprzednio = Stopwatch.GetTimestamp(); continue; }
                long teraz = Stopwatch.GetTimestamp();
                double sek = (teraz - poprzednio) / (double)Stopwatch.Frequency;
                poprzednio = teraz;
                try { CzasWatkow(sek); } catch { }
            }
        }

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
            int n = 0;
            for (int i = 0; i < HIST; i++) if (HistGC[i]) n++;
            GcMinuta = n;
        }
    }
}
