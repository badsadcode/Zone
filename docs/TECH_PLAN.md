# Zone — tech plan

*Bad Ideas Works, 10 December 2026. Sage, with Tom.*

An open-world first-person game in a fictional anomalous zone: factions, a living world, anomalies before mutants,
and an atmosphere that does the heavy lifting (simple models, serious light). Chibi characters, realistic lighting.
Inspirations: STALKER (the living world), Pacific Drive and Control (anomalies that break rules rather than just
hurt), Valheim (light and weather over polygons).

This document says how it is built. What was decided and why lives in [DECISIONS.md](DECISIONS.md); where borrowed
code came from lives in [PROVENANCE.md](PROVENANCE.md).

---

## 1. Engine and platform

- **Godot 4.8 .NET** (`F:\Godot4.8\`), C#, **.NET 10** (4.8's runtime config targets `net10.0`; SDK 10.0.405 installed).
- **Forward+** renderer: volumetric fog, SDFGI, SSR, SSAO/SSIL are all on the table.
- **Jolt** physics (built in since 4.4).
- **Texture streaming** (new in 4.8): `rendering/textures/streaming/*` settings, `TextureStreaming` singleton
  (VRAM budget, min/max LOD overrides, `FlushTextureStreaming()` for loading screens), `StreamedTexture2D`, and the
  `RenderStreamingTextureMemUsed` monitor. Enabled from day one; how textures opt in is verified in M1.
- Every studio project so far is on 4.7.2 / net8. **Zone is the first on 4.8**: code taken from them is ported, not
  dropped in.

## 2. The world: Wierna Basin

- **8 × 8 km, centred on the origin (±4096 m), no floating origin** (D3). At 4 km float precision is about 0.5 mm,
  and we avoid the ~30 files that had to react to rebases in Thornwake and the SDFGI reset on every rebase (JustBad D18).
- **Axes:** right-handed, +Y up, metres; **+X east, −Z north** (Noor Interchange, BadBuilding and Godot agree).
- **Design master:** Tom's map pack, `design/wierna-basin-v2/` (2088 px for 8192 m: **3.923 m per pixel**). It is
  map art, not geodata: we trace it, we do not sample heights from it.

### 2.1 Map art → world recipe (the tracing pipeline)

The first real engineering, because terrain, vegetation and settlements all hang off it.

1. **Masks by classification** (tool, offline): water, forest (conifer / broadleaf), field, orchard, marsh,
   built-up, rail, road. Colour + texture classification gets most of it; hand corrections are layers on top.
2. **Splines**: main river and tributaries (with width), roads (class), rail (with the siding). Traced, then
   simplified; rivers carry a flow direction.
3. **Places**: landmarks from `layout.json` plus everything visible: farmsteads, village plots, works, hill compound,
   glasshouses, bridges. Each gets a **stable id** (BadWORLD needs it, D5).
4. **Recipe** (`content/world/wierna.world.json`): seed, masks, splines, places, terrain rules. Engine-free C# reads it.

### 2.2 Terrain

- **Derived from the drawn world**, not from noise alone: rivers are the lowest ground, the floodplain and fields
  are flat, forest in the NW/NE/E rises into hills, the rail line constrains gradients, roads get cut and fill.
  Noise adds detail within those rules.
- **Baked once** (DeadRecon's `WorldBaker` model): height + water tiles to `world/wierna/`. The game loads tiles and
  never regenerates.
- **Tom sculpts in BadWORLD**; his `heights.bin` layers on the bake.
- **Far colour:** the map image itself (3.9 m/px) is the colour of distant terrain, like JustBad's `FarMap`.

### 2.3 Streaming

Ported from Thornwake's `WorldStreamer` (via BalticDrive), sized for 8 km:

- Nested LOD rings, 64 m level-0 tiles, worker-thread builds (**cap: cores − 2**), a **6 ms commit budget** per frame,
  old tiles kept until replacements are ready.
- Collision built in pieces across frames (8 ms budget), nearest first; bodies freeze over unbuilt ground (JustBad D14).
- A single far mesh for the whole 8 km plus a horizon ring of hills that are not walkable.

### 2.4 Vegetation

- **Fixed-lattice placement**: a tree is a pure function of its cell; the cell is its id (and its BadWORLD id).
- 3D trees in 128 m MultiMesh cells (2 LODs), impostors in 1 km cells, dithered hand-overs, a `tree_ready` handshake
  so impostors stay until the 3D trees exist. Trees from `E:\AntiGrav\JustBadTEXTURES\`.
- Ground cover in small cells near the player only. Fill MultiMesh buffers in one call (Thornwake: 100–420 ms spikes
  otherwise).

### 2.5 Buildings — BadBuilding

[BadBuilding](https://github.com/badsadcode/BadBuilding) (engine-free C#, Noor Interchange out, Godot importer addon)
already covers most of the basin: houses and pitched roofs (D25, D26), Podlasie wooden villages (D40, D44), farm
buildings (D27), garages and shacks (D28), industrial in three eras with chimneys (D17), brutalism (D32), churches
(D41, D43).

Plots come from the recipe, so a building's id is stable through regeneration. Done in M2 (D19): the art's roofs
become sites, `Core/Buildings/SettlementPlanner` sizes and types them, the baker runs BadBuilding (a pinned git
submodule) and merges them per 256 m cell. **What Zone adds to BadBuilding**
(improvements go into BadBuilding, not forked here):

1. **Interiors** for houses, farms and industrial buildings (today only the staircase block has them). The biggest job.
2. **Decay**: broken glass, collapsed roof sections, missing doors, boarded openings, stains, as an *abandonment*
   value per building or area.
3. **Glasshouses** (frame + glass grammar).
4. **Chibi-scale check** of doors, steps, sills and cover heights once character height is fixed (D7).

## 3. The living world — BadFactions

[BadFactions](https://github.com/badsadcode/BadFactions) is the A-Life: a theme-agnostic C# engine (.NET 8, no
dependencies) for factions, settlements, caravans, war bands, opinions and named people. Far away the world is
numbers; near the player a place materialises into individuals and hands events to the game. It ships a
`postapoc` pack. Zone needs:

- A **Zone theme pack**: stalker factions, the anomaly economy (artefacts as resources), the surge as a world event.
- A **host adapter**: BadFactions places ↔ recipe places; materialise and dissolve with hysteresis (DeadRecon used
  380 m in / 560 m out); squads off-screen are points on roads and paths.
- What BadFactions does not do (maps, combat, navigation) stays in the game.

## 4. Anomalies

Systemic, not scripted: each anomaly is a set of **rules** acting on physics, the player, NPCs, items and weather.
Engine-free core (state, rules, deterministic placement and drift) and a Godot side (fields, VFX, audio). The vertical
slice has three, each breaking a different rule (motion, space, time). The **surge** reshuffles anomaly placements,
drives factions to shelter and is the lightning showcase.

## 5. Characters and guns

- **Characters come from BadCharacterStudio** (`F:\Sage\BadCharacterStudio`, Tom: the improved version of BadCharacters), if we use BadCharacters models with animations. Their size sets the player's (D7); `--chartest=<glb>` checks one in Godot.
- **BadCharacters**: chibi characters, 49 sockets and 197 clips (as of `3e86864`). Gaps: no LOD chain, no
  Noor manifest. Zone needs first-person arms, so it will drive both.
- **BadGun**: gun generation that works with BadCharacters. Committed examples are stale; regenerate.

## 6. Atmosphere

Built fresh for Zone. Forward+ with volumetric fog, SSR, SDFGI and a weather and time-of-day system, plus lightning.
Quality presets from the start; profiling is a habit, not a phase. Known trap: `discard` in a fragment shader
disables early-Z (JustBad D21), so foliage needs care.

## 7. Code layout and engineering rules

```
Core/      Zone.Core — pure C#, no Godot: world frame, recipe, terrain rules, anomaly rules, sim glue
Game/      the Godot project (project.godot, Zone.csproj, scenes, src/)
Tests/     Zone.Core.Tests — xunit, headless
tools/     RUN_TESTS.cmd (the gate before every push), RUN_GAME.cmd, offline tools (tracer, baker)
design/    Tom's design masters (the map pack)
docs/      this plan, DECISIONS, PROVENANCE
```

- Simulation and generation in Core, tested headlessly; Game only draws, plays and adapts.
- Deterministic everything (seeded; per-object seeds, not shared random sequences: BadWORLD lesson).
- **Allocation discipline in per-frame code**, `GCLatencyMode.SustainedLowLatency` (JustBad D21).
- Warm up pipelines at start-up (draw every material once; JustBad D34).
- Headless lab tests print a `ZONE_*` line and exit non-zero on failure.

## 8. Milestones

| | Goal | Done when |
|---|---|---|
| **M0** | Project setup | Solution builds on 4.8 / .NET 10, tests pass, headless smoke passes, map pack in place. |
| **M1** | The basin exists | Tracing pipeline → recipe; terrain baked and streamed; BadWORLD round-trip works; walkable. |
| **M2** | It looks like the Zone | Vegetation, water, BadBuilding settlements, first atmosphere pass (fog, day/night, weather). |
| **M3** | You are in it | First-person chibi player, BadGun weapon, interiors in a few buildings, decay. |
| **M4** | It is alive | BadFactions with a Zone pack, two factions, squads moving across the map, materialising near the player. **First pass done (D31).** |
| **M5** | It is anomalous | Three anomaly types, artefacts, the surge with lightning. **Vertical slice.** |

## 9. Risks

1. **Streaming hitches** (terrain, trees, buildings arriving). Budgets and instrumentation from M1.
2. **Lighting cost** of SDFGI + volumetric fog + SSR in an open world. Presets and measurements early.
3. **Interiors** in BadBuilding: large and open-ended. Scope to a few archetypes first.
4. **Tracing quality**: map art is interpretive (roofs, vegetation). Hand corrections are a first-class layer.
5. **4.8 is new**: texture streaming and anything else new may have rough edges; keep fallbacks.
