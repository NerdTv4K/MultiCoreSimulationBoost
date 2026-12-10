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
            "• Naprawione animacje: ogień, dym, chodzący ludzie, deszcz i pioruny mają znów normalną szybkość.\n• Dlaczego: nasz mod wyrównuje tempo symulacji, ale nie dopasowaliśmy do niego tempa animacji. Na x1 animacje szły nawet ok. 5 razy za szybko.\n• Było: płomienie i dym znikały niemal od razu, więc ognia prawie nie było widać, a nogi ludzi ruszały się dziwnie.\n• Jest: animacje idą w tym samym tempie co symulacja. W naszym teście ogień i dym wyglądają jak w grze bez moda.\n• Z wersji 1.3.0: zgodny z TM:PE. Gdyby pojawiły się błędy, zgłoś je na Discordzie.",
            "• Fixed animations: fire, smoke, walking people, rain and lightning run at normal speed again.\n• Why: our mod evens out the simulation pace, but we did not match the animation pace to it. At x1 animations ran up to about 5 times too fast.\n• Before: flames and smoke disappeared almost at once, so fire was hardly visible, and people's legs moved strangely.\n• Now: animations keep the same pace as the simulation. In our test fire and smoke look like in the game without the mod.\n• From 1.3.0: compatible with TM:PE. Please report any errors on Discord.");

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
