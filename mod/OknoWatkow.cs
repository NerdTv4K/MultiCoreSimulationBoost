using System;
using ColossalFramework.UI;
using UnityEngine;

namespace Watki
{
    // Okno podglądu wątków we wspólnym stylu NerdTV (zielony „miejski”) – ten sam układ co okno limitów w Limit Changerze.
    public sealed class OknoWatkow : UIPanel
    {
        private const float Szerokosc = 540f;
        private const float WysokoscNaglowka = 44f;
        private const float WysokoscStopki = 24f;
        private const float Margines = 16f;
        private const float WysokoscWykresu = 64f;
        private const float WysokoscWiersza = 24f;
        private const float SzerokoscNazwy = 236f;
        private const float SzerokoscWartosci = 56f;

        // Wspólny styl okien modów NerdTV.
        private static readonly Color32 Zielony = new Color32(151, 196, 89, 255);     // #97c459 pasek
        private static readonly Color32 Zolty = new Color32(239, 159, 39, 255);       // #ef9f27 ostrzeżenie
        private static readonly Color32 Czerwony = new Color32(226, 75, 74, 255);     // #e24b4a GC / krytyczne
        private static readonly Color32 KolorSekcji = new Color32(192, 221, 151, 255);// #c0dd97
        private static readonly Color32 KolorOpisu = new Color32(234, 243, 222, 255); // #eaf3de
        private static readonly Color32 TloOkna = new Color32(31, 42, 34, 255);       // #1f2a22
        private static readonly Color32 TloNaglowka = new Color32(59, 109, 17, 255);  // #3b6d11
        private static readonly Color32 TloStopki = new Color32(24, 33, 26, 255);     // #18211a
        private static readonly Color32 TekstZnaczka = new Color32(39, 80, 10, 255);  // #27500a
        private static readonly Color32 TloPaska = new Color32(51, 64, 47, 255);      // #33402f

        internal static string[] NazwyWierszy => new[]
        {
            Mod.T("Symulacja (wątek symulacji)", "Simulation (main sim thread)"), Mod.T("Obraz, interfejs, mody", "Rendering, UI, mods"),
            Mod.T("Mapy wpływów", "Influence maps"), Mod.T("Robotnicy symulacji", "Simulation workers"),
            Mod.T("Wyszukiwanie tras", "Pathfinding"), Mod.T("Pozostałe wątki gry", "Other game threads"),
        };

        internal Podglad Dane;
        private UILabel linia1, linia2, linia3;
        private UITextureSprite wykresSym, wykresKlatki;
        private Texture2D teksturaSym, teksturaKlatki;
        private Color32[] pikseleSym, pikseleKlatki;
        private readonly UIPanel[] wypelnienie = new UIPanel[6];
        private readonly UILabel[] wartosc = new UILabel[6];
        private float szerokoscPaska;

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
            linia1 = Opis(y); y += 22f;
            linia2 = Opis(y); y += 22f;
            linia3 = Opis(y); y += 30f;

            y = Sekcja(Mod.T("Wątek symulacji – ostatnia minuta (czerwone = odśmiecanie)", "Simulation thread – last minute (red = garbage collection)"), y);
            wykresSym = Wykres(y, out teksturaSym, out pikseleSym); y += WysokoscWykresu + 10f;
            y = Sekcja(Mod.T("Najdłuższa klatka obrazu (skala 0–250 ms)", "Longest frame (scale 0–250 ms)"), y);
            wykresKlatki = Wykres(y, out teksturaKlatki, out pikseleKlatki); y += WysokoscWykresu + 12f;

