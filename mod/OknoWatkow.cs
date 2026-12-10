using System;
using ColossalFramework.UI;
using UnityEngine;

namespace Watki
{
    // Okno podglądu wątków we wspólnym stylu NerdTV (zielony „miejski”).
    // Góra: prędkość, wykres wątku symulacji. Środek: każdy wątek procesora (obciążenie, typ rdzenia P/E, która część gry
    // na nim liczyła). Dół: każdy wątek gry – na co idzie jego czas (pojazdy, piesi, budynki, mieszkańcy, czekanie na blokadę).
    public sealed class OknoWatkow : UIPanel
    {
        private const float Szerokosc = 600f;
        private const float WysokoscNaglowka = 44f;
        private const float WysokoscStopki = 24f;
        private const float Margines = 16f;
        private const float WysokoscWykresu = 52f;
        private const float WysokoscRdzenia = 38f;
        private const float WierszWatku = 14f;
        private const float SzerokoscNazwy = 120f;
        private const float SzerokoscWartosci = 84f;
        private const int NaRzad = 12;
        private const int PikseleWiersza = 4;   // 3 px paska + 1 px przerwy

        // Wspólny styl okien modów NerdTV.
        private static readonly Color32 Zielony = new Color32(151, 196, 89, 255);     // #97c459
        private static readonly Color32 Zolty = new Color32(239, 159, 39, 255);       // #ef9f27
        private static readonly Color32 Czerwony = new Color32(226, 75, 74, 255);     // #e24b4a
        private static readonly Color32 KolorSekcji = new Color32(192, 221, 151, 255);// #c0dd97
        private static readonly Color32 KolorOpisu = new Color32(234, 243, 222, 255); // #eaf3de
        private static readonly Color32 TloOkna = new Color32(31, 42, 34, 255);       // #1f2a22
        private static readonly Color32 TloNaglowka = new Color32(59, 109, 17, 255);  // #3b6d11
        private static readonly Color32 TloStopki = new Color32(24, 33, 26, 255);     // #18211a
        private static readonly Color32 TekstZnaczka = new Color32(39, 80, 10, 255);  // #27500a
        private static readonly Color32 TloPaska = new Color32(51, 64, 47, 255);      // #33402f
        private static readonly Color32 Przezroczysty = new Color32(0, 0, 0, 0);
        private static readonly Color32 Niebieski = new Color32(93, 173, 226, 255);
        private static readonly Color32 Fiolet = new Color32(175, 122, 197, 255);
        private static readonly Color32 Turkus = new Color32(72, 201, 176, 255);
        private static readonly Color32 ZoltyJasny = new Color32(255, 214, 90, 255);
        private static readonly Color32 Szary = new Color32(112, 124, 108, 255);

        // Kolumny paska wątku (jak Podglad.KOL): pojazdy, piesi, budynki, mieszkańcy, czekanie na blokadę, inna praca.
        private static readonly Color32[] KoloryPracy = { Niebieski, Zielony, Zolty, Fiolet, Czerwony, new Color32(122, 98, 40, 255), Szary };
        // Części gry na rdzeniach (bity Podglad.Kto): symulacja, robotnicy, trasy, mapy wpływów, obraz; potem „inne programy”.
        private static readonly Color32[] KoloryCzesci = { ZoltyJasny, Zielony, Niebieski, Turkus, Fiolet };
        // Kolor wiersza prostego wątku wg rodzaju: 0 symulacja, 1 robotnik, 2 mapy, 3 trasy, 4 obraz.
        private static readonly Color32[] KolorRodzaju = { ZoltyJasny, Zielony, Turkus, Niebieski, Fiolet };

        internal Podglad Dane;
        private UILabel linia1, linia2, linia3, opisRdzeni;
        private UITextureSprite wykresSym, rdzenie, watki;
        private Texture2D teksturaSym, teksturaRdzeni, teksturaWatkow;
        private Color32[] pikseleSym, pikseleRdzeni, pikseleWatkow;
        private UILabel[] nazwyRdzeni, procRdzeni, nazwyWatkow, wartosciWatkow;
        private int ileRdzeni, rzedow, maxWierszy;
        private float szerKomorki;
        private const int TexKomorka = 16, TexWys = 32, TexWatkiSzer = 200;

