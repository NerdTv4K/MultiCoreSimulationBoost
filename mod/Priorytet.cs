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

        internal static void Wlacz()
        {
            if (!Wlaczone) return;
            try
            {
                bool ok = SetPriorityClass(GetCurrentProcess(), ABOVE_NORMAL);
                Debug.Log("[Watki] Priorytet gry: " + (ok ? "podwyższony" : "nie udało się podwyższyć"));
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Priorytet gry: " + e.Message); }
        }

        internal static void Wylacz()
        {
            try { SetPriorityClass(GetCurrentProcess(), NORMAL); } catch { }
        }
    }
}
