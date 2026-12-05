using System;
using System.Collections;
using ColossalFramework.UI;
using UnityEngine;

// WSPÓLNE okno powitalne / aktualizacji modów NerdTV.
// Ten sam plik jest wkompilowany w każdy nasz mod (LC, MCSB, Wczytywanie…) – nie edytować kopii w modach osobno.
//
// Jak działa: każdy mod, który ma coś do pokazania (pierwsze uruchomienie albo nowa wersja), zgłasza wpis
// do wspólnego rejestru w AppDomain (same typy mscorlib: Hashtable/ArrayList/Action – działają między DLL).
// W menu głównym pierwszy gotowy mod pokazuje JEDNO okno ze wszystkimi wpisami; rysuje je kod moda z najnowszą
// wersją okna (WersjaOkna). „Nie pokazuj więcej” zapisuje znacznik każdego moda z okna, „Przypomnij później” – żadnego.
// Jeden wpis = okno jak dotąd (pełny opis moda); kilka wpisów = jedno okno z sekcją na każdy mod.
namespace NerdTVWspolne
{
    internal sealed class TekstyOkna
    {
        public string Witaj = "Welcome to {0}!";
        public string Zaktualizowano = "{0} – updated to {1}";
        public string WitajWiele = "Welcome to NerdTV mods!";
        public string AktualizacjeWiele = "NerdTV mods – what's new";
        public string CoNowego = "What's new:";
        public string Nowy = "New";
        public string Pozniej = "Remind me later";
        public string NiePokazuj = "Don't show again";
    }

    internal static class WspolnePowitanie
    {
        // Podbijać przy każdej zmianie wyglądu/zachowania okna – rysuje zawsze najnowszy kod.
        private const int WersjaOkna = 1;
        private const string KluczRejestru = "NerdTV.Powitanie.Rejestr.1";
        private const string KluczPokazane = "NerdTV.Powitanie.Pokazane.1";
        private const string Discord = "https://discord.gg/hbre7TtP";
        private const string BuyMeACoffee = "https://buymeacoffee.com/NerdTV";
        private const string Tipply = "https://tipply.pl/@NerdowniaTV";

        private static TekstyOkna teksty = new TekstyOkna();
        private static Func<TekstyOkna> tekstyF;
        private static Hashtable moj;
        private static GameObject obiekt;

        private static ArrayList Rejestr
        {
            get
            {
                var r = AppDomain.CurrentDomain.GetData(KluczRejestru) as ArrayList;
                if (r == null) { r = new ArrayList(); AppDomain.CurrentDomain.SetData(KluczRejestru, r); }
                return r;
            }
        }

        internal static bool Zgloszone => moj != null;

        // Teksty podawane jako funkcje – liczone dopiero w menu, gdy język gry jest już ustalony.
        // akapity: opis moda (ostatni akapit wyróżniony – np. uwaga TEST / skrót klawiszowy).
        internal static void Zglos(string nazwa, string wersja, bool aktualizacja, Func<string> zmiany, Func<string[]> akapity, Action zapamietaj, Func<TekstyOkna> t)
        {
            if (moj != null) return;
            tekstyF = t;
            var w = new Hashtable
            {
                ["nazwa"] = nazwa, ["wersja"] = wersja, ["akt"] = aktualizacja, ["zmiany"] = "", ["akapity"] = new string[0],
                ["zapamietaj"] = zapamietaj, ["wersjaOkna"] = WersjaOkna, ["zbuduj"] = (Action<ArrayList>)Zbuduj, ["usun"] = (Action)Usun,
            };
            w["odswiez"] = (Action)(() =>
            {
                try { w["zmiany"] = zmiany?.Invoke() ?? ""; } catch { }
                try { w["akapity"] = akapity?.Invoke() ?? new string[0]; } catch { }
                try { teksty = tekstyF?.Invoke() ?? new TekstyOkna(); } catch { }
            });
            moj = w;
            Rejestr.Add(moj);
            obiekt = new GameObject("NerdTV_Powitanie_" + nazwa);
            obiekt.AddComponent<Czekaj>();
            UnityEngine.Object.DontDestroyOnLoad(obiekt);
        }

        // Wyłączenie moda: wpis znika z rejestru.
        internal static void Usun()
        {
            if (moj != null) { try { Rejestr.Remove(moj); } catch { } moj = null; }
            if (obiekt != null) UnityEngine.Object.Destroy(obiekt);
            obiekt = null;
        }