        public override void Start()
        {
            base.Start();
            name = "Watki_OknoWatkow";
            backgroundSprite = "GenericPanelWhite";
            color = TloOkna;
            width = Szerokosc;
            canFocus = true;
            isInteractive = true;

            var naglowek = AddUIComponent<UIPanel>();
            naglowek.backgroundSprite = "GenericPanelWhite";
            naglowek.color = TloNaglowka;
            naglowek.size = new Vector2(Szerokosc, WysokoscNaglowka);
            naglowek.relativePosition = Vector3.zero;

            var tytul = AddUIComponent<UILabel>();
            tytul.text = Mod.Nazwa;
            tytul.textScale = 1.15f;
            tytul.textColor = KolorOpisu;
            tytul.relativePosition = new Vector3(Margines, 13f);

            var znaczek = AddUIComponent<UILabel>();
            znaczek.text = "NerdTV";
            znaczek.textScale = .75f;
            znaczek.textColor = TekstZnaczka;
            znaczek.backgroundSprite = "GenericPanelWhite";
            znaczek.color = KolorOpisu;
            znaczek.autoSize = false;
            znaczek.size = new Vector2(62f, 20f);
            znaczek.textAlignment = UIHorizontalAlignment.Center;
            znaczek.verticalAlignment = UIVerticalAlignment.Middle;
            znaczek.padding = new RectOffset(0, 0, 3, 0);
            znaczek.relativePosition = new Vector3(Szerokosc - 112f, 14f);

            var uchwyt = AddUIComponent<UIDragHandle>();
            uchwyt.target = this;
            uchwyt.relativePosition = Vector3.zero;
            uchwyt.size = new Vector2(Szerokosc - 44f, WysokoscNaglowka);
            uchwyt.eventMouseUp += (c, e) => Podglad.ZapiszPozycje(relativePosition);

            var zamknij = AddUIComponent<UIButton>();
            zamknij.normalBgSprite = "buttonclose";
            zamknij.hoveredBgSprite = "buttonclosehover";
            zamknij.pressedBgSprite = "buttonclosepressed";
            zamknij.size = new Vector2(32f, 32f);
            zamknij.relativePosition = new Vector3(Szerokosc - 40f, 6f);
            zamknij.eventClick += (c, e) => Podglad.Widoczny = false;

            float y = WysokoscNaglowka + 10f;
            linia1 = Opis(y); y += 20f;
            linia2 = Opis(y); y += 20f;
            linia3 = Opis(y); y += 26f;

            y = Sekcja(Mod.T("Wątek symulacji – ostatnia minuta (czerwone = odśmiecanie pamięci)", "Simulation thread – last minute (red = garbage collection)"), y);
            teksturaSym = NowaTekstura(Podglad.HIST, 32, out pikseleSym);
            wykresSym = Obraz(teksturaSym, y, WysokoscWykresu); y += WysokoscWykresu + 12f;

            // ---------- procesor ----------
            ileRdzeni = Mathf.Max(1, Dane != null ? Dane.IleRdzeni : SystemInfo.processorCount);
            rzedow = (ileRdzeni + NaRzad - 1) / NaRzad;
            int kolumn = Mathf.Min(ileRdzeni, NaRzad);
            y = Sekcja(Mod.T("Procesor – każdy wątek na żywo (kolor = co gra na nim liczyła)", "CPU – every hardware thread live (colour = what the game ran there)"), y);
            opisRdzeni = Opis(y); opisRdzeni.textScale = .72f; opisRdzeni.textColor = KolorSekcji; y += 18f;
            szerKomorki = (Szerokosc - 2 * Margines) / NaRzad;
            float wysRzedu = WysokoscRdzenia + 28f;
            teksturaRdzeni = NowaTekstura(NaRzad * TexKomorka, rzedow * TexWys, out pikseleRdzeni);
            nazwyRdzeni = new UILabel[ileRdzeni];
            procRdzeni = new UILabel[ileRdzeni];
            // Tekstura rdzeni: każdy rząd to TexWys pikseli, z czego słupek zajmuje górne ~70%; pod słupkiem miejsce na podpisy.
            rdzenie = Obraz(teksturaRdzeni, y, rzedow * wysRzedu);
            for (int i = 0; i < ileRdzeni; i++)
            {
                int rz = i / NaRzad, k = i % NaRzad;
                float x = Margines + k * szerKomorki;
                float yr = y + rz * wysRzedu;
                procRdzeni[i] = Etykieta(x, yr + WysokoscRdzenia * .5f - 7f, szerKomorki - 4f, .62f, UIHorizontalAlignment.Center);
                nazwyRdzeni[i] = Etykieta(x, yr + WysokoscRdzenia + 3f, szerKomorki - 4f, .68f, UIHorizontalAlignment.Center);
            }
            y += rzedow * wysRzedu + 2f;
            y = Legenda(y, new[] { Mod.T("symulacja", "simulation"), Mod.T("robotnicy", "workers"), Mod.T("trasy", "pathfinding"), Mod.T("mapy wpływów", "influence maps"), Mod.T("obraz", "rendering"), Mod.T("inne programy", "other programs") },
                new[] { ZoltyJasny, Zielony, Niebieski, Turkus, Fiolet, Szary }) + 8f;

            // ---------- wątki gry ----------
            y = Sekcja(Mod.T("Wątki gry – na co idzie czas każdego z nich", "Game threads – where each one spends its time"), y);
            // Wiersze: symulacja + robotnicy (Watki), mapy wpływów, każdy wątek tras (gra 4, z naszym modem Sciezki.Docelowo), obraz.
            int tras = Mathf.Max(4, Sciezki.Wlaczone ? Sciezki.Docelowo : 4);
            maxWierszy = Mathf.Min(Podglad.MAXWIERSZY, Mathf.Max(1, PojazdyRownolegle.Watki) + 1 + tras + 1);
            teksturaWatkow = NowaTekstura(TexWatkiSzer, maxWierszy * PikseleWiersza, out pikseleWatkow);
            float szerPaska = Szerokosc - 2 * Margines - SzerokoscNazwy - SzerokoscWartosci - 8f;
            watki = AddUIComponent<UITextureSprite>();
            watki.texture = teksturaWatkow;
            watki.size = new Vector2(szerPaska, maxWierszy * WierszWatku);
            watki.relativePosition = new Vector3(Margines + SzerokoscNazwy, y + 2f);
            nazwyWatkow = new UILabel[maxWierszy];
            wartosciWatkow = new UILabel[maxWierszy];
            for (int r = 0; r < maxWierszy; r++)
            {
                nazwyWatkow[r] = Etykieta(Margines, y + r * WierszWatku, SzerokoscNazwy - 4f, .68f, UIHorizontalAlignment.Left);
                wartosciWatkow[r] = Etykieta(Szerokosc - Margines - SzerokoscWartosci, y + r * WierszWatku, SzerokoscWartosci, .68f, UIHorizontalAlignment.Right);
            }
            y += maxWierszy * WierszWatku + 6f;
            y = Legenda(y, new[] { Mod.T("pojazdy", "vehicles"), Mod.T("piesi", "pedestrians"), Mod.T("budynki", "buildings"), Mod.T("mieszkańcy", "citizens"), Mod.T("czeka na blokadę", "waiting for lock"), Mod.T("czeka na resztę wątków", "waiting for other threads"), Mod.T("inna praca", "other work") },
                KoloryPracy) + 8f;

            var stopka = AddUIComponent<UIPanel>();
            stopka.backgroundSprite = "GenericPanelWhite";
            stopka.color = TloStopki;
            stopka.size = new Vector2(Szerokosc, WysokoscStopki);
            stopka.relativePosition = new Vector3(0f, y);
            var tekstStopki = stopka.AddUIComponent<UILabel>();
            tekstStopki.text = "v" + Mod.Wersja + " · Alt+W – " + Mod.T("pokaż/ukryj", "show/hide") + " · " + Mod.T("wartości: % jednego wątku procesora", "values: % of one CPU thread");
            tekstStopki.textScale = .72f;
            tekstStopki.textColor = KolorSekcji;
            tekstStopki.relativePosition = new Vector3(Margines, 5f);
            height = y + WysokoscStopki;

            var poz = Podglad.WczytajPozycje();
            relativePosition = poz ?? new Vector3(40f, 80f);
            // Okno wyższe niż ekran po zmianie rozmiaru – dociągnij do góry.
            var v = GetUIView();
            if (v != null && relativePosition.y + height > v.fixedHeight) relativePosition = new Vector3(relativePosition.x, Mathf.Max(0f, v.fixedHeight - height));
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            if (teksturaSym != null) Destroy(teksturaSym);
            if (teksturaRdzeni != null) Destroy(teksturaRdzeni);
            if (teksturaWatkow != null) Destroy(teksturaWatkow);
        }