            y = Sekcja(Mod.T("Ile wątków procesora zajmuje każda część gry", "CPU threads used by each part of the game"), y);
            szerokoscPaska = Szerokosc - 2 * Margines - SzerokoscNazwy - SzerokoscWartosci - 8f;
            for (int i = 0; i < NazwyWierszy.Length; i++)
            {
                var nazwa = AddUIComponent<UILabel>();
                nazwa.text = NazwyWierszy[i];
                nazwa.textScale = .8f;
                nazwa.textColor = KolorOpisu;
                nazwa.autoSize = false;
                nazwa.size = new Vector2(SzerokoscNazwy, 18f);
                nazwa.relativePosition = new Vector3(Margines, y + 3f);

                var tlo = AddUIComponent<UIPanel>();
                tlo.backgroundSprite = "GenericPanelWhite";
                tlo.color = TloPaska;
                tlo.size = new Vector2(szerokoscPaska, 12f);
                tlo.relativePosition = new Vector3(Margines + SzerokoscNazwy, y + 6f);

                wypelnienie[i] = AddUIComponent<UIPanel>();
                wypelnienie[i].backgroundSprite = "GenericPanelWhite";
                wypelnienie[i].color = Zielony;
                wypelnienie[i].size = new Vector2(0f, 12f);
                wypelnienie[i].relativePosition = new Vector3(Margines + SzerokoscNazwy, y + 6f);

                wartosc[i] = AddUIComponent<UILabel>();
                wartosc[i].textScale = .8f;
                wartosc[i].textColor = KolorOpisu;
                wartosc[i].autoSize = false;
                wartosc[i].textAlignment = UIHorizontalAlignment.Right;
                wartosc[i].size = new Vector2(SzerokoscWartosci, 18f);
                wartosc[i].relativePosition = new Vector3(Szerokosc - Margines - SzerokoscWartosci, y + 3f);
                y += WysokoscWiersza;
            }
            y += 8f;

            var stopka = AddUIComponent<UIPanel>();
            stopka.backgroundSprite = "GenericPanelWhite";
            stopka.color = TloStopki;
            stopka.size = new Vector2(Szerokosc, WysokoscStopki);
            stopka.relativePosition = new Vector3(0f, y);
            var tekstStopki = stopka.AddUIComponent<UILabel>();
            tekstStopki.text = "v" + Mod.Wersja + " · Alt+W – " + Mod.T("pokaż/ukryj", "show/hide");
            tekstStopki.textScale = .75f;
            tekstStopki.textColor = KolorSekcji;
            tekstStopki.relativePosition = new Vector3(Margines, 5f);
            height = y + WysokoscStopki;

            var poz = Podglad.WczytajPozycje();
            relativePosition = poz ?? new Vector3(40f, 80f);
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            if (teksturaSym != null) Destroy(teksturaSym);
            if (teksturaKlatki != null) Destroy(teksturaKlatki);
        }

        private UILabel Opis(float y)
        {
            var l = AddUIComponent<UILabel>();
            l.textScale = .85f;
            l.textColor = KolorOpisu;
            l.relativePosition = new Vector3(Margines, y);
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

        private UITextureSprite Wykres(float y, out Texture2D tekstura, out Color32[] piksele)
        {
            tekstura = new Texture2D(Podglad.HIST, 32, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            piksele = new Color32[Podglad.HIST * 32];
            var s = AddUIComponent<UITextureSprite>();
            s.texture = tekstura;
            s.size = new Vector2(Szerokosc - 2 * Margines, WysokoscWykresu);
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

            Rysuj(teksturaSym, pikseleSym, d.HistSym, 100f, false);
            Rysuj(teksturaKlatki, pikseleKlatki, d.HistKlatka, 250f, true);

            // Pojemność wiersza = ile wątków ma dana grupa; wartość w wątkach (1,0 = jeden wątek w pełni zajęty).
            float[] pojemnosc = { 1f, 1f, 1f, Mathf.Max(1, PojazdyRownolegle.Watki - 1), Mathf.Max(4, d.WatkiTras), 4f };
            for (int i = 0; i < wypelnienie.Length; i++)
            {
                float v = d.Gladkie[i] / 100f;
                float f = Mathf.Clamp01(v / pojemnosc[i]);
                wypelnienie[i].width = szerokoscPaska * f;
                wypelnienie[i].color = f > .9f ? Zolty : Zielony;
                wartosc[i].text = v.ToString("F1").Replace('.', ',');
            }
        }

        private void Rysuj(Texture2D t, Color32[] p, float[] h, float skala, bool ostrzegaj)
        {
            var tlo = TloPaska;
            int H = Podglad.HIST, W = 32;
            for (int k = 0; k < H; k++)
            {
                int i = Dane.Indeks(k);
                bool gc = Dane.HistGC[i];
                float v = Mathf.Clamp01(h[i] / skala);
                int wys = Mathf.RoundToInt(v * W);
                Color32 kol = ostrzegaj ? (h[i] > 100f ? Czerwony : h[i] > 50f ? Zolty : Zielony) : Zielony;
                for (int r = 0; r < W; r++)
                    p[r * H + k] = r < wys ? kol : gc && !ostrzegaj ? Czerwony : tlo;
            }
            t.SetPixels32(p);
            t.Apply(false);
        }
    }
}

