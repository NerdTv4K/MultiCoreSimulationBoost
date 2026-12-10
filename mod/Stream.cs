using System;
using UnityEngine;

namespace Watki
{
    // Tryb streamu (08.12, prośba użytkownika): pole w opcjach. Gdy włączone, mod oddaje część procesora programowi
    // do streamowania/nagrywania:
    //  • symulację liczy 2/3 robotników (24 wątki CPU: 6 zamiast 9 – ok. 60% procesora zamiast 75%),
    //  • gra i robotnicy na zwykłym priorytecie (zamiast podwyższonego), więc koder streamu nie traci klatek.
    // Symulacja zwalnia trochę, a „Równe tempo” trzyma ruch na ekranie płynny. Działa od razu, także w trakcie gry.
    // (Najpierw było wykrywanie OBS/Streamlabs po liście procesów – użytkownik wolał zwykłe pole wyboru.)
    internal static class Stream
    {
        static bool wlaczony, wMiescie;
        internal static bool Wykryty => wlaczony && wMiescie;

        internal static bool Wlaczony
        {
            get => wlaczony;
            set { if (wlaczony == value) return; wlaczony = value; if (wMiescie) Ustaw(value); }
        }

        internal static void Start() { wMiescie = true; if (wlaczony) Ustaw(true); }

        // Po sprawdzeniu zgodności (robotnicy mogli dopiero powstać) – przelicz 2/3 od właściwej liczby.
        internal static void Odswiez() { if (Wykryty) Ustaw(true); }

        internal static void Stop() { if (wlaczony && wMiescie) Ustaw(false); wMiescie = false; }

        static void Ustaw(bool stream)
        {
            int wszyscy = PojazdyRownolegle.IleRobotnikow;
            // Od zwykłej liczby robotników – dodatkowi (TrasyTmpe) w trybie streamu śpią.
            int ile = Math.Max(1, (PojazdyRownolegle.WatkiUzytkownika > 0 ? wszyscy : Math.Min(wszyscy, LimitProcesora.Symulacja - 1)) * 2 / 3);
            PojazdyRownolegle.LimitRobotnikow = stream ? ile : 64;
            PojazdyRownolegle.PriorytetRobotnikow(stream);
            Priorytet.PodStream(stream);
            Debug.Log(stream
                ? "[Watki] Tryb streamu: robotników " + ile + " z " + wszyscy + ", priorytet gry zwykły – część procesora dla streamu."
                : "[Watki] Tryb streamu wyłączony – pełne 75% procesora.");
        }
    }
}