        private UILabel Opis(float y)
        {
            var l = AddUIComponent<UILabel>();
            l.textScale = .82f;
            l.textColor = KolorOpisu;
            l.relativePosition = new Vector3(Margines, y);
            return l;
        }

        private UILabel Etykieta(float x, float y, float w, float skala, UIHorizontalAlignment wyr)
        {
            var l = AddUIComponent<UILabel>();
            l.autoSize = false;
            l.size = new Vector2(w, 14f);
            l.textScale = skala;
            l.textColor = KolorOpisu;
            l.textAlignment = wyr;
            l.relativePosition = new Vector3(x, y);
            return l;
        }

        private float Sekcja(string tekst, float y)
        {
            var l = AddUIComponent<UILabel>();
            l.text = tekst;
            l.textScale = .8f;
            l.textColor = KolorSekcji;
            l.relativePosition = new Vector3(Margines, y);
            return y + 20f;
        }

        private float Legenda(float y, string[] nazwy, Color32[] kolory)
        {
            float x = Margines;
            for (int i = 0; i < nazwy.Length; i++)
            {
                var l = AddUIComponent<UILabel>();
                l.text = nazwy[i];
                l.textScale = .68f;
                l.textColor = KolorOpisu;
                // Najpierw szerokość napisu: gdy pozycja nie zmieści się do prawej krawędzi – nowy wiersz (żaden napis nie wystaje).
                if (x > Margines && x + 14f + l.width > Szerokosc - Margines) { x = Margines; y += 16f; }
                var kw = AddUIComponent<UIPanel>();
                kw.backgroundSprite = "GenericPanelWhite";
                kw.color = kolory[i];
                kw.size = new Vector2(10f, 10f);
                kw.relativePosition = new Vector3(x, y + 3f);
                l.relativePosition = new Vector3(x + 14f, y + 1f);
                x += 14f + l.width + 12f;
            }
            return y + 16f;
        }

