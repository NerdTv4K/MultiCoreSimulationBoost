using System.IO;
using ColossalFramework.IO;
using NerdTVWspolne;

namespace Watki
{
    // Okno powitalne: wpis tego moda we WSPÓLNYM oknie modów NerdTV (_ModWspolne\WspolnePowitanie.cs).
    // Plik Watki_powitanie.txt trzyma wersję zamkniętą „Nie pokazuj więcej”; nowa wersja = wpis wraca z listą zmian.
    // Język: tylko odczyt języka gry (PL albo EN) – gra nie jest przestawiana.
    internal static class Powitanie
    {
        private static string Plik => Path.Combine(DataLocation.localApplicationData, "Watki_powitanie.txt");
        private static string Zapisana { get { try { return File.Exists(Plik) ? File.ReadAllText(Plik).Trim() : null; } catch { return null; } } }

        // Lista zmian bieżącej wersji – podmieniać przy każdym wydaniu.
        private static string Zmiany => Mod.T(
            "• Szybki start po wczytaniu: duże miasta od razu idą pełną prędkością (auta czekające na wyjazd z budynków sprawdzały co klatkę setki sąsiednich pojazdów).\n• Wyższe FPS w ogromnych miastach (~12 → 40–60+): gra przekolorowywała prawie wszystkie budynki co klatkę, teraz tylko zmienione.\n• Koniec „fal” prędkości i mniej czekania między wątkami (mieszkańcy bez auta, listy mieszkańców w budynkach, pasażerowie pociągów, tłum przy połączeniach z zewnątrz).\n• Nic nie trzeba ustawiać: wątki dobierane same, mod bierze maks. 75% procesora. Nowe: tryb streamu (~60% CPU).\n• Zgodny z naszymi modami i 81 Tiles 2. Nad zgodnością z innymi popularnymi modami (TM:PE, Real Time) pracujemy.",
            "• Fast start after loading: big cities run at full speed right away (cars waiting to leave buildings checked hundreds of nearby vehicles every frame).\n• Higher FPS in huge cities (~12 → 40–60+): the game recoloured almost all buildings every frame, now only changed ones.\n• No more speed \"waves\" and less waiting between threads (citizens without a car, building citizen lists, train passengers, crowds at outside connections).\n• Nothing to set: threads are chosen automatically, the mod uses max 75% of the CPU. New: Stream mode (~60% CPU).\n• Compatible with our mods and 81 Tiles 2. Compatibility with other popular mods (TM:PE, Real Time) is in progress.");

        internal static void PokazWMenu()
        {
            var zapisana = Zapisana;
            if (zapisana == Mod.Wersja) return;
            WspolnePowitanie.Zglos(Mod.Nazwa, Mod.Wersja, zapisana != null, () => Zmiany, () => new[]
            {
                Mod.T("Gra liczy prawie całe miasto na jednym rdzeniu procesora. Ten mod rozkłada pojazdy, pieszych i budynki na wiele rdzeni oraz usuwa źródła ścinek. W mieście nic się nie zmienia – te same zasady, ten sam ruch, nic nie jest zapisywane w zapisie gry.",
                      "The game simulates almost the whole city on one CPU core. This mod spreads vehicles, pedestrians and buildings over many cores and removes sources of stutter. Nothing in your city changes – same rules, same traffic, nothing is stored in your save."),
                Mod.T("• Alt+W – okno podglądu: ile czasu zajmuje każda część symulacji.\n• Opcje → " + Mod.Nazwa + " – każdą część można wyłączyć; wątki dobierane automatycznie.\n• Zgodny z naszymi modami i 81 Tiles 2. Gdy inny mod zmienia tę samą część gry, ta część sama się wyłącza.",
                      "• Alt+W – overview window: how long each part of the simulation takes.\n• Options → " + Mod.Nazwa + " – every part can be turned off; threads are chosen automatically.\n• Compatible with our mods and 81 Tiles 2. If another mod changes the same part of the game, that part turns itself off."),
                Mod.T("Wersja TEST – zrób kopię zapisów. Problemy zgłaszaj na Discordzie (procesor, lista modów, output_log.txt).",
                      "TEST version – back up your saves. Report problems on Discord (CPU, mod list, output_log.txt)."),
            }, () => File.WriteAllText(Plik, Mod.Wersja), Teksty);
        }

        internal static void Usun() => WspolnePowitanie.Usun();

        internal static TekstyOkna Teksty() => new TekstyOkna
        {
            Witaj = Mod.T("Witaj w {0}!", "Welcome to {0}!"),
            Zaktualizowano = Mod.T("{0} – zaktualizowano do {1}", "{0} – updated to {1}"),
            WitajWiele = Mod.T("Witaj w modach NerdTV!", "Welcome to NerdTV mods!"),
            AktualizacjeWiele = Mod.T("Mody NerdTV – co nowego", "NerdTV mods – what's new"),
            CoNowego = Mod.T("Co nowego:", "What's new:"),
            Nowy = Mod.T("nowy", "New"),
            Pozniej = Mod.T("Przypomnij później", "Remind me later"),
            NiePokazuj = Mod.T("Nie pokazuj więcej", "Don't show again"),
        };    }
}
