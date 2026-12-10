using System;
using System.Diagnostics;
using ICities;
using Debug = UnityEngine.Debug;

namespace Watki
{
    // Pomysł gracza: sprzątać pamięć wtedy, gdy gra i tak stoi – przy zapisie (ręcznym i autozapisie).
    // Pauza GC zależy od wielkości żywej sterty, nie od ilości śmieci, więc trwa tyle samo, ale chowa się w zapisie.
    // Po sprzątaniu licznik odśmiecacza startuje od zera, a z balastem następne samoczynne sprzątanie wypada
    // dopiero po kilku minutach – zwykle już po kolejnym autozapisie.
    public class SprzatanieZapis : SerializableDataExtensionBase
    {
        public override void OnSaveData()
        {
            if (!Balast.Wlaczone) return;
            try
            {
                var sw = Stopwatch.StartNew();
                long przed = GC.GetTotalMemory(false);
                GC.Collect();
                Debug.Log("[Watki] Sprzątanie przy zapisie: " + sw.ElapsedMilliseconds + " ms, sterta "
                    + (przed >> 20) + " → " + (GC.GetTotalMemory(false) >> 20) + " MB");
            }
            catch (Exception e) { Debug.LogWarning("[Watki] Sprzątanie przy zapisie: " + e.Message); }
        }
    }
}
