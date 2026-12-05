using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Watki
{
    // Odśmiecacz Mono w grze (Boehm) rusza, gdy od ostatniego sprzątania przybędzie ~1/3 zajętej sterty.
    // Trzymamy więc stały „balast”: tablice bajtów bez wskaźników. Odśmiecacz ich nie przegląda (pauza się nie wydłuża),
    // ale liczą się do sterty – próg rośnie, więc ścinki od odśmiecania zdarzają się rzadziej.
    // Zaraz po utworzeniu strony balastu oddajemy Windowsowi (MEM_RESET): nie zajmują RAM ani pliku wymiany,
    // nikt ich nigdy nie czyta – zostaje tylko zarezerwowana przestrzeń adresowa.
    internal static class Balast
    {
        internal static bool Wlaczone = true;
        static List<byte[]> bloki;
        const int BLOK = 256 << 20;

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr VirtualAlloc(IntPtr adres, UIntPtr rozmiar, uint typ, uint ochrona);
        const uint MEM_RESET = 0x80000, PAGE_READWRITE = 0x04;

        [StructLayout(LayoutKind.Sequential)]
        class StanPamieci
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(StanPamieci));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx([In, Out] StanPamieci s);

        internal static int Rozmiar()
        {
            int ram = SystemInfo.systemMemorySize; // MB
            // 1/6 pamięci RAM, najwyżej 12 GB; na słabszych PC (do 12 GB RAM) bez balastu.
            if (ram <= 12288) return 0;
            int mb = Mathf.Clamp(ram / 6, 0, 12288);
            // Nie więcej niż 1/4 wolnego limitu zatwierdzeń (RAM + plik wymiany), żeby nigdy nie zabrakło pamięci.
            try
            {
                var s = new StanPamieci();
                if (GlobalMemoryStatusEx(s)) mb = Math.Min(mb, (int)(s.ullAvailPageFile / 4 / (1024 * 1024)));
            }
            catch { }
            return Math.Max(0, mb) / 256 * 256;
        }

        static volatile int pokolenie;   // zmienia się przy wyłączeniu – wątek z poprzedniego miasta nie podłoży swoich bloków

        // Rozmiar liczony na wątku głównym (SystemInfo to API Unity), samo tworzenie bloków (~0,75 s zerowania pamięci)
        // na wątku w tle – nie wydłuża końca wczytywania i nie robi ścinki w grze.
        internal static void Wlacz()
        {
            if (!Wlaczone || bloki != null) return;
            int mb = Rozmiar();
            if (mb <= 0) { Debug.Log("[Watki] Balast pamięci: pominięty (mało pamięci)"); return; }
            int moje = pokolenie;
            var w = new System.Threading.Thread(() => Utworz(mb, moje)) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "Watki balast" };
            w.Start();
        }

        static void Utworz(int mb, int moje)
        {
            var nowe = new List<byte[]>();
            long przed = GC.GetTotalMemory(false);
            int oddane = 0;
            try
            {
                for (int i = 0; i < mb / 256 && moje == pokolenie; i++)
                {
                    var b = new byte[BLOK];
                    nowe.Add(b);
                    if (Oddaj(b)) oddane++;
                }
            }
            catch (OutOfMemoryException) { }
            catch (Exception e) { Debug.LogError("[Watki] Balast pamięci: " + e.Message); }
            if (moje != pokolenie) return;   // miasto zamknięte w międzyczasie – bloki pójdą do odśmiecania
            bloki = nowe;
            Debug.Log("[Watki] Balast pamięci: " + nowe.Count * 256 + " MB (oddane Windowsowi " + oddane + "/" + nowe.Count +
                      ", sterta " + (przed >> 20) + " -> " + (GC.GetTotalMemory(false) >> 20) + " MB, w tle) – rzadsze odśmiecanie");
        }

        // Strony w środku tablicy (wyrównane do 64 KB) – Windows je zwalnia, zawartość przestaje mieć znaczenie.
        static bool Oddaj(byte[] b)
        {
            var uchwyt = GCHandle.Alloc(b, GCHandleType.Pinned);
            try
            {
                long p = uchwyt.AddrOfPinnedObject().ToInt64();
                long start = (p + 0xFFFF) & ~0xFFFFL, koniec = (p + b.Length) & ~0xFFFFL;
                if (koniec <= start) return false;
                return VirtualAlloc(new IntPtr(start), new UIntPtr((ulong)(koniec - start)), MEM_RESET, PAGE_READWRITE) != IntPtr.Zero;
            }
            finally { uchwyt.Free(); }
        }

        internal static void Wylacz() { pokolenie++; bloki = null; }
    }
}
