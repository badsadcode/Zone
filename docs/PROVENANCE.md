# Zone — provenance

Where borrowed code and assets come from. One row per thing taken; add the row in the same change that brings it in.

| What | From | Commit / version | Changes made here | Licence |
|---|---|---|---|---|
| Map pack "Zone: Wierna Basin", revision 2 (`design/wierna-basin-v2/`) | Tom (Bad Ideas Works) | delivered 10 Dec 2026 | none (copied as delivered); the full map and `layout.json` are also copied to `Game/assets/design/` as `wierna_v2.*` for the in-game preview | Bad Ideas Works |
| BadWORLD Godot kit and bridge (`Game/src/BadWorld/Bridge`, `Kit`) | BadWORLD (`integrations/godot/install.ps1`) | `2aaf377` (see `KIT_VERSION.txt`) | none (never edited here) | Bad Ideas Works |
| Rock material `rock_cliff_rough_01` (albedo, normal, ORM) → `Game/assets/ground/rock_*.png` | `F:\Codex\GameTextures_PBR` (Tom's PBR library) | as on disk, 11 Dec 2026 | renamed only | Bad Ideas Works |
| Ground layers `Game/assets/ground/*` (nine materials) | Tom's Zone Direct texture set (`content/textures-direct`), via `tools/groundgen` | delivered 11 Dec 2026 | colour as is; normal and roughness derived from it | Bad Ideas Works |
| Building surfaces `Game/assets/building/*` (13 materials, D30) | Tom's Zone Direct texture set (`content/textures-direct`), via `tools/groundgen` (`building_layers.json`) | delivered 11 Dec 2026 | colour as is; normal and roughness derived from it | Bad Ideas Works |
| Zone texture packs `content/textures` (first) and `content/textures-direct` (Direct) | Tom | delivered 11 Dec 2026 | unpacked from his zips | Bad Ideas Works |
| Character models `content/characters/*_rigged.glb` | Tom, made with BadCharacters | delivered 11 Dec 2026 | none | Bad Ideas Works |
| Plants: 27 species × 2 specimens, LOD0–2 (`Game/assets/flora/*.glb`, repacked) | `E:\AntiGrav\JustBadTEXTURES\Polish_Landscapes\Varied` (Tom's) | as on disk, 11 Dec 2026 | three LODs merged into one GLB sharing textures (`tools/flora/pack_flora.py`) | Bad Ideas Works |
| BadBuilding library (`extern/BadBuilding`, git submodule; Core, the baker and the game use `BadBuilding.Core`) | [badsadcode/BadBuilding](https://github.com/badsadcode/BadBuilding) | `a1e8ef1` (house interiors D45, decay D46 and surfaces D47, added for Zone) | none (used as is; improvements go upstream, D6) | Bad Ideas Works |
| River water shader (`Game/shaders/river.gdshader`) | Tom's River ([badsadcode/river](https://github.com/badsadcode/river), `Game/Shaders/River.gdshader`), via Riverborn | `719efe6` | `world_origin` a plain uniform; an added sky-colour reflection term (D22) | Bad Ideas Works |
| Procedural water textures (`Game/src/World/WaterTextures.cs`) | Tom's River (`Game/World/ProceduralTextures.cs`), via Riverborn | `719efe6` | namespace only | Bad Ideas Works |
| Two-bone arm IK (`Game/src/Player/ArmsIK.cs`) | Riverborn (`Game/Canoe/PaddlerIK.cs`) | `effec85` | the paddle's chest twist left out; each hand optional (D27) | Bad Ideas Works |
| BadGun generator (`extern/BadGun`, git submodule) and the guns it makes (`Game/assets/guns`, by `tools/guns/make_guns.cmd`) | [badsadcode/BadGun](https://github.com/badsadcode/BadGun) | `f36a707` | none (used as is; generated assets committed) | MIT |
| BadFactions engine (`extern/BadFactions`, git submodule; Core uses `BadFactions.Core`) | [badsadcode/BadFactions](https://github.com/badsadcode/BadFactions) | `25deffa` (patrols and held groups, added for Zone) | none (used as is; improvements go upstream, D6) | Bad Ideas Works |

## Planned (not yet brought in)

| What | From | Why |
|---|---|---|
| Terrain streaming (`WorldStreamer`, `TileBuilder`) | Thornwake_Rewrite (via BalticDrive) | nested LOD rings, worker builds, frame budgets |
| World baker and baked tiles | DeadRecon (`tools/WorldBaker`, `BakedWorld`) | bake once, game never regenerates |
| Tree field and impostors | Thornwake / BalticDrive (`TreeField`) | lattice trees, impostors, dithered hand-overs |
| Living world | BadFactions (library) | factions, squads, settlements |
