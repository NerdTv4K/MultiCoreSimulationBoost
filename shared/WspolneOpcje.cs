using System;
using ColossalFramework.UI;
using ICities;
using UnityEngine;

// WSPÓLNA strona opcji modów NerdTV (zielony styl „miejski”).
// Ten sam plik jest wkompilowany w każdy nasz mod – nie edytować kopii w modach osobno.
//
// Strona jest budowana OD ZERA z własnych elementów z ręcznie liczoną pozycją y (bez szablonów gry
// i bez ich autoLayout), więc nic nie nachodzi na siebie. Użycie w OnSettingsUI:
//   var s = new StronaOpcji(helper);
//   s.Grupa("Tytuł"); s.Suwak(...); s.Checkbox(...); s.Opis("...");
//   s.Zakoncz();
// Gdy cokolwiek się nie uda, konstruktor/metoda rzuca wyjątek – mod wtedy buduje zwykłe opcje gry.
namespace NerdTVWspolne
{
    internal sealed class StronaOpcji
    {
        private static readonly Color32 Tlo = new Color32(31, 42, 34, 255);           // #1f2a22
        private static readonly Color32 Ramka = new Color32(59, 109, 17, 255);        // #3b6d11
        private static readonly Color32 Jasny = new Color32(234, 243, 222, 255);      // #eaf3de
        private static readonly Color32 Pasek = new Color32(51, 64, 47, 255);         // #33402f
        private static readonly Color32 Wypelnienie = new Color32(151, 196, 89, 255); // #97c459
        private static readonly Color32 OpisKolor = new Color32(185, 200, 185, 255);
        private static readonly Color32 Najechany = new Color32(200, 230, 160, 255);

        private const string Bialy = "GenericPanelWhite";
        private const float Wciecie = 26f;      // wcięcie napisu checkboxa i opisów
        private const float Pole = 16f;         // bok kwadratu checkboxa
        private const float OdstepWiersza = 10f;
        private const float OdstepPoOpisie = 16f;

        private readonly UIPanel strona;
        private readonly float szer;
        private float y;

        internal StronaOpcji(UIHelperBase helper)
        {
            var kontener = (helper as UIHelper)?.self as UIComponent;
            if (kontener == null) throw new InvalidOperationException("brak strony opcji");
            strona = kontener.AddUIComponent<UIPanel>();
            strona.name = "NerdTV_strona";
            strona.autoLayout = false;
            szer = Mathf.Max(560f, kontener.width - 40f);
            strona.width = szer;
            strona.height = 10f;
        }

        // Pasek nagłówka grupy jak w oknach NerdTV.
        internal void Grupa(string tytul)
        {
            if (y > 0f) y += 8f;
            var pasek = Panel(strona, Ramka, true);
            pasek.relativePosition = new Vector3(0f, y);
            var l = Napis(pasek, tytul, 1.05f, Jasny);
            pasek.size = new Vector2(szer, l.height + 12f);
            l.relativePosition = new Vector3(10f, (pasek.height - l.height) / 2f);
            y += pasek.height + 12f;
        }

        // zablokowany: widoczny, przygaszony, nie da się go kliknąć (np. limit zawsze włączony w danym trybie).
        internal void Checkbox(string tekst, bool wartosc, Action<bool> zmiana, bool zablokowany = false)
        {
            var wiersz = strona.AddUIComponent<UIPanel>();
            wiersz.relativePosition = new Vector3(0f, y);
            var l = Napis(wiersz, tekst, 1f, zablokowany ? OpisKolor : Jasny);
            if (l.width > szer - Wciecie)
            {
                // Długi napis: zawijany w obrębie strony, zamiast wychodzić poza okno.
                l.autoSize = false;
                l.wordWrap = true;
                l.width = szer - Wciecie;
                l.autoHeight = true;
                l.text = tekst;
            }
            float h = Mathf.Max(l.height, Pole + 4f);
            wiersz.size = new Vector2(szer, h);
            l.relativePosition = new Vector3(Wciecie, (h - l.height) / 2f);

            // Kwadrat na środku wysokości napisu (czcionka ma pusty margines pod literami → 1 px wyżej).
            var ramka = Panel(wiersz, Ramka);
            ramka.size = new Vector2(Pole, Pole);
            ramka.relativePosition = new Vector3(0f, Mathf.Round((h - Pole) / 2f) - 1f);
            var pole = Panel(ramka, Tlo);
            pole.size = new Vector2(Pole - 2f, Pole - 2f);
            pole.relativePosition = new Vector3(1f, 1f);
            var znak = Panel(pole, Wypelnienie);
            znak.size = new Vector2(Pole - 8f, Pole - 8f);
            znak.relativePosition = new Vector3(3f, 3f);
            znak.isVisible = wartosc;

            if (zablokowany)
            {
                ramka.opacity = 0.6f;
                y += h + OdstepWiersza;
                return;
            }

            bool stan = wartosc;
            wiersz.isInteractive = true;
            wiersz.eventClicked += (c, e) =>
            {
                try { stan = !stan; znak.isVisible = stan; zmiana(stan); }
                catch (Exception ex) { Debug.Log("[NerdTV] opcje – checkbox: " + ex.Message); }
            };
            wiersz.eventMouseEnter += (c, e) => l.textColor = Najechany;
            wiersz.eventMouseLeave += (c, e) => l.textColor = Jasny;
            y += h + OdstepWiersza;
        }

