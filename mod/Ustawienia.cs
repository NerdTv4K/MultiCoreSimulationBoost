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
            ["mieszkancy_watki"] = P(() => PojazdyRownolegle.ObywateleWlaczone, v => PojazdyRownolegle.ObywateleWlaczone = v),
            ["trasy"] = P(() => Sciezki.Wlaczone, v => Sciezki.Wlaczone = TrasyTmpe.Wlaczone = v),
            ["interfejs"] = P(() => InterfejsBezSmieci.Wlaczone, v => InterfejsBezSmieci.Wlaczone = v),
            ["balast"] = P(() => Balast.Wlaczone, v => Balast.Wlaczone = v),
            ["priorytet"] = P(() => Priorytet.Wlaczone, v => Priorytet.Wlaczone = v),
            ["komunikat"] = P(() => Komunikaty.Wycisz, v => Komunikaty.Wycisz = v),
            ["rowne_tempo"] = P(() => Zegar.Wlaczone, v => Zegar.Wlaczone = v),
            ["drzewa"] = P(() => DrzewaSlonce.Wlaczone, v => DrzewaSlonce.Wlaczone = v),
            ["stream"] = P(() => Stream.Wlaczony, v => Stream.Wlaczony = v),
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
                    // 08.12: suwaki usunięte – stare klucze „watki”/„procent_cpu” z suwaków pomijane (każdy dostaje automat 75%);
                    // ręczne ustawienie tylko przez nowe klucze w pliku (np. przy nagrywaniu/streamowaniu).
                    else if (k == "watki_reczne" && int.TryParse(w, out int n)) PojazdyRownolegle.WatkiUzytkownika = Math.Max(0, n);
                    else if (k == "procent_cpu_reczny" && int.TryParse(w, out int pc)) LimitProcesora.Procent = pc;
                    else if (k == "test_cpu" && int.TryParse(w, out int tc)) LimitProcesora.TestCpu = tc;
                    else if (k == "proba_watkow" && bool.TryParse(w, out bool pw)) Podglad.ProbaWatkow = pw && Scinki.TrybDewelopera;
                    else if (k == "diagnostyka_blokad" && bool.TryParse(w, out bool db)) PojazdyRownolegle.Diagnostyka = db && Scinki.TrybDewelopera;   // które metody trzymają blokadę (wolniejsze)
                    else if (k == "proba_kafli" && bool.TryParse(w, out bool pk)) PojazdyRownolegle.ProbaKafliPieszych = pk && Scinki.TrybDewelopera;   // A/B kafli pieszych 100/200 m co okres logu
                }
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Ustawienia: nie wczytano – " + e.Message); }
        }

        internal static void Zapisz()
        {
            try
            {
                var linie = new List<string>();
                foreach (var kv in pola)
                {
                    bool w; lock (doZapisu) if (!doZapisu.TryGetValue(kv.Key, out w)) w = kv.Value.Key();
                    linie.Add(kv.Key + "=" + w);
                }
                linie.Add("watki_reczne=" + PojazdyRownolegle.WatkiUzytkownika);   // 0 = automatycznie
                linie.Add("procent_cpu_reczny=" + LimitProcesora.Procent);
                if (LimitProcesora.TestCpu > 0) linie.Add("test_cpu=" + LimitProcesora.TestCpu);
                if (Podglad.ProbaWatkow) linie.Add("proba_watkow=True");
                if (PojazdyRownolegle.ProbaKafliPieszych) linie.Add("proba_kafli=True");
                if (PojazdyRownolegle.Diagnostyka) linie.Add("diagnostyka_blokad=True");
                File.WriteAllLines(Plik, linie.ToArray());
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Ustawienia: nie zapisano – " + e.Message); }
        }

        // Pole wyboru, które od razu zapisuje ustawienie.
        internal static void Pole(ICities.UIHelperBase g, string klucz, string tekst, Action<bool> poZmianie = null)
        {
            var p = pola[klucz];
            var c = g.AddCheckbox(tekst, p.Key(), v => Ustaw(klucz, v, () => { p.Value(v); poZmianie?.Invoke(v); }));
            Zawin(c as ColossalFramework.UI.UICheckBox);
        }

        // To samo pole na stronie NerdTV: tekst do pierwszego „ – ” (albo „ (”) to napis przełącznika, reszta to opis pod nim.
        internal static void Pole(NerdTVWspolne.StronaOpcji s, string klucz, string tekst)
        {
            var p = pola[klucz];
            int i = tekst.IndexOf(" – ", StringComparison.Ordinal);
            string napis = tekst, opis = null;
            if (i > 0) { napis = tekst.Substring(0, i); opis = tekst.Substring(i + 3); }
            else if ((i = tekst.IndexOf(" (", StringComparison.Ordinal)) > 0) { napis = tekst.Substring(0, i); opis = tekst.Substring(i + 1); }
            if (opis != null && opis.Length > 0) opis = char.ToUpper(opis[0]) + opis.Substring(1);
            s.Checkbox(napis, p.Key(), v => Ustaw(klucz, v, () => p.Value(v)));
            if (!string.IsNullOrEmpty(opis)) s.Opis(opis);
        }

        // Etapy, które zmieniają kolejność liczenia budynków/mieszkańców – w grze przełączane dopiero na granicy cyklu.
        static readonly HashSet<string> naGranicy = new HashSet<string> { "pojazdy_watki", "postacie_watki", "budynki_watki", "mieszkancy_watki", "mapy_wplywow" };
        static readonly Dictionary<string, bool> doZapisu = new Dictionary<string, bool>();

        static void Ustaw(string klucz, bool v, Action zastosuj)
        {
            if (!naGranicy.Contains(klucz)) { zastosuj(); Zapisz(); return; }
            // Plik zapisujemy od razu z nową wartością, pole w pamięci zmienia się na granicy cyklu.
            lock (doZapisu) doZapisu[klucz] = v;
            Zapisz();
            Podglad.NaGranicyCyklu(() => { zastosuj(); lock (doZapisu) doZapisu.Remove(klucz); });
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
