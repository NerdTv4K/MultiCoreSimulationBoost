using System;
using System.Text;
using ColossalFramework;
using UnityEngine;

namespace Watki
{
    // Diagnostyka „Invalid list detected!”: sprawdza listy odcinków i węzłów w siatce mapy (m_segmentGrid/m_nodeGrid).
    // Pętla albo odcinek w dwóch listach naraz = uszkodzone dane sieci. Liczone na wątku symulacji przed krokiem
    // (spójny stan), co 256 klatek; w logu tylko pierwszy wynik i każda zmiana stanu – żeby ustalić, czy uszkodzenie
    // jest w zapisie (od razu po wczytaniu), czy powstaje w trakcie gry (i kiedy).
    internal static class Petle
    {
        static int[] znacznikSeg, znacznikWez;
        static string ostatni;
        static int klatka;
        internal static bool Wlaczone = false;   // diagnostyka – pełny przegląd siatki co 256 klatek obciąża symulację

        internal static void Krok()
        {
            if ((++klatka & 255) != 1) return;
            try
            {
                string wynik = Sprawdz();
                if (wynik != ostatni)
                {
                    Debug.Log("[Watki] Listy sieci (klatka " + Singleton<SimulationManager>.instance.m_currentFrameIndex + "): " + wynik);
                    ostatni = wynik;
                }
            }
            catch (Exception e) { Debug.LogError("[Watki] Listy sieci: " + e.Message); klatka = int.MinValue / 2; }
        }

        internal static void Reset() { ostatni = null; klatka = 0; }

        static string Sprawdz()
        {
            var nm = Singleton<NetManager>.instance;
            var sb = new StringBuilder();
            int bledySeg = 0, bledyWez = 0;

            var seg = nm.m_segments.m_buffer;
            var gridS = nm.m_segmentGrid;
            if (znacznikSeg == null || znacznikSeg.Length != seg.Length) znacznikSeg = new int[seg.Length];
            Array.Clear(znacznikSeg, 0, znacznikSeg.Length);
            for (int c = 0; c < gridS.Length; c++)
            {
                var s = gridS[c];
                int krok = 0;
                while (s != 0)
                {
                    if (s >= seg.Length) { bledySeg++; Opis(sb, "odcinek poza tablicą", c, s, 0); break; }
                    int z = znacznikSeg[s];
                    if (z == c + 1) { bledySeg++; Opis(sb, "PĘTLA odcinków", c, s, krok); break; }
                    if (z != 0) { bledySeg++; Opis(sb, "odcinek w dwóch listach (też komórka " + (z - 1) + ")", c, s, krok); break; }
                    znacznikSeg[s] = c + 1;
                    s = seg[s].m_nextGridSegment;
                    krok++;
                }
            }

            var wez = nm.m_nodes.m_buffer;
            var gridW = nm.m_nodeGrid;
            if (znacznikWez == null || znacznikWez.Length != wez.Length) znacznikWez = new int[wez.Length];
            Array.Clear(znacznikWez, 0, znacznikWez.Length);
            for (int c = 0; c < gridW.Length; c++)
            {
                var w = gridW[c];
                int krok = 0;
                while (w != 0)
                {
                    if (w >= wez.Length) { bledyWez++; Opis(sb, "węzeł poza tablicą", c, w, 0); break; }
                    int z = znacznikWez[w];
                    if (z == c + 1) { bledyWez++; Opis(sb, "PĘTLA węzłów", c, w, krok); break; }
                    if (z != 0) { bledyWez++; Opis(sb, "węzeł w dwóch listach (też komórka " + (z - 1) + ")", c, w, krok); break; }
                    znacznikWez[w] = c + 1;
                    w = wez[w].m_nextGridNode;
                    krok++;
                }
            }

            if (bledySeg == 0 && bledyWez == 0) return "OK (komórek " + gridS.Length + ")";
            return "USZKODZONE: odcinki " + bledySeg + ", węzły " + bledyWez + sb;
        }

        static void Opis(StringBuilder sb, string co, int komorka, long id, int krok)
        {
            if (sb.Length > 1500) return;
            sb.Append("\n   ").Append(co).Append(": komórka ").Append(komorka).Append(", obiekt ").Append(id).Append(", po ").Append(krok).Append(" krokach");
        }
    }
}