        // Tytuł z wartością w jednej linii, pod nim tor suwaka (tor 6 px, zielone wypełnienie, jasny uchwyt).
        internal void Suwak(string tytul, float min, float max, float krok, float wartosc, Func<float, string> format, Action<float> zmiana, bool zWcieciem = false)
        {
            float x = zWcieciem ? Wciecie : 0f;
            var l = Napis(strona, tytul + ": " + format(wartosc), 1f, Jasny);
            l.relativePosition = new Vector3(x, y);
            y += l.height + 6f;

            const float wys = 18f, tor = 6f, kciukSz = 12f;
            float dl = Mathf.Min(420f, szer - x - 20f);
            var s = strona.AddUIComponent<UISlider>();
            s.size = new Vector2(dl, wys);
            s.relativePosition = new Vector3(x, y);
            s.minValue = min; s.maxValue = max; s.stepSize = krok;

            var t = Panel(s, Pasek);
            t.size = new Vector2(dl, tor);
            t.relativePosition = new Vector3(0f, (wys - tor) / 2f);
            var pas = Panel(s, Wypelnienie);
            pas.height = tor;
            pas.relativePosition = t.relativePosition;
            var kciuk = Panel(s, Jasny);
            kciuk.size = new Vector2(kciukSz, wys);
            s.thumbObject = kciuk;

            Action odswiez = () =>
            {
                float f = max > min ? Mathf.Clamp01((s.value - min) / (max - min)) : 0f;
                pas.width = Mathf.Max(1f, dl * f);
            };
            s.value = wartosc;
            odswiez();
            s.eventValueChanged += (c, v) =>
            {
                try { odswiez(); l.text = tytul + ": " + format(v); zmiana(v); }
                catch (Exception ex) { Debug.Log("[NerdTV] opcje – suwak: " + ex.Message); }
            };
            y += wys + OdstepWiersza;
        }

        // Opis pod pozycją: mniejszy, przygaszony, zawijany; wcięty do poziomu napisu checkboxa.
        internal void Opis(string tekst, bool zWcieciem = true)
        {
            float x = zWcieciem ? Wciecie : 0f;
            var l = strona.AddUIComponent<UILabel>();
            l.autoSize = false; l.wordWrap = true; l.autoHeight = true;
            l.width = szer - x - 10f;
            l.textScale = .8f; l.textColor = OpisKolor;
            l.isInteractive = false;
            l.text = tekst;
            l.relativePosition = new Vector3(x, y - 4f);
            y += l.height - 4f + OdstepPoOpisie;
        }

        internal void Zakoncz() => strona.height = y + 10f;

        // --- Dodatki (2026-12-06, przeniesienie do LC/MCSB/MCLB/RR) – istniejące metody wyżej bez zmian. ---

        // Zwykły tekst informacyjny (jasny, zawijany, bez wcięcia); wyróżniony = jasnozielony.
        // Zwraca napis, żeby można było go odświeżać (np. „Stan miasta”) – wtedy dawać go na końcu strony.
        internal UILabel Tekst(string tekst, bool wyrozniony = false)
        {
            var l = strona.AddUIComponent<UILabel>();
            l.autoSize = false; l.wordWrap = true; l.autoHeight = true;
            l.width = szer - 10f;
            l.textScale = .85f;
            l.textColor = wyrozniony ? new Color32(192, 221, 151, 255) : Jasny;
            l.isInteractive = false;
            l.text = tekst;
            l.relativePosition = new Vector3(0f, y);
            y += l.height + OdstepWiersza;
            return l;
        }

