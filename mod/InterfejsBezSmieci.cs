using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using ColossalFramework.UI;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // UIView.Render (interfejs gry) przy każdym przerysowaniu brał z TempArray<int> tablicę trójkątów o DOKŁADNEJ długości.
    // Długość zmienia się z każdą zmianą tekstu (licznik ludzi, pieniądze, data, okna), więc co klatkę powstawała nowa tablica
    // rzędu setek KB – ~65% wszystkich śmieci gry przy działającej symulacji (pomiar rejestratora). Zamiast tego: jeden bufor
    // wielokrotnego użytku i Mesh.SetTriangles(List<int>, …) na liście opartej o ten bufor – wynik identyczny, bez przydziałów.
    internal static class InterfejsBezSmieci
    {
        internal static bool Wlaczone = true;
        internal static int Zamian;

        static int[] bufor = new int[1 << 16];
        static int dlugosc;
        static readonly List<int> lista = new List<int>();
        static readonly FieldInfo poleItems = typeof(List<int>).GetField("_items", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo poleSize = typeof(List<int>).GetField("_size", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static int[] Tablica(int dl)
        {
            if (bufor.Length < dl) { int n = bufor.Length; while (n < dl) n <<= 1; bufor = new int[n]; }
            dlugosc = dl;
            return bufor;
        }

        internal static void Trojkaty(Mesh mesh, int[] tablica, int podsiatka)
        {
            if (tablica != bufor) { mesh.SetTriangles(tablica, podsiatka); return; }
            if (poleItems != null && poleSize != null)
            {
                poleItems.SetValue(lista, bufor);
                poleSize.SetValue(lista, dlugosc);
            }
            else
            {
                lista.Clear();
                for (int i = 0; i < dlugosc; i++) lista.Add(bufor[i]);
            }
            mesh.SetTriangles(lista, podsiatka);
        }

        internal static void Zastosuj(Harmony h)
        {
            if (!Wlaczone) return;
            var render = AccessTools.Method(typeof(UIView), "Render");
            if (render == null) return;
            h.Patch(render, transpiler: new HarmonyMethod(typeof(InterfejsBezSmieci), nameof(Transpiler)));
            var pusty = AccessTools.Method(typeof(UIView), "IsEmptyBuffer");
            if (pusty != null && pusty.ReturnType == typeof(bool))
            {
                h.Patch(pusty, postfix: new HarmonyMethod(typeof(InterfejsBezSmieci), nameof(IsEmptyBufferPostfix)));
                Debug.Log("[Watki] Interfejs bez śmieci: puste bufory rysowania wracają do puli");
            }
            var shaderEqual = AccessTools.Method(typeof(UIView), "ShaderEqual");
            if (shaderEqual != null)
            {
                h.Patch(shaderEqual, prefix: new HarmonyMethod(typeof(InterfejsBezSmieci), nameof(ShaderEqualPrefix)));
                Debug.Log("[Watki] Interfejs bez śmieci: UIView.ShaderEqual bez tworzenia nazw");
            }
            Debug.Log("[Watki] Interfejs bez śmieci: zamian w UIView.Render " + Zamian + (Zamian == 2 ? " (aktywne)" : " – nieaktywne"));
        }

        // UIView.ShaderEqual porównuje lhs.name z rhs.name; w Unity każde odczytanie .name tworzy NOWY napis. Wołane przy
        // rysowaniu prawie każdego elementu interfejsu (ten sam atlas) → tysiące napisów na klatkę, główne źródło śmieci gry
        // (pomiar: ~8 MB/s z 12,6). Nazwy shaderów się nie zmieniają, więc pamiętamy je wg identyfikatora obiektu – wynik identyczny.
        // Błąd gry: UIView.Render usuwa puste bufory rysowania z listy (m_DrawCallBuffers.RemoveAll(IsEmptyBuffer)), ale NIE oddaje
        // ich do puli UIRenderData – ResetDrawCalls oddaje tylko te, które zostały na liście. Pomiar: ~12 buforów na klatkę
        // ginęło, więc co klatkę powstawały nowe (~2,3 KB każdy) – ok. ⅓ śmieci całej gry. IsEmptyBuffer jest używane tylko
        // w tym RemoveAll, więc bufor uznany za pusty oddajemy do puli tuż przed usunięciem z listy. Rysowanie bez zmian.
        static void IsEmptyBufferPostfix(UIRenderData buffer, bool __result)
        {
            if (__result && buffer != null) buffer.Release();
        }

        static readonly Dictionary<int, string> nazwyShaderow = new Dictionary<int, string>();

        static string NazwaShadera(Shader s)
        {
            int id = s.GetInstanceID();
            if (!nazwyShaderow.TryGetValue(id, out string n)) nazwyShaderow[id] = n = s.name;
            return n;
        }

        static bool ShaderEqualPrefix(Shader lhs, Shader rhs, ref bool __result)
        {
            if (lhs == null || rhs == null) return true;            // rzadki przypadek – oryginał
            __result = ReferenceEquals(lhs, rhs) || string.Equals(NazwaShadera(lhs), NazwaShadera(rhs));
            return false;
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> kod)
        {
            var lista = new List<CodeInstruction>(kod);
            var tablica = AccessTools.Method(typeof(InterfejsBezSmieci), nameof(Tablica));
            var trojkaty = AccessTools.Method(typeof(InterfejsBezSmieci), nameof(Trojkaty));
            var setTri = typeof(Mesh).GetMethod("SetTriangles", new[] { typeof(int[]), typeof(int) });
            int a = -1, b = -1;
            for (int i = 0; i < lista.Count; i++)
            {
                if (lista[i].operand is MethodInfo m)
                {
                    if (a < 0 && m.Name == "Obtain" && m.DeclaringType != null && m.DeclaringType.Name == "TempArray`1" &&
                        m.DeclaringType.GetGenericArguments().Length == 1 && m.DeclaringType.GetGenericArguments()[0] == typeof(int) &&
                        m.GetParameters().Length == 1)
                        a = i;
                    else if (b < 0 && m == setTri)
                        b = i;
                }
            }
            Zamian = 0;
            // Obie zamiany albo żadna (sam bufor bez zamiany SetTriangles dałby złą długość).
            if (a >= 0 && b >= 0)
            {
                lista[a] = new CodeInstruction(OpCodes.Call, tablica) { labels = lista[a].labels, blocks = lista[a].blocks };
                lista[b] = new CodeInstruction(OpCodes.Call, trojkaty) { labels = lista[b].labels, blocks = lista[b].blocks };
                Zamian = 2;
            }
            return lista;
        }
    }
}
