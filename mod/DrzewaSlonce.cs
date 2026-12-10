using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Watki
{
    // Płynność obrazu: TreeManager.BeginRenderingImpl przerysowuje atlas wszystkich drzew (uproszczone dalekie drzewa
    // i ich cień – kilka przebiegów kamery po każdym rodzaju drzewa), gdy kierunek SŁOŃCA albo KAMERY zmieni się o > 0,1°.
    // 1) Słońce: na ×3 przesuwa się tak szybko, że działo się to prawie co klatkę (pomiar 08.12: 12–15 ms na klatkę, 11–13 FPS).
    // 2) Kamera: przy zbliżeniu kamera gry sama minimalnie się kołysze (dopasowanie wysokości/nachylenia), więc atlas był
    //    przerysowywany co klatkę: pomiar 08.12 – Tree.Begin 32–51 ms na klatkę, 11 FPS; gdy gra traci fokus (menu Start,
    //    menedżer zadań), kamera stoi i FPS wraca do normy – stąd „spadki tylko gdy gra jest aktywna”.
    // Tu: przerysowanie dopiero po zmianie słońca o 2° i kamery o 1°. Na czas wywołania podstawiamy poprzedni kierunek,
    // po wywołaniu przywracamy. Różnica 1° w obrazie dalekich drzew jest niewidoczna; obrót kamery przez gracza działa jak w grze.
    internal static class DrzewaSlonce
    {
        internal static bool Wlaczone = true;
        internal const float Prog = 2f, ProgKamery = 1f;
        static AccessTools.FieldRef<TreeManager, Quaternion> ostatniCien, ostatniaKamera;
        static bool podmienCien, podmienKamere; static Quaternion prawdziwyCien, prawdziwaKamera;

        internal static void Zastosuj(Harmony h)
        {
            // Łatka zakładana zawsze – przełącznik w opcjach działa od razu (Wlaczone sprawdzane w Przed).
            var m = AccessTools.Method(typeof(TreeManager), "BeginRenderingImpl");
            var pole = AccessTools.Field(typeof(TreeManager), "m_lastShadowRotation");
            var poleK = AccessTools.Field(typeof(TreeManager), "m_lastCameraRotation");
            if (m == null || pole == null || poleK == null) { Debug.Log("[Watki] Drzewa: nieznana wersja gry – bez zmian."); return; }
            ostatniCien = AccessTools.FieldRefAccess<TreeManager, Quaternion>(pole);
            ostatniaKamera = AccessTools.FieldRefAccess<TreeManager, Quaternion>(poleK);
            h.Patch(m, prefix: new HarmonyMethod(typeof(DrzewaSlonce), nameof(Przed)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(DrzewaSlonce), nameof(Po)) { priority = Priority.Last });
        }

        static void Przed(TreeManager __instance, RenderManager.CameraInfo cameraInfo)
        {
            podmienCien = podmienKamere = false;
            if (!Wlaczone || cameraInfo == null) return;
            Quaternion ost = ostatniCien(__instance);
            float kat = Quaternion.Angle(ost, cameraInfo.m_shadowRotation);
            if (kat > 0.1f && kat < Prog) { prawdziwyCien = cameraInfo.m_shadowRotation; cameraInfo.m_shadowRotation = ost; podmienCien = true; }

            Quaternion ostK = ostatniaKamera(__instance);
            float katK = Quaternion.Angle(ostK, cameraInfo.m_rotation);
            if (katK > 0.1f && katK < ProgKamery) { prawdziwaKamera = cameraInfo.m_rotation; cameraInfo.m_rotation = ostK; podmienKamere = true; }
        }

        static void Po(RenderManager.CameraInfo cameraInfo)
        {
            if (cameraInfo == null) return;
            if (podmienCien) cameraInfo.m_shadowRotation = prawdziwyCien;
            if (podmienKamere) cameraInfo.m_rotation = prawdziwaKamera;
            podmienCien = podmienKamere = false;
        }
    }
}