        // Przycisk: zielony prostokąt z jasnym napisem, podświetlenie po najechaniu.
        internal void Przycisk(string tekst, Action klik)
        {
            var p = Panel(strona, Ramka, true);
            p.isInteractive = true;
            var l = Napis(p, tekst, .9f, Jasny);
            p.size = new Vector2(Mathf.Min(szer, l.width + 28f), l.height + 12f);
            l.relativePosition = new Vector3(14f, (p.height - l.height) / 2f);
            p.relativePosition = new Vector3(0f, y);
            p.eventClicked += (c, e) =>
            {
                try { klik(); }
                catch (Exception ex) { Debug.Log("[NerdTV] opcje – przycisk: " + ex.Message); }
            };
            p.eventMouseEnter += (c, e) => p.color = Wypelnienie;
            p.eventMouseLeave += (c, e) => p.color = Ramka;
            y += p.height + OdstepWiersza;
        }

        // Wybór jednej z kilku opcji (zamiast listy rozwijanej): tytuł, pod nim „kafelki” w wierszach.
        // Wybrany kafelek zielony, pozostałe ciemne; klik zmienia wybór.
        internal void Wybor(string tytul, string[] opcje, int wybrany, Action<int> zmiana)
        {
            if (!string.IsNullOrEmpty(tytul))
            {
                var t = Napis(strona, tytul, 1f, Jasny);
                t.relativePosition = new Vector3(0f, y);
                y += t.height + 6f;
            }
            var kafle = new UIPanel[opcje.Length];
            var napisy = new UILabel[opcje.Length];
            int akt = wybrany;
            Action odswiez = () =>
            {
                for (int k = 0; k < kafle.Length; k++)
                {
                    kafle[k].color = k == akt ? Ramka : Pasek;
                    napisy[k].textColor = k == akt ? Jasny : OpisKolor;
                }
            };
            float x = 0f, wysWiersza = 0f;
            for (int i = 0; i < opcje.Length; i++)
            {
                int nr = i;
                var p = Panel(strona, Pasek, true);
                p.isInteractive = true;
                var l = Napis(p, opcje[i], .85f, OpisKolor);
                p.size = new Vector2(l.width + 20f, l.height + 10f);
                l.relativePosition = new Vector3(10f, (p.height - l.height) / 2f);
                if (x > 0f && x + p.width > szer) { x = 0f; y += wysWiersza + 6f; wysWiersza = 0f; }
                p.relativePosition = new Vector3(x, y);
                x += p.width + 6f;
                wysWiersza = Mathf.Max(wysWiersza, p.height);
                kafle[i] = p; napisy[i] = l;
                p.eventClicked += (c, e) =>
                {
                    try { if (akt == nr) return; akt = nr; odswiez(); zmiana(nr); }
                    catch (Exception ex) { Debug.Log("[NerdTV] opcje – wybór: " + ex.Message); }
                };
                p.eventMouseEnter += (c, e) => { if (akt != nr) l.textColor = Najechany; };
                p.eventMouseLeave += (c, e) => { if (akt != nr) l.textColor = OpisKolor; };
            }
            odswiez();
            y += wysWiersza + OdstepWiersza;
        }

        // Kwadratowe elementy: EmptySprite (ostre rogi); GenericPanelWhite przy kilkunastu px robi się kółkiem.
        private static UIPanel Panel(UIComponent rodzic, Color32 kolor, bool zaokraglony = false)
        {
            var p = rodzic.AddUIComponent<UIPanel>();
            p.backgroundSprite = zaokraglony ? Bialy : "EmptySprite";
            p.color = kolor;
            p.isInteractive = false;
            return p;
        }

        private static UILabel Napis(UIComponent rodzic, string tekst, float skala, Color32 kolor)
        {
            var l = rodzic.AddUIComponent<UILabel>();
            l.autoSize = true;
            l.textScale = skala;
            l.textColor = kolor;
            l.isInteractive = false;
            l.text = tekst;
            return l;
        }
    }
}