        private static Texture2D NowaTekstura(int w, int h, out Color32[] piksele)
        {
            piksele = new Color32[w * h];
            return new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        }

        private UITextureSprite Obraz(Texture2D t, float y, float wys)
        {
            var s = AddUIComponent<UITextureSprite>();
            s.texture = t;
            s.size = new Vector2(Szerokosc - 2 * Margines, wys);
            s.relativePosition = new Vector3(Margines, y);
            return s;
        }

        // Wywoływane przez Podglad co 0,5 s (wątek główny).
        internal void Odswiez()
        {
            if (Dane == null || linia1 == null) return;
            var d = Dane;
            linia1.text = string.Format(Mod.T("Prędkość symulacji: {0:F0}% docelowej   ·   FPS: {1:F0}", "Simulation speed: {0:F0}% of target   ·   FPS: {1:F0}"), d.PredkoscProc, d.Fps);
            linia2.text = string.Format(Mod.T("Wątek symulacji: {0:F0}%   ·   gra używa {1} z {2} wątków CPU", "Simulation thread: {0:F0}%   ·   game uses {1} of {2} CPU threads"),
                Mathf.Min(d.SymProc, 100f), Mod.PL ? (d.ProcesSuma / 100f).ToString("F1").Replace('.', ',') : (d.ProcesSuma / 100f).ToString("F1"), SystemInfo.processorCount);
            linia3.text = string.Format(Mod.T("Odśmiecanie pamięci: {0}/min   ·   najdłuższa klatka: {1:F0} ms", "Garbage collection: {0}/min   ·   longest frame: {1:F0} ms"), d.GcMinuta, d.KlatkaMaxOst);

            RysujSym();
            odswiezono = true;
        }

