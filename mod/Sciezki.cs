using System;
using System.Reflection;
using ColossalFramework;
using UnityEngine;

namespace Watki
{
    // Więcej wątków wyszukiwania tras. Gra tworzy je raz w PathManager.Awake z limitem min(rdzenie/2, 4) – na 24 wątkach CPU
    // to tylko 4. Po wczytaniu miasta dokładamy kolejne komponenty PathFind (każdy ma własny wątek); PathManager.CreatePath
    // sam wybiera ten z najkrótszą kolejką. Tylko dla oryginalnego PathFind – TM:PE ma własne wątki i wtedy nic nie robimy.
    internal static class Sciezki
    {
        internal static bool Wlaczone = true;
        // Liczone raz (po wczytaniu ustawień): zmiana limitu CPU w opcjach działa po ponownym uruchomieniu gry,
        // a okno Alt+W pokazuje tyle wierszy tras, ile wątków naprawdę dołożono.
        static int docelowo = -1;
        internal static int Docelowo => docelowo < 0 ? (docelowo = LimitProcesora.Trasy) : docelowo;

        internal static void Dodaj()
        {
            if (!Wlaczone) return;
            var pm = Singleton<PathManager>.instance;
            var pole = typeof(PathManager).GetField("m_pathfinds", BindingFlags.Instance | BindingFlags.NonPublic);
            var obecne = pole?.GetValue(pm) as PathFind[];
            if (obecne == null || obecne.Length >= Docelowo) return;
            foreach (var p in obecne)
                if (p == null || p.GetType() != typeof(PathFind))
                {
                    Debug.Log("[Watki] Wątki tras: zostawiam bez zmian (inny mod podmienił wyszukiwanie tras: " + (p == null ? "?" : p.GetType().FullName) + ").");
                    return;
                }
            lock (pm.m_bufferLock)
            {
                var nowe = new PathFind[Docelowo];
                Array.Copy(obecne, nowe, obecne.Length);
                for (int i = obecne.Length; i < Docelowo; i++) nowe[i] = pm.gameObject.AddComponent<PathFind>();
                pole.SetValue(pm, nowe);
            }
            Debug.Log("[Watki] Wątki tras: " + obecne.Length + " → " + Docelowo + ".");
        }
    }
}