        // Menu główne = scena „MainMenu” wczytana, nic się nie wczytuje i żadne miasto/edytor nie jest wczytane.
        // Uwaga: przy starcie gry menu wczytuje się DODATKOWO (Additive) – aktywną sceną zostaje „IntroScreen”,
        // dlatego sprawdzamy, czy scena menu jest wczytana, a nie czy jest aktywna.
        private static bool WMenu()
        {
            try
            {
                if (!UnityEngine.SceneManagement.SceneManager.GetSceneByName("MainMenu").isLoaded) return false;
                if (!ColossalFramework.Singleton<LoadingManager>.exists) return true;
                var lm = ColossalFramework.Singleton<LoadingManager>.instance;
                return !lm.m_currentlyLoading && !lm.m_loadingComplete;
            }
            catch { return false; }
        }

        private sealed class Czekaj : MonoBehaviour
        {
            private float czas;

            private void Update()
            {
                // Okno TYLKO w menu głównym: wcześniej gra nie ma jeszcze wczytanego języka (teksty wyszłyby po angielsku)
                // i przez chwilę nie reaguje na kliknięcia. Bez awaryjnego limitu czasu: „Wznów” w launcherze wczytuje
                // miasto z pominięciem menu – wtedy okno czeka, aż gracz wróci do menu (dawniej po 40 s wyskakiwało w mieście).
                if (!WMenu()) { czas = 0f; return; }
                czas += Time.unscaledDeltaTime;
                if (czas < 3f || UIView.GetAView() == null) return;
                // Inne okno modalne (np. stara wersja okna któregoś moda) – poczekaj, aż zniknie.
                if (UIView.GetModalComponent() != null) { czas = 3f; return; }
                enabled = false;
                if (AppDomain.CurrentDomain.GetData(KluczPokazane) != null) return; // inny mod już pokazał wspólne okno
                AppDomain.CurrentDomain.SetData(KluczPokazane, true);

                var wpisy = new ArrayList(Rejestr);
                if (wpisy.Count == 0) return;
                foreach (Hashtable w in wpisy) try { ((Action)w["odswiez"])?.Invoke(); } catch { }
                Hashtable rysuje = null;
                foreach (Hashtable w in wpisy)
                    if (rysuje == null || (int)w["wersjaOkna"] > (int)rysuje["wersjaOkna"]) rysuje = w;
                try { ((Action<ArrayList>)rysuje["zbuduj"])(wpisy); }
                catch (Exception e)
                {
                    Debug.Log("[NerdTV] okno powitalne: " + e);
                    AppDomain.CurrentDomain.SetData(KluczPokazane, null);
                }
            }
        }

        private static readonly Color32 TloOkna = new Color32(31, 42, 34, 255);
        private static readonly Color32 TloNaglowka = new Color32(59, 109, 17, 255);
        private static readonly Color32 TloStopki = new Color32(24, 33, 26, 255);
        private static readonly Color32 Jasny = new Color32(234, 243, 222, 255);
        private static readonly Color32 Sekcja = new Color32(192, 221, 151, 255);
        private static readonly Color32 Przycisk = new Color32(99, 153, 34, 255);
        private static readonly Color32 PrzyciskNad = new Color32(151, 196, 89, 255);
        private static readonly Color32 Fiolet = new Color32(88, 101, 242, 255);
        private const float W = 680f, M = 18f, Bw = 122f;

