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
            "• Pełna współpraca z naszym modem Steady Taxes 1.1.0 (podatki dzielnic).\n• Co się działo: z tym modem fabryki były liczone po kolei, a nie na wielu rdzeniach.\n• Dlaczego: nasz mod nie znał jeszcze jego kodu, więc na wszelki wypadek nie puszczał go na wiele wątków naraz.\n• Teraz: sprawdziliśmy ten kod i fabryki znów liczą się równolegle.\n• Nie masz Steady Taxes? Dla Ciebie nic się nie zmienia.",
            "• Works at full speed with our mod Steady Taxes 1.1.0 (district taxes).\n• What happened: with that mod, factories were calculated one at a time instead of on many cores.\n• Why: this mod did not know its code yet, so to be safe it did not run it on several threads at once.\n• Now: we checked that code, and factories run in parallel again.\n• No Steady Taxes? Nothing changes for you.");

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
