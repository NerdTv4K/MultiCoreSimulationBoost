using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Watki
{
    // Podwyższony priorytet procesu gry (ABOVE_NORMAL). Nasze wątki robocze liczą fazy z barierą: gdy Windows odda rdzeń
    // programowi w tle (przeglądarka, stream, kompilacja), wstrzymany robotnik blokuje całą fazę → szarpnięcie obrazu.
    // Z wyższym priorytetem programy w tle dostają rdzeń dopiero, gdy gra go nie potrzebuje. Po wyjściu z miasta – Normal.
    internal static class Priorytet
    {
        internal static bool Wlaczone = true;
        const uint NORMAL = 0x20, ABOVE_NORMAL = 0x8000;

        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool SetPriorityClass(IntPtr h, uint klasa);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] static extern UIntPtr SetThreadAffinityMask(IntPtr h, UIntPtr maska);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetLogicalProcessorInformationEx(int relacja, IntPtr bufor, ref int dlugosc);

        internal static void Wlacz()
        {
            Stream.Start();
            if (!Wlaczone) return;
            try
            {
                bool ok = SetPriorityClass(GetCurrentProcess(), Stream.Wykryty ? NORMAL : ABOVE_NORMAL);
                Debug.Log("[Watki] Priorytet gry: " + (Stream.Wykryty ? "normalny (stream)" : ok ? "podwyższony" : "nie udało się podwyższyć"));
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Priorytet gry: " + e.Message); }
            // Próba 08.12: wątek obrazu na rdzeniach P z najwyższym priorytetem dała +5 FPS (41 → 46), ale symulacja spadła
            // ze 150 do 82 kl/s – obraz zabierał rdzenie P wątkowi symulacji. Wyłączone; zostaje tylko do porównań.
            if (ProbaObrazu) WatekObrazu(true);
        }
        internal static bool ProbaObrazu = false;

        internal static void Wylacz()
        {
            Stream.Stop();
            try { SetPriorityClass(GetCurrentProcess(), NORMAL); } catch { }
            WatekObrazu(false);
        }

        // Stream: gra na zwykłym priorytecie, żeby program do streamowania dostawał procesor na równi z grą.
        internal static void PodStream(bool stream)
        {
            if (!Wlaczone) return;
            try { SetPriorityClass(GetCurrentProcess(), stream ? NORMAL : ABOVE_NORMAL); } catch { }
        }

        // Wątek obrazu (główny wątek Unity – woła nas OnLevelLoaded/OnLevelUnloading). Pomiar 08.12 (24 wątki CPU, 1,36 mln):
        // z modem symulacja szła 173 kl/s, ale FPS spadał do 28–31 (bez moda 50–53 przy 16 kl/s symulacji) – wątek obrazu
        // był w 100% zajęty: robotnicy mają AboveNormal, obraz Normal, więc przy pełnym obciążeniu Windows wypierał obraz
        // albo przenosił go na wolniejszy rdzeń E. Obraz dostaje teraz najwyższy priorytet w grze i rdzenie P (jak symulacja).
        [DllImport("kernel32.dll")] static extern bool SetThreadPriority(IntPtr h, int priorytet);
        [DllImport("kernel32.dll")] static extern bool GetProcessAffinityMask(IntPtr h, out UIntPtr proces, out UIntPtr system);
        const int THREAD_PRIORITY_NORMAL = 0, THREAD_PRIORITY_HIGHEST = 2;

        static void WatekObrazu(bool wlacz)
        {
            try
            {
                SetThreadPriority(GetCurrentThread(), wlacz ? THREAD_PRIORITY_HIGHEST : THREAD_PRIORITY_NORMAL);
                ulong m = MaskaSzybkich();
                if (m != 0)
                {
                    if (wlacz) SetThreadAffinityMask(GetCurrentThread(), new UIntPtr(m));
                    else if (GetProcessAffinityMask(GetCurrentProcess(), out var proces, out _)) SetThreadAffinityMask(GetCurrentThread(), proces);
                }
                if (wlacz) Debug.Log("[Watki] Wątek obrazu: priorytet najwyższy" + (m != 0 ? ", rdzenie P" : ""));
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Wątek obrazu: " + e.Message); }
        }

        // Procesory hybrydowe (Intel 12.+ generacji: rdzenie P i wolniejsze E). Windows 10 nie rozróżnia rdzeni, więc wątek
        // symulacji – najważniejszy, bo na nim czeka cała gra – trafiał też na rdzenie E (~40% wolniejsze). Przypinamy go
        // do rdzeni najszybszej klasy. Na procesorach bez rdzeni E nic się nie zmienia. Robotnicy zostają bez ograniczeń.
        private static ulong maskaP;
        private static bool policzone;
        [ThreadStatic] private static bool przypiety;

        static ulong MaskaSzybkich()
        {
            if (policzone) return maskaP;
            policzone = true;
            try
            {
                int dl = 0;
                GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref dl);   // 0 = RelationProcessorCore
                if (dl <= 0) return 0;
                IntPtr b = Marshal.AllocHGlobal(dl);
                try
                {
                    if (!GetLogicalProcessorInformationEx(0, b, ref dl)) return 0;
                    int maxKlasa = -1, minKlasa = 256;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        ulong maska = 0;
                        for (int o = 0; o + 48 <= dl;)
                        {
                            int rozmiar = Marshal.ReadInt32(b, o + 4);
                            int klasa = Marshal.ReadByte(b, o + 9);
                            ushort grupa = (ushort)Marshal.ReadInt16(b, o + 40);
                            ulong m = (ulong)Marshal.ReadInt64(b, o + 32);
                            if (pass == 0) { maxKlasa = Math.Max(maxKlasa, klasa); minKlasa = Math.Min(minKlasa, klasa); }
                            else if (klasa == maxKlasa && grupa == 0) maska |= m;
                            if (rozmiar <= 0) break;
                            o += rozmiar;
                        }
                        if (pass == 0 && maxKlasa == minKlasa) { Debug.Log("[Watki] Rdzenie: wszystkie jednakowe – bez przypinania"); return 0; }
                        if (pass == 1) maskaP = maska;
                    }
                    Debug.Log("[Watki] Rdzenie hybrydowe: wątek symulacji na szybkich rdzeniach, maska 0x" + maskaP.ToString("X"));
                    return maskaP;
                }
                finally { Marshal.FreeHGlobal(b); }
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Rdzenie: " + e.Message); return 0; }
        }

        // Wątki tras TM:PE na procesorze hybrydowym: rdzenie E + tyle wątków ostatnich rdzeni P, żeby każdy wątek tras miał
        // swoje miejsce. 0 = bez przypinania (brak rdzeni E albo za mało miejsca dla symulacji i obrazu).
        internal static ulong MaskaTras(int ile)
        {
            ulong p = MaskaSzybkich();
            if (p == 0 || !GetProcessAffinityMask(GetCurrentProcess(), out var proces, out _)) return 0;
            ulong wszystkie = proces.ToUInt64(), maska = wszystkie & ~p;
            if (maska == 0) return 0;
            int jest = Bity(maska), wolneP = Bity(wszystkie & p), zostaw = LimitProcesora.Symulacja + 2;
            for (int i = 62; i > 0 && jest < ile && wolneP - 2 >= zostaw; i -= 2)
            {
                ulong para = (3UL << i) & p & wszystkie;   // oba wątki jednego rdzenia P
                if (para == 0) continue;
                maska |= para; jest += Bity(para); wolneP -= Bity(para);
            }
            return jest >= ile && wolneP >= zostaw ? maska : 0;
        }
        static int Bity(ulong x) { int n = 0; while (x != 0) { x &= x - 1; n++; } return n; }

        internal static void PrzypnijTen(ulong maska)
        {
            if (maska == 0)
            {
                if (!GetProcessAffinityMask(GetCurrentProcess(), out var proces, out _)) return;
                maska = proces.ToUInt64();
            }
            SetThreadAffinityMask(GetCurrentThread(), new UIntPtr(maska));
        }

        // Wołane na wątku symulacji (raz na wątek).
        internal static void PrzypnijWatekSymulacji()
        {
            if (przypiety || !Wlaczone) return;
            przypiety = true;
            ulong m = MaskaSzybkich();
            if (m == 0) return;
            try { if (SetThreadAffinityMask(GetCurrentThread(), new UIntPtr(m)) == UIntPtr.Zero) Debug.LogWarning("[Watki] Rdzenie: nie udało się przypiąć wątku symulacji"); }
            catch (Exception e) { Debug.LogWarning("[Watki] Rdzenie: " + e.Message); }
        }
    }
}
