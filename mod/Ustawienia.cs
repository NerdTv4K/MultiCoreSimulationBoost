using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Watki
{
    // Zapis ustawień moda w pliku tekstowym (klucz=wartość) w katalogu danych gry; wczytywane raz przy włączeniu moda.
    internal static class Ustawienia
    {
        static string Plik => Path.Combine(ColossalFramework.IO.DataLocation.localApplicationData, "Watki.txt");
        static bool wczytane;

        // Klucz → (odczyt, zapis) pola statycznego.
        static readonly Dictionary<string, KeyValuePair<Func<bool>, Action<bool>>> pola = new Dictionary<string, KeyValuePair<Func<bool>, Action<bool>>>
        {
            ["petle_pojazdow"] = P(() => Pojazdy.Wlaczone, v => Pojazdy.Wlaczone = v),
            ["mapy_wplywow"] = P(() => Rownolegle.Wlaczone, v => Rownolegle.Wlaczone = v),
            ["pojazdy_watki"] = P(() => PojazdyRownolegle.Wlaczone, v => PojazdyRownolegle.Wlaczone = v),
            ["postacie_watki"] = P(() => PojazdyRownolegle.PostacieWlaczone, v => PojazdyRownolegle.PostacieWlaczone = v),
            ["budynki_watki"] = P(() => PojazdyRownolegle.BudynkiWlaczone, v => PojazdyRownolegle.BudynkiWlaczone = v),
            ["trasy"] = P(() => Sciezki.Wlaczone, v => Sciezki.Wlaczone = v),
            ["interfejs"] = P(() => InterfejsBezSmieci.Wlaczone, v => InterfejsBezSmieci.Wlaczone = v),
            ["balast"] = P(() => Balast.Wlaczone, v => Balast.Wlaczone = v),
            ["priorytet"] = P(() => Priorytet.Wlaczone, v => Priorytet.Wlaczone = v),
            ["komunikat"] = P(() => Komunikaty.Wycisz, v => Komunikaty.Wycisz = v),
        };

        static KeyValuePair<Func<bool>, Action<bool>> P(Func<bool> g, Action<bool> s) => new KeyValuePair<Func<bool>, Action<bool>>(g, s);

        internal static void Wczytaj()
        {
            if (wczytane) return;
            wczytane = true;
            try
            {
                if (!File.Exists(Plik)) return;
                foreach (var linia in File.ReadAllLines(Plik))
                {
                    int i = linia.IndexOf('=');
                    if (i <= 0) continue;
                    string k = linia.Substring(0, i).Trim(), w = linia.Substring(i + 1).Trim();
                    if (pola.TryGetValue(k, out var p) && bool.TryParse(w, out bool b)) p.Value(b);
                    else if (k == "watki" && int.TryParse(w, out int n)) PojazdyRownolegle.WatkiUzytkownika = Math.Max(0, n);
                }
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Ustawienia: nie wczytano – " + e.Message); }
        }

        internal static void Zapisz()
        {
            try
            {
                var linie = new List<string>();
                foreach (var kv in pola) linie.Add(kv.Key + "=" + kv.Value.Key());
                linie.Add("watki=" + PojazdyRownolegle.WatkiUzytkownika);
                File.WriteAllLines(Plik, linie.ToArray());
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Ustawienia: nie zapisano – " + e.Message); }
        }

        // Pole wyboru, które od razu zapisuje ustawienie.
        internal static void Pole(ICities.UIHelperBase g, string klucz, string tekst, Action<bool> poZmianie = null)
        {
            var p = pola[klucz];
            var c = g.AddCheckbox(tekst, p.Key(), v => { p.Value(v); poZmianie?.Invoke(v); Zapisz(); });
            Zawin(c as ColossalFramework.UI.UICheckBox);
        }

        // Długi opis pola wyboru: zawijanie do kilku linii zamiast ucinania na krawędzi panelu.
        internal static void Zawin(ColossalFramework.UI.UICheckBox c)
        {
            try
            {
                var l = c?.label;
                if (l == null) return;
                float szer = c.parent != null && c.parent.width > 200 ? c.parent.width - l.relativePosition.x - 20 : 660;
                l.autoSize = false;
                l.wordWrap = true;
                l.autoHeight = true;
                l.width = szer;
                c.width = l.relativePosition.x + szer;
                c.height = Mathf.Max(c.height, l.height + 4);
            }
            catch { }
        }
    }
}