        // Płynność: wartości na ekranie co klatkę obrazu dojeżdżają do ostatniego pomiaru, tekstury rysowane na nowo co klatkę
        // (są małe – ok. 20 tys. pikseli), napisy 10 razy na sekundę.
        private readonly float[] pokazObc = new float[Podglad.MAXR];
        private readonly float[] pokazPas = new float[Podglad.MAXWIERSZY * Podglad.KOL];
        private readonly float[] pokazCpu = new float[Podglad.MAXWIERSZY];
        private bool odswiezono;
        private float doNapisow;

        public override void Update()
        {
            base.Update();
            if (!isVisible || Dane == null || pikseleRdzeni == null || !odswiezono) return;
            var d = Dane;
            float dt = Time.unscaledDeltaTime;
            float a = 1f - Mathf.Exp(-dt * 5f);
            for (int i = 0; i < ileRdzeni; i++) pokazObc[i] += (d.Obciazenie[i] - pokazObc[i]) * a;
            for (int i = 0; i < pokazPas.Length; i++) pokazPas[i] += (d.Pasek[i] - pokazPas[i]) * a;
            for (int i = 0; i < pokazCpu.Length; i++) pokazCpu[i] += (d.CpuWiersza[i] - pokazCpu[i]) * a;
            doNapisow -= dt;
            bool napisy = doNapisow <= 0f;
            if (napisy) doNapisow = 0.1f;
            RysujRdzenie(d, napisy);
            RysujWatki(d, napisy);
        }

        private void RysujSym()
        {
            int H = Podglad.HIST, W = 32;
            for (int k = 0; k < H; k++)
            {
                int i = Dane.Indeks(k);
                bool gc = Dane.HistGC[i];
                int wys = Mathf.RoundToInt(Mathf.Clamp01(Dane.HistSym[i] / 100f) * W);
                for (int r = 0; r < W; r++)
                    pikseleSym[r * H + k] = r < wys ? Zielony : gc ? Czerwony : TloPaska;
            }
            teksturaSym.SetPixels32(pikseleSym);
            teksturaSym.Apply(false);
        }

        private void RysujRdzenie(Podglad d, bool napisy)
        {
            int tw = NaRzad * TexKomorka, th = rzedow * TexWys;
            for (int i = 0; i < pikseleRdzeni.Length; i++) pikseleRdzeni[i] = Przezroczysty;
            // Wysokość słupka w pikselach tekstury: górne WysokoscRdzenia z (WysokoscRdzenia + 28) każdego rzędu.
            int slupek = Mathf.RoundToInt(TexWys * WysokoscRdzenia / (WysokoscRdzenia + 28f));
            int p = 0, e = 0;
            float sumaGra = 0;
            for (int i = 0; i < ileRdzeni; i++)
            {
                int rz = i / NaRzad, k = i % NaRzad;
                int kto = d.KtoPokaz[i];
                Color32 kol = Szary;
                for (int b = 0; b < KoloryCzesci.Length; b++) if ((kto & (1 << b)) != 0) { kol = KoloryCzesci[b]; break; }
                float v = pokazObc[i];
                int wys = Mathf.RoundToInt(Mathf.Clamp01(v / 100f) * (slupek - 3));
                int gora = th - rz * TexWys;                // górny wiersz pikseli rzędu (tekstura liczona od dołu)
                int dol = gora - slupek;
                for (int x = 1; x < TexKomorka - 1; x++)
                {
                    int tx = k * TexKomorka + x;
                    for (int r = 0; r < slupek - 3; r++)
                        pikseleRdzeni[(dol + r) * tw + tx] = r < wys ? kol : TloPaska;
                    // Na górze słupka pasek wszystkich części gry, które tu liczyły (każda swoim kolorem).
                    int ile = 0;
                    for (int b = 0; b < KoloryCzesci.Length; b++) if ((kto & (1 << b)) != 0) ile++;
                    Color32 pk = TloPaska;
                    if (ile > 0)
                    {
                        int seg = (x - 1) * ile / (TexKomorka - 2), n = 0;
                        for (int b = 0; b < KoloryCzesci.Length; b++) if ((kto & (1 << b)) != 0) { if (n++ == seg) { pk = KoloryCzesci[b]; break; } }
                    }
                    pikseleRdzeni[(gora - 2) * tw + tx] = pk;
                    pikseleRdzeni[(gora - 1) * tw + tx] = pk;
                }
                if (kto != 0) sumaGra += v;
                if (!napisy) continue;
                bool wyd = d.Wydajny[i];
                string nazwa = d.Hybrydowy ? (wyd ? "P" + (++p) : "E" + (++e)) : "#" + (i + 1);
                nazwyRdzeni[i].text = nazwa;
                nazwyRdzeni[i].textColor = d.Hybrydowy && !wyd ? (Color32)KolorSekcji : KolorOpisu;
                procRdzeni[i].text = v.ToString("F0") + "%";
            }
            teksturaRdzeni.SetPixels32(pikseleRdzeni);
            teksturaRdzeni.Apply(false);
            if (!napisy) return;
            float srednio = 0;
            for (int i = 0; i < ileRdzeni; i++) srednio += pokazObc[i];
            srednio /= ileRdzeni;
            opisRdzeni.text = (d.Hybrydowy
                ? string.Format(Mod.T("{0} wątków: P = wydajne rdzenie ({1}), E = energooszczędne ({2})", "{0} threads: P = performance cores ({1}), E = efficiency cores ({2})"), ileRdzeni, p, e)
                : string.Format(Mod.T("{0} wątków procesora", "{0} CPU threads"), ileRdzeni))
                + string.Format(Mod.T("   ·   średnie obciążenie {0:F0}%", "   ·   average load {0:F0}%"), srednio);
        }