        private static void Zbuduj(ArrayList wpisy)
        {
            var widok = UIView.GetAView();
            var okno = widok.AddUIComponent(typeof(UIPanel)) as UIPanel;
            okno.name = "NerdTV_OknoPowitania";
            okno.backgroundSprite = "GenericPanelWhite";
            okno.color = TloOkna;
            okno.width = W;
            okno.zOrder = 10000;

            var naglowek = okno.AddUIComponent<UIPanel>();
            naglowek.backgroundSprite = "GenericPanelWhite";
            naglowek.color = TloNaglowka;
            naglowek.size = new Vector2(W, 44f);
            naglowek.relativePosition = Vector3.zero;
            var uchwyt = okno.AddUIComponent<UIDragHandle>();
            uchwyt.target = okno;
            uchwyt.size = new Vector2(W, 44f);
            uchwyt.relativePosition = Vector3.zero;

            bool wszystkieAkt = true;
            foreach (Hashtable w in wpisy) if (!(bool)w["akt"]) wszystkieAkt = false;
            var pierwszy = (Hashtable)wpisy[0];
            var tytul = okno.AddUIComponent<UILabel>();
            tytul.text = wpisy.Count == 1
                ? ((bool)pierwszy["akt"] ? string.Format(teksty.Zaktualizowano, pierwszy["nazwa"], pierwszy["wersja"]) : string.Format(teksty.Witaj, pierwszy["nazwa"]))
                : (wszystkieAkt ? teksty.AktualizacjeWiele : teksty.WitajWiele);
            tytul.textScale = 1.1f;
            tytul.textColor = Jasny;
            tytul.relativePosition = new Vector3(M, 13f);

            var znaczek = okno.AddUIComponent<UILabel>();
            znaczek.text = "NerdTV";
            znaczek.autoSize = false;
            znaczek.size = new Vector2(62f, 20f);
            znaczek.textAlignment = UIHorizontalAlignment.Center;
            znaczek.verticalAlignment = UIVerticalAlignment.Middle;
            znaczek.padding = new RectOffset(0, 0, 3, 0);
            znaczek.textScale = .75f;
            znaczek.backgroundSprite = "GenericPanelWhite";
            znaczek.color = Jasny;
            znaczek.textColor = new Color32(39, 80, 10, 255);
            znaczek.relativePosition = new Vector3(W - 62f - M, 12f);

            // Treść w przewijanym panelu – przy kilku modach może nie zmieścić się na ekranie.
            var tresc = okno.AddUIComponent<UIScrollablePanel>();
            tresc.width = W - 2f * M;
            tresc.relativePosition = new Vector3(M, 52f);
            tresc.clipChildren = true;
            tresc.scrollWheelDirection = UIOrientation.Vertical;
            tresc.builtinKeyNavigation = true;

            float y = 6f;
            bool wiele = wpisy.Count > 1;
            for (int i = 0; i < wpisy.Count; i++)
            {
                var w = (Hashtable)wpisy[i];
                bool akt = (bool)w["akt"];
                if (wiele)
                {
                    if (i > 0) { Linia(tresc, y); y += 14f; }
                    y = Akapit(tresc, w["nazwa"] + " " + w["wersja"] + (akt ? "" : "  · " + teksty.Nowy), Jasny, 1f, y) - 4f;
                }
                if (akt)
                {
                    y = Akapit(tresc, teksty.CoNowego, Sekcja, .9f, y) - 6f;
                    y = Akapit(tresc, (string)w["zmiany"], Jasny, .85f, y);
                    if (wiele) continue;      // przy kilku modach tylko zmiany – opis zna z pierwszego uruchomienia
                    Linia(tresc, y); y += 14f;
                }
                var akapity = (string[])w["akapity"];
                for (int a = 0; a < akapity.Length; a++)
                    y = Akapit(tresc, akapity[a], a == akapity.Length - 1 && akapity.Length > 1 ? Sekcja : Jasny, .85f, y);
            }
            float maks = Mathf.Round(widok.fixedHeight * .7f);
            tresc.height = Mathf.Min(y, maks);
            if (y > maks) Pasek(okno, tresc);

            float yStopki = 52f + tresc.height + 6f;
            var stopka = okno.AddUIComponent<UIPanel>();
            stopka.backgroundSprite = "GenericPanelWhite";
            stopka.color = TloStopki;
            stopka.size = new Vector2(W, 54f);
            stopka.relativePosition = new Vector3(0f, yStopki);

            float odstep = (W - 2f * M - 5f * Bw) / 4f;
            var discord = Guzik(stopka, "Discord", Fiolet, new Color32(121, 131, 245, 255));
            discord.relativePosition = new Vector3(M, 12f);
            discord.eventClick += (c, e) => Application.OpenURL(Discord);
            var bmc = Guzik(stopka, "Buy Me a Coffee", new Color32(196, 120, 20, 255), new Color32(226, 156, 52, 255));
            bmc.relativePosition = new Vector3(M + Bw + odstep, 12f);
            bmc.eventClick += (c, e) => Application.OpenURL(BuyMeACoffee);
            var tipply = Guzik(stopka, "Tipply", new Color32(170, 60, 120, 255), new Color32(205, 92, 155, 255));
            tipply.relativePosition = new Vector3(M + 2f * (Bw + odstep), 12f);
            tipply.eventClick += (c, e) => Application.OpenURL(Tipply);
            var pozniej = Guzik(stopka, teksty.Pozniej, new Color32(51, 64, 47, 255), new Color32(73, 92, 67, 255));
            pozniej.relativePosition = new Vector3(M + 3f * (Bw + odstep), 12f);
            pozniej.eventClick += (c, e) => Zamknij(okno, wpisy, false);
            var ok = Guzik(stopka, teksty.NiePokazuj, Przycisk, PrzyciskNad);
            ok.relativePosition = new Vector3(W - Bw - M, 12f);
            ok.eventClick += (c, e) => Zamknij(okno, wpisy, true);

            okno.height = yStopki + 54f;
            okno.relativePosition = new Vector3(Mathf.Round((widok.fixedWidth - W) * .5f), Mathf.Round((widok.fixedHeight - okno.height) * .5f));
            okno.BringToFront();
            UIView.PushModal(okno);
            okno.Focus();
        }

