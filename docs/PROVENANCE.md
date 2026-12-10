# Zone — provenance

Where borrowed code and assets come from. One row per thing taken; add the row in the same change that brings it in.

| What | From | Commit / version | Changes made here | Licence |
|---|---|---|---|---|
| Map pack "Zone: Wierna Basin", revision 2 (`design/wierna-basin-v2/`) | Tom (Bad Ideas Works) | delivered 10 Dec 2026 | none (copied as delivered); the full map and `layout.json` are also copied to `Game/assets/design/` as `wierna_v2.*` for the in-game preview | Bad Ideas Works |

| BadWORLD Godot kit and bridge (`Game/src/BadWorld/Bridge`, `Kit`) | BadWORLD (`integrations/godot/install.ps1`) | `2aaf377` (see `KIT_VERSION.txt`) | none (never edited here) | Bad Ideas Works |

## Planned (not yet brought in)

| What | From | Why |
|---|---|---|
| Terrain streaming (`WorldStreamer`, `TileBuilder`) | Thornwake_Rewrite (via BalticDrive) | nested LOD rings, worker builds, frame budgets |
| World baker and baked tiles | DeadRecon (`tools/WorldBaker`, `BakedWorld`) | bake once, game never regenerates |
| Tree field and impostors | Thornwake / BalticDrive (`TreeField`) | lattice trees, impostors, dithered hand-overs |
| Building generation | BadBuilding (library) | settlements, works, hill compound |
| Living world | BadFactions (library) | factions, squads, settlements |