        private void RysujWatki(Podglad d, bool napisy)
        {
            int tw = TexWatkiSzer, th = maxWierszy * PikseleWiersza;
            for (int i = 0; i < pikseleWatkow.Length; i++) pikseleWatkow[i] = Przezroczysty;
            int ile = Mathf.Min(d.IleWierszy, maxWierszy);
            int pNr = 0, eNr = 0;
            // Numery P/E jak w siatce rdzeni.
            int[] nazwaRdz = new int[Podglad.MAXR];
            for (int i = 0; i < ileRdzeni; i++) nazwaRdz[i] = d.Wydajny[i] ? ++pNr : -(++eNr);
            for (int r = 0; r < maxWierszy; r++)
            {
                bool jest = r < ile;
                nazwyWatkow[r].isVisible = jest;
                wartosciWatkow[r].isVisible = jest;
                if (!jest) continue;
                int gora = th - r * PikseleWiersza;
                int x = 0;
                bool prosty = d.RodzajWiersza[r] >= 2;
                for (int k = 0; k < Podglad.KOL; k++)
                {
                    int dl = Mathf.RoundToInt(pokazPas[r * Podglad.KOL + k] * tw);
                    Color32 kol = k == Podglad.KOL - 1 && (prosty || d.RodzajWiersza[r] == 0) ? KolorRodzaju[d.RodzajWiersza[r]] : KoloryPracy[k];
                    for (int j = 0; j < dl && x < tw; j++, x++) Pion(tw, gora, x, kol);
                }
                for (; x < tw; x++) Pion(tw, gora, x, TloPaska);
                if (!napisy) continue;
                nazwyWatkow[r].text = d.NazwaWiersza[r];
                int rd = d.RdzenWiersza[r] - 1;
                string gdzie = rd < 0 || rd >= ileRdzeni ? "" : !d.Hybrydowy ? "  #" + (rd + 1) : nazwaRdz[rd] > 0 ? "  P" + nazwaRdz[rd] : "  E" + (-nazwaRdz[rd]);
                wartosciWatkow[r].text = pokazCpu[r].ToString("F0") + "%" + gdzie;
                wartosciWatkow[r].textColor = d.Hybrydowy && rd >= 0 && rd < ileRdzeni && !d.Wydajny[rd] ? (Color32)Zolty : KolorOpisu;
            }
            teksturaWatkow.SetPixels32(pikseleWatkow);
            teksturaWatkow.Apply(false);
        }

        private void Pion(int tw, int gora, int x, Color32 kol)
        {
            for (int j = 1; j < PikseleWiersza; j++) pikseleWatkow[(gora - j) * tw + x] = kol;
        }
    }
}
