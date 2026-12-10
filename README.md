# Multi-Core Simulation Boost (Cities: Skylines)

Source code of **[Multi-Core Simulation Boost](https://steamcommunity.com/sharedfiles/filedetails/?id=3850568136)**, a Cities: Skylines mod by NerdTV4K.

> The code is published so you can see exactly what the mod does. See [LICENSE](LICENSE) – reading, building for yourself and reporting bugs is welcome; re-uploading the mod or reusing the code requires permission.

## What it does

The game simulates almost everything – vehicles, citizens, buildings – on one CPU thread. This mod spreads that work over many cores without changing the result:

- **Vehicles and citizens** (`Pojazdy.cs`, `PojazdyRownolegle.cs`, `Rownolegle.cs`) – the map is split into 400 m tiles simulated in 4 phases, so tiles running at the same time are never neighbours.
- **Buildings** (`Budynki.cs`) – simulated in parallel; everything touching shared state (spawning/releasing, path requests, building and district counters, money) goes through one lock and runs one at a time, like in the game.
- **Pathfinding** (`Sciezki.cs`) – more pathfinding threads than the game's 4.
- **TM:PE** (`SilnikTras.cs`, `TrasyTmpe.cs`) – a faster port of TM:PE's own route calculation (same algorithm, about 30% less time per route), used only with TM:PE 11.9.4; otherwise TM:PE's original runs. Based on TM:PE (MIT), see [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md).
- **Fewer stutters** (`InterfejsBezSmieci.cs`, `Balast.cs`, `Komunikaty.cs`, `Priorytet.cs`) – less garbage from the UI, a memory reserve, a silenced repeated log message and a higher process priority.
- **Other stages** (`Obywatele.cs`, `Kroki.cs`, `Teren.cs`, `Woda.cs`, `PradWoda.cs`, `DrzewaSlonce.cs`) – citizens, terrain, water, power and other simulation steps.
- **Smooth pace and CPU limit** (`Plynnosc.cs`, `Zegar.cs`, `LimitProcesora.cs`, `Stream.cs`) – steadier speed, at most 75% of the CPU, a streaming mode.
- **Compatibility with other mods** (`ObceLatki.cs`, `SzybkieObce.cs`) – checks other mods' patches and decides what can stay parallel.
- **Alt+W** (`Podglad.cs`, `OknoWatkow.cs`) – live view of how busy each part of the game is.

The mod only applies Harmony patches in memory while the game runs. Nothing is saved into your city and game files are never changed. Every part can be switched off in Options, and the mod checks patches other mods put on the parts it runs in parallel: verified ones stay multi-threaded, for unknown ones only that part runs one-by-one or under a lock (the reason is written to `output_log.txt`).

## Repository layout

| Folder | Contents |
|---|---|
| `mod/` | The mod itself |
| `shared/` | Welcome/update window and options page shared by all NerdTV mods |

Comments and identifiers are mostly in Polish.

## Building

Requirements: .NET SDK (6 or newer), Cities: Skylines and a Workshop subscription to [TM:PE 11.9.4](https://steamcommunity.com/sharedfiles/filedetails/?id=1637663252) (only to build; players do not need it).

```
dotnet build mod -c Release -p:SteamLibrary="D:\SteamLibrary\steamapps"
```

`SteamLibrary` defaults to `C:\Program Files (x86)\Steam\steamapps` (see `Directory.Build.props`). Built files go to `wydanie/`: copy `Watki.dll` and `CitiesHarmony.API.dll` into a folder in `%LOCALAPPDATA%\Colossal Order\Cities_Skylines\Addons\Mods\` to test locally (disable the Workshop version first).

## Reporting bugs

Open an issue here, comment on the Workshop page or write on [Discord](https://discord.gg/WgwxpsVKrb). Please include what happened, your list of enabled mods and `output_log.txt` from `Cities_Data`.

## Support

The mod is and will stay completely free. If you like it and want to support further development:

[![Buy Me a Coffee](assets/bmc_srodek.png)](https://buymeacoffee.com/NerdTV) (card, Apple/Google Pay)

[![Donate via Tipply](assets/tipply_en_c.png)](https://tipply.pl/@NerdowniaTV) (BLIK, Polish bank transfer)