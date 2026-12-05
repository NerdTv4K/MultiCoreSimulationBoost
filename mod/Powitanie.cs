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
            "• Krótsze wczytywanie miasta: na samym końcu wczytywania mod rezerwował zapas pamięci (balast, dzięki któremu rzadziej są ścinki) i to trwało ok. 0,75 s, bo Windows musi wyzerować te bloki. Teraz robi to wątek w tle, już w trakcie gry.\n• Symulacja bez zmian.",
            "• Shorter city loading: at the very end of loading the mod reserved a memory reserve (ballast, which makes stutters rarer) and it took about 0.75 s, because Windows has to zero these blocks. Now a background thread does it, already while you play.\n• Simulation unchanged.");

        internal static void PokazWMenu()
        {
            var zapisana = Zapisana;
            if (zapisana == Mod.Wersja) return;
            WspolnePowitanie.Zglos(Mod.Nazwa, Mod.Wersja, zapisana != null, () => Zmiany, () => new[]
            {
                Mod.T("Gra liczy prawie całe miasto na jednym rdzeniu procesora. Ten mod rozkłada pojazdy, pieszych i budynki na wiele rdzeni oraz usuwa źródła ścinek. W mieście nic się nie zmienia – te same zasady, ten sam ruch, nic nie jest zapisywane w zapisie gry.",
                      "The game simulates almost the whole city on one CPU core. This mod spreads vehicles, pedestrians and buildings over many cores and removes sources of stutter. Nothing in your city changes – same rules, same traffic, nothing is stored in your save."),
                Mod.T("• Alt+W – okno podglądu: ile czasu zajmuje każda część symulacji.\n• Opcje → " + Mod.Nazwa + " – każdą część można wyłączyć; liczba wątków: Automatycznie (zalecane).\n• Gdy inny mod zmienia tę samą część gry (np. TM:PE), ta część sama się wyłącza.",
                      "• Alt+W – overview window: how long each part of the simulation takes.\n• Options → " + Mod.Nazwa + " – every part can be turned off; thread count: Automatic (recommended).\n• If another mod changes the same part of the game (e.g. TM:PE), that part turns itself off."),
                Mod.T("Wersja TEST – zrób kopię zapisów. Problemy zgłaszaj na Discordzie (procesor, lista modów, output_log.txt).",
                      "TEST version – back up your saves. Report problems on Discord (CPU, mod list, output_log.txt)."),
            }, () => File.WriteAllText(Plik, Mod.Wersja), Teksty);
        }

        internal static void Usun() => WspolnePowitanie.Usun();

        internal static TekstyOkna Teksty() => Mod.PL
            ? new TekstyOkna
            {
                Witaj = "Witaj w {0}!", Zaktualizowano = "{0} – zaktualizowano do {1}",
                WitajWiele = "Witaj w modach NerdTV!", AktualizacjeWiele = "Mody NerdTV – co nowego",
                CoNowego = "Co nowego:", Nowy = "nowy", Pozniej = "Przypomnij później", NiePokazuj = "Nie pokazuj więcej",
            }
            : new TekstyOkna();
    }
}
