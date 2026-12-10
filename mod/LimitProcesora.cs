using UnityEngine;

namespace Watki
{
    // Bezpieczna granica użycia procesora: gra z modem uruchamia najwyżej tyle stale pracujących wątków, ile mieści się
    // w Procent% wątków CPU – reszta zostaje dla systemu i innych programów. Gdy miasto rośnie, symulacja zwalnia,
    // zamiast zajmować cały procesor (tak jak gra bez moda zwalnia na jednym wątku).
    // Podział budżetu: obraz + mapy wpływów (2), trasy (~1/3 reszty, 4–8; gra ma 4), symulacja z robotnikami (reszta).
    // 24 wątki CPU, 75% → 18: obraz+mapy 2, trasy 6, symulacja 10 (wątek symulacji + 9 robotników).
    internal static class LimitProcesora
    {
        // Ustawienie gracza (opcje moda, Watki.txt „procent_cpu”), 50–80%; zmiana działa po ponownym uruchomieniu gry.
        // Maks 80% (08.12): przy 100% symulacja zajmowała cały procesor i przycinał się obraz i inne programy na komputerze.
        // Starsze Watki.txt z wartością > 80 są przycinane do 80 przez Procent.
        internal const int Domyslnie = 75, Min = 50, Max = 80;
        static int procent = Domyslnie;
        internal static int Procent { get => procent; set => procent = Mathf.Clamp(value, Min, Max); }

        // Liczba wątków CPU. Test słabszych procesorów (tylko tryb dewelopera): Watki.txt test_cpu=N udaje N wątków
        // (razem z ograniczeniem procesu gry do N wątków w Menedżerze zadań / affinity).
        internal static int TestCpu;
        internal static int Cpu => Scinki.TrybDewelopera && TestCpu > 0 ? Mathf.Min(TestCpu, SystemInfo.processorCount) : SystemInfo.processorCount;

        static int Budzet => Mathf.Max(4, Mathf.RoundToInt(Cpu * Procent / 100f));

        internal static int Trasy
        {
            get
            {
                // Dolna granica = tyle, ile gra tworzy sama (min(wątki CPU / 2, 4)): na słabych procesorach (4–6 wątków)
                // mod nie dokłada tras ponad to, co ma gra – dokłada dopiero, gdy budżet na to pozwala.
                int reszta = Budzet - 2;
                return Mathf.Clamp(reszta / 2, TrasyGry, 8);
            }
        }

        // Udział tras przy liczeniu wątków symulacji (stary podział). Trasy dostały więcej (połowę reszty), bo pracują
        // bez przerwy i ich brak usypia symulację; robotnicy symulacji połowę klatki śpią, więc zostają bez zmian.
        static int TrasyDoPodzialu => Mathf.Clamp((Budzet - 2) / 3 + 1, 4, 8);

        // Wątki tras gry bez moda (PathManager.Awake): min(wątki CPU / 2, 4), co najmniej 1.
        static int TrasyGry => Mathf.Clamp(Cpu / 2, 1, 4);

        // Na słabszych procesorach trasy gry (4) zjadłyby cały budżet – symulacja dostaje wtedy co najmniej 3 wątki
        // (trasy liczą tam zrywami, nie stale). 8 wątków CPU → 3, 12 → 3, 16 → 5, 24 → 10, 32 → 15.
        internal static int Symulacja => Mathf.Clamp(Mathf.Max(Budzet - 2 - TrasyDoPodzialu,Cpu <= 4 ? 1 : Mathf.Min(4, Cpu / 2)), 1, 58);
        // 4 wątki CPU → 1 (bez robotników): pomiar 08.12 (4 wątki, 1,36 mln, A/B co 10 s) – 2 wątki symulacji 21,9% vs 1 wątek
        // 21,3% prędkości (szum), FPS 21 vs 24. Narzut blokad zjada zysk; zostają lekkie przyspieszenia (pętle, równe tempo, drzewa).

        // Dodatkowi robotnicy na czas, gdy wątki tras mają mało pracy (TrasyTmpe). Na słabszych procesorach (< 12 wątków) – 0.
        // 24 wątki CPU, 75%: 18 − obraz i mapy 2 − wątek symulacji 1 = 15 na trasy i robotników; robotników 9–13.
        internal static int WolnePoTrasach(double tras) => Budzet - 3 - Mathf.CeilToInt((float)tras);
        internal static int ZapasRobotnikow => Cpu < 12 ? 0 : Mathf.Clamp(Budzet - 3 - (Symulacja - 1), 0, 4);

        // Słaby procesor (≤ 8 wątków): minimum symulacji = połowa wątków CPU (4 → 2, 6 → 3, 8 → 4), żeby mod nadal
        // przyspieszał, ale robotnicy i mapy wpływów pracują z NORMALNYM priorytetem – nie wypierają wątku obrazu (FPS),
        // tylko korzystają z wolnego czasu procesora. Na mocnych CPU zostaje AboveNormal (wolne rdzenie są zawsze).
        internal static bool Slaby => Cpu <= 8;
        internal static System.Threading.ThreadPriority PriorytetPomocnikow =>
            Slaby || Stream.Wykryty ? System.Threading.ThreadPriority.Normal : System.Threading.ThreadPriority.AboveNormal;
    }
}
