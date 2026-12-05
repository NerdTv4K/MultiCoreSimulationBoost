using ColossalFramework;
using UnityEngine;

namespace Watki
{
    // Building.RemoveOwnVehicle przy uszkodzonej liście pojazdów budynku loguje „Vehicle not found!” z pełnym śladem stosu
    // (Environment.StackTrace) – w zepsutych zapisach setki razy na sekundę, co produkuje dużo śmieci w pamięci.
    // Zamiennik robi dokładnie to samo na liście, tylko bez budowania tekstu i logu (licznik wyciszeń zamiast tego).
    internal static class Komunikaty
    {
        internal static volatile bool Wycisz = true;
        private static long wyciszone, zgloszone;

        internal static bool RemoveOwnVehiclePrefix(ref Building __instance, ushort vehicleID, ref Vehicle data)
        {
            if (!Wycisz) return true;
            VehicleManager instance = Singleton<VehicleManager>.instance;
            ushort num = 0;
            ushort num2 = __instance.m_ownVehicles;
            int num3 = 0;
            int limit = (int)System.Math.Max(16384u, instance.m_vehicles.m_size);
            while (num2 != 0)
            {
                if (num2 == vehicleID)
                {
                    if (num != 0)
                        instance.m_vehicles.m_buffer[num].m_nextOwnVehicle = data.m_nextOwnVehicle;
                    else
                        __instance.m_ownVehicles = data.m_nextOwnVehicle;
                    data.m_nextOwnVehicle = 0;
                    return false;
                }
                num = num2;
                num2 = instance.m_vehicles.m_buffer[num2].m_nextOwnVehicle;
                if (++num3 > limit) break;
            }
            // Pojazdu nie było na liście (albo lista była zapętlona) – gra w tym miejscu tylko loguje błąd.
            if (++wyciszone >= zgloszone * 2 + 1000)
            {
                zgloszone = wyciszone;
                Debug.Log("[Watki] Wyciszono komunikatów „Vehicle not found” (uszkodzone listy pojazdów budynków): " + wyciszone);
            }
            return false;
        }
    }
}
