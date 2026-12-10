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
            "• Zgodny z TM:PE (Traffic Manager: President Edition)! Gdyby pojawiły się błędy, zgłoś je na Discordzie.\n• Dlaczego: z TM:PE symulacja działała wolniej. TM:PE liczy trasy dokładniej, więc w dużych miastach się zbierały.\n• Było: w naszym mieście 1,4 mln na x3 nawet ~900 tras czekało w kolejce każdego wątku, a prędkość stała na 65–75%.\n• Jest: każda trasa liczy się ok. 30% szybciej, kolejka się opróżnia i x3 trzyma 75–90%. TM:PE działa jak dotąd.\n• Do tego: prędkość szybciej wraca po spadku, a auta czekające na wyjazd z budynków mniej obciążają procesor.",
            "• Compatible with TM:PE (Traffic Manager: President Edition)! If you see any errors with it, please report them on Discord.\n• Why: with TM:PE the simulation ran slower. TM:PE calculates routes more precisely, so in big cities they piled up.\n• Before: in our 1.4M city at x3, up to ~900 routes waited in each thread's queue and speed stayed at 65–75%.\n• Now: each route is calculated about 30% faster, the queue empties and x3 runs at 75–90%. TM:PE works as before.\n• Also: speed returns faster after a slowdown, and cars waiting to leave buildings cost less CPU.");

        internal static void PokazWMenu()
        {
            var zapisana = Zapisana;
            if (zapisana == Mod.Wersja) return;
            WspolnePowitanie.Zglos(Mod.Nazwa, Mod.Wersja, zapisana != null, () => Zmiany, () => new[]
            {
                Mod.T("Gra liczy prawie całe miasto na jednym rdzeniu procesora. Ten mod rozkłada pojazdy, pieszych i budynki na wiele rdzeni oraz usuwa źródła ścinek. W mieście nic się nie zmienia – te same zasady, ten sam ruch, nic nie jest zapisywane w zapisie gry.",
                      "The game simulates almost the whole city on one CPU core. This mod spreads vehicles, pedestrians and buildings over many cores and removes sources of stutter. Nothing in your city changes – same rules, same traffic, nothing is stored in your save."),
                Mod.T("• Alt+W – okno podglądu: ile czasu zajmuje każda część symulacji.\n• Opcje → " + Mod.Nazwa + " – każdą część można wyłączyć; wątki dobierane automatycznie.\n• Zgodny z TM:PE, naszymi modami i 81 Tiles 2. Gdy inny mod zmienia tę samą część gry, ta część sama się wyłącza.",
                      "• Alt+W – overview window: how long each part of the simulation takes.\n• Options → " + Mod.Nazwa + " – every part can be turned off; threads are chosen automatically.\n• Compatible with TM:PE, our mods and 81 Tiles 2. If another mod changes the same part of the game, that part turns itself off."),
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