        private static void Zamknij(UIPanel okno, ArrayList wpisy, bool zapamietaj)
        {
            foreach (Hashtable w in wpisy)
            {
                if (zapamietaj) try { ((Action)w["zapamietaj"])?.Invoke(); } catch (Exception e) { Debug.Log("[NerdTV] zapis znacznika: " + e.Message); }
                try { ((Action)w["usun"])?.Invoke(); } catch { }
            }
            try { if (okno != null && UIView.GetModalComponent() == okno) UIView.PopModal(); } catch { }
            if (okno != null) UnityEngine.Object.Destroy(okno.gameObject);
        }

        private static void Linia(UIComponent rodzic, float y)
        {
            var l = rodzic.AddUIComponent<UIPanel>();
            l.backgroundSprite = "GenericPanelWhite";
            l.color = TloNaglowka;
            l.size = new Vector2(W - 2f * M, 2f);
            l.relativePosition = new Vector3(0f, y);
        }

        private static float Akapit(UIComponent rodzic, string tekst, Color32 kolor, float skala, float y)
        {
            if (string.IsNullOrEmpty(tekst)) return y;
            var l = rodzic.AddUIComponent<UILabel>();
            l.autoSize = false; l.wordWrap = true; l.autoHeight = true;
            l.width = W - 2f * M;
            l.textScale = skala;
            l.textColor = kolor;
            l.text = tekst;
            l.relativePosition = new Vector3(0f, y);
            return y + l.height + 12f;
        }

        private static void Pasek(UIPanel okno, UIScrollablePanel tresc)
        {
            var p = okno.AddUIComponent<UIScrollbar>();
            p.orientation = UIOrientation.Vertical;
            p.size = new Vector2(8f, tresc.height);
            p.relativePosition = new Vector3(W - 10f, tresc.relativePosition.y);
            p.minValue = 0f; p.incrementAmount = 40f;
            var tor = p.AddUIComponent<UISlicedSprite>();
            tor.spriteName = "ScrollbarTrack"; tor.size = p.size; tor.relativePosition = Vector3.zero;
            p.trackObject = tor;
            var kciuk = tor.AddUIComponent<UISlicedSprite>();
            kciuk.spriteName = "ScrollbarThumb"; kciuk.width = 8f; kciuk.relativePosition = Vector3.zero;
            kciuk.color = new Color32(151, 196, 89, 255);
            p.thumbObject = kciuk;
            tresc.verticalScrollbar = p;
        }

        private static UIButton Guzik(UIComponent rodzic, string tekst, Color32 kolor, Color32 nad)
        {
            var b = rodzic.AddUIComponent<UIButton>();
            b.text = tekst;
            b.normalBgSprite = b.hoveredBgSprite = b.pressedBgSprite = b.focusedBgSprite = "GenericPanelWhite";
            b.color = kolor; b.hoveredColor = nad; b.pressedColor = nad; b.focusedColor = kolor;
            b.textColor = b.hoveredTextColor = b.pressedTextColor = b.focusedTextColor = Color.white;
            b.size = new Vector2(Bw, 30f);
            b.textVerticalAlignment = UIVerticalAlignment.Middle;
            b.textHorizontalAlignment = UIHorizontalAlignment.Center;
            // Czcionka gry ma pusty margines pod literami – bez tego napis siedzi za wysoko.
            b.textPadding = new RectOffset(0, 0, 4, 0);
            // Dłuższe napisy (np. francuskie) – mniejsza czcionka, żeby nic nie zostało ucięte.
            b.textScale = tekst.Length <= 19 ? .68f : Mathf.Max(.5f, .68f * 19f / tekst.Length);
            return b;
        }
    }
}
