# Zone — decisions

Every decision with its reason. Next number after the last `## D…`. Never renumber; reverse a decision with a new one.

## D1 — Godot 4.8 .NET, C#, .NET 10, Forward+, Jolt (Tom, 10 Dec 2026)
4.8 brings texture streaming, which an open world needs (VRAM budget, mip streaming). 4.8's GodotSharp targets
`net10.0`, so the game and Core target `net10.0`. Forward+ for volumetric fog, SDFGI and SSR. Jolt for physics.
The 4.8 NuGet packages come from the install (`F:/Godot4.8/GodotSharp/Tools/nupkgs`, see `NuGet.Config`), so a
build needs no network for them.

## D2 — Core / Game / Tests split (JustBad's model)
Generation, simulation and rules live in `Core/` (no Godot reference, warnings as errors) and are tested headlessly
in `Tests/`. `Game/` is the Godot project and only draws, plays and adapts. Reason: the hard parts get fast tests,
and BadWORLD exports and offline tools can run the same code without the engine.

## D3 — An 8192 m square, centred on the origin, no floating origin (Tom, 10 Dec 2026)
The map pack proposes 8 × 8 km. We use **8192 m** (±4096 m): 128 level-0 tiles of 64 m, power-of-two everything,
and only 2.4 % larger than the art's suggestion. The map art then has **3.923 m per pixel**.
No floating origin: at 4 km float precision is about 0.5 mm. Thornwake needed ~30 files to follow rebases and
JustBad found every rebase resets SDFGI (its D18), which matters in a game built on its lighting.

## D4 — Axes: +X east, −Z north, +Y up, metres
Noor Interchange (right-handed, +Y up, metres), BadBuilding (+X east, +Z south) and Godot agree. Map art has row 0
north and column 0 west, so pixel (u, v) maps to x = (u − 0.5)·8192, z = (v − 0.5)·8192. `Core/World/MapFrame.cs`
owns the conversion; nothing else converts by hand.

## D5 — The map pack is the design master; the world is traced from it, never sampled
`design/wierna-basin-v2/` (Tom's map pack, revision 2) is map art, not geodata (its README says so). We trace it into
a world recipe: masks, splines, places with stable ids. Terrain is derived from what is drawn (rivers low, floodplain
flat, forest on the hills), not read from the colours. Stable ids are required so BadWORLD overrides survive
regeneration.

## D6 — Tools are improved in their own repos, not forked into Zone
BadBuilding (interiors, decay, glasshouses), BadFactions (Zone theme pack, host adapter), BadCharacters (first-person
arms, LODs, manifest), BadGun, BadWORLD. Zone consumes them through their outputs (Noor Interchange files, JSON) or
their engine-free libraries. Code ported from games (Thornwake, DeadRecon, JustBad, BalticDrive) is recorded in
`PROVENANCE.md`.

## D7 — Character height is decided before any building or level metrics
Chibi proportions change what a door, a step, a window sill and waist-high cover mean. Decide the player's height
and eye height first (M3 at the latest, before interiors), then check BadBuilding's openings and stairs against it.
**Decided (Tom, 11 Dec 2026): the height is whatever BadCharacters generates.** The game measures the character model at start (`Core/Characters/CharacterMetrics`: head-top socket, neck marker, shoulders) and sizes the player from it; the eye sits halfway up the head. Tom's four models (`content/characters/*_rigged.glb`, 269 clips each, 25-joint humanoid) are 1.00 m: hips 0.40 m, shoulders ±0.125 m at 0.65 m, neck ~0.73 m, eyes ~0.86 m. Speeds scale with height (walk 3.0, sprint 5.5 m/s at 1 m) and are tuning knobs. **Decided (Tom, 11 Dec 2026): the world stays at real human size.** Doors, steps, storeys, furniture and cover are built as BadBuilding builds them for people; the 1 m chibis live in full-size buildings. Consequences: a step or stair riser (~0.17 m) must stay climbable for a 1 m character (the controller's step height), window sills (~0.9 m) are chest-high cover and hard to see over, and doorknobs and switches sit at head height.
**Then (Tom, 11 Dec 2026): the characters are drawn at 1.75 m** (`content/characters/characters.json`), chibi proportions kept. The game scales the BadCharacters model and its measured metrics by height ÷ 1 m (`CharacterMetrics.ScaledTo`): eyes 1.51 m, capsule, reach, the IK targets and the guns (0.6 of real per metre of character, so about 1.05× real) all follow. Speeds are a person's rather than scaled: walk 3.5, sprint 6, crouch 1.6, swim 1.8 m/s, a 0.6 m jump. The paragraph above ("1 m chibis in full-size buildings") is superseded: doors, sills and steps now fit.

## D8 — Texture streaming on from the start
`rendering/textures/streaming/enabled=true`. Reason: retrofitting VRAM budgets late is painful. How imported
textures opt in (whether they become `StreamedTexture2D` on import or need an import option) is verified in M1;
until then the setting is harmless.

## D10 — The tracer: classified masks plus hand-guided lines, "close, then tweak" (Tom, 11 Dec 2026)
Tom: precision is not the goal; get close, then tweak. So:
- **Land cover** by nearest training patches (`tools/tracer/samples.json`) plus map rules (marsh only within ~235 m
  of water, orchards only as big blocks, small water blobs are roofs). Plain k-means clustering was tried first and
  gave muddy, meaningless groups.
- **Rivers, roads and rail are guided**: a few hand waypoints per line (`guides.json`), routed along the water mask or
  the drawn line. Fully automatic skeletons were tried first: 448 river fragments from the marsh, and the bridge cut
  the Wierna in two. A dozen waypoints per line is cheap and is also the tweak knob.
- **Places** are dense built-up areas with the traced roads cut out (otherwise roads chain every village into one).
- **Positions from the art, sizes from reality**: the art draws houses ~30 m long and roads ~20 m wide. Road and rail
  widths in the recipe are real ones (7/5/3.5 m roads); river widths are measured (the Wierna is drawn ~100 m wide).
- Tooling is Python (numpy, scipy, scikit-image): offline only, never shipped. The recipe (`zone.world/1`) is plain
  JSON read by `Core/World/WorldRecipe.cs`; tests check it is inside the basin and the drawn facts hold.
- **Ids from position** (rounded to 50 m) for lakes and places, from the guide for lines, so a retrace keeps them.
Known quirks, left for tweaking: works and hill compound are one place (they touch); autumn broadleaf stands at forest
edges read as "orchard"; the built-up class is generous at shadowy forest edges.

## D11 — Terrain derived from the recipe, baked to 4 m tiles (11 Dec 2026)
`Core/Terrain/TerrainGenerator` (pure, deterministic, ~1.5 s for the basin) builds a 2049² grid at 4 m:
- **Rivers set the level**: the Wierna falls from 196 m (north edge) to 180 m (east edge); brooks start 12 m above
  the point where they join. The floodplain rises 2.5 m over the first ~120 m from the water, then 6 m per km.
- **Drawn forest becomes hills**: forest share blurred over ~300 m drives broad fBm hills with ridges as an accent,
  up to ~155 m above the valley, fading toward rivers. Pure ridged noise was tried first: wormy blobs.
- **Continuity**: the nearest-river level jumps where the nearest point switches (upper/lower Wierna, a brook), which
  drew dead-straight seams across the valley; away from the water the level and bank distance are blurred fields.
- **Roads and rail run in valleys**: hills fade within ~450 m of them. Without it the drawn rail (along a forest edge)
  needed a 60 m cutting. Lines get smoothed profiles (rail: 300 m window, 1.2 % grade limit), with cut-and-fill
  sides sloping ~1:2 (up to 60 m wide). Settlements are smoothed.
- **Channels and lakes are carved last**, so roads cross rivers as recorded **bridges** (deck ≥ water + 4 m;
  under 12 m span a culvert; under 2 m only touching the bank, dropped). The tracer's river widths now use an 80th
  percentile over 15 points, because the bridge itself pinched the measured width to 14 m.
- **Baked** by `tools/WorldBaker` to `Game/world/wierna` (git-ignored; the gate and RUN_GAME bake it): 8×8 tiles of
  257² uint16 (0.05 m steps from −100 m) for heights and water levels, a `zone.baked/1` manifest with the bridges, and
  `hillshade.png` / `relief.png` previews. 4 m is enough for the concept; finer detail can come from a later revision.
Everything is a knob in `TerrainSettings`, for "close, then tweak".

## D12 — BadWORLD round-trip: terrain, splines, landmarks, traced places (11 Dec 2026)
Following BadWORLD's GAME_INTEGRATION.md. Kit `2aaf377` installed by its `install.ps1` into `Game/src/BadWorld`
(`Bridge/`, `Kit/`: never edited here). Zone's side is `Game/src/BadWorld/ZoneBadWorld.cs`.
- **Profile** `zone.badworld-game.json` (repo root): `gameRoot` is `Game` (the Godot project), Godot 4.8 path
  (the shared base still names 4.7.2), overrides at `Game/badworld/wierna.overrides.json` (inside the Godot project
  so the game loads it as `res://`). The foundation is `Game/.badworld/foundation` (git-ignored).
- **Export** (`--badworld-export=<dir>`): the baked tiles referenced in place (our format already is BadWORLD's:
  uint16-le, −100 m, 0.05 m, 0 = dry); rivers, roads and rail as splines; landmarks and traced places as markers.
  Byte-identical run to run (checked by hash). Never includes Tom's changes (`BadWorldOverrides.Disable`).
- **Ids**: `zone:landmark/<layout id>`, `zone:place/<recipe place id>` (position-based, D10), `zone:river|road|rail/<id>`.
- **What Tom can edit**: sculpt the terrain (added to every tile the game loads, so drawing, pins and later collision
  follow); move, delete, relabel or add landmarks (pins follow, his height wins). Traced places are **locked**
  (move, delete): their buildings will come from the outline, so a moved marker would mean nothing; notes on them work.
- **Test mode** `--badworldtest` (with `--badworld-overrides=<scratch file>` for tests): the kit's report, plus the
  biggest height change checked game-vs-baked-tile; exit code = conflicts.
- **Proven** with a scratch `WorldDocument` script: landmark moved, landmark placed, 30 m mound sculpted, note left →
  all applied, 0 conflicts; a stale edit (expected position off by 50 m) is skipped and reported as a conflict.
Rules from BadWORLD: Tom's files (`*.overrides.json`, `CHANGES.md`, `*.heights.bin`, `badworld.groups.json`,
`assets/badworld/`) are never edited, regenerated or deleted by Sage; kit changes go through the BadWORLD session.

## D13 — Walkable: colliders and detail near the player, a first-person walker, placeholder bridge decks (11 Dec 2026)
- **Terrain** (`TerrainView`): every tile at 8 m; tiles within 700 m of the camera get a 4 m mesh built on a worker
  and committed one per frame (the only main-thread cost: uploading 66k vertices). A stand-in for the real
  streamer (TECH_PLAN §2.3), fine while the whole 8 km fits in memory.
- **Collision**: a Jolt `HeightMapShape3D` per tile within 350 m of the player, freed past 800 m. Scaled **uniformly**
  (heights ÷ 4 m, node × 4): physics engines dislike non-uniform scale. The walker holds still over a tile without a
  collider (JustBad D14). Tom's BadWORLD sculpting is in the heights, so it is walkable too.
- **Walker** (`PlayerController`): walk 4.2, sprint 7.5, crouch 2 m/s, jump, 46° slopes; wades, and swims (head above
  water) where the water is over 1.3 m deep. Height 1.75 m, eye 1.63 m are **placeholders** until D7 (chibi
  height). On its first physics frame it stands on whatever is really below (raycast from above: a bridge deck is
  not terrain). Capturing the mouse warps the cursor, which arrives as one big motion: the first one is ignored.
- **Bridges**: placeholder concrete decks from the recorded bridges (ramp, level span at the recorded deck, ramp).
- **Start**: on the valley road south of the southwestern bridge, facing it (`--start=x,z,heading` to choose).
  F8 switches to the fly camera and back.
- **Gate**: `--walktest` walks the autopilot 75 s over the bridge (headless, `--fixed-fps 60`, ~3 s) and fails if the
  walker sinks into the ground, swims, stalls or doesn't cross.
- **Known, for M2**: up close the ground is the map art at 3.9 m per pixel, a blur. Ground materials per land-cover
  class are the first look task (an artistic call, with Tom). Water casts no shadow (a flat sheet at a grazing sun
  shadowed itself into stripes).

## D14 — Ground: the map art's colour, per-class detail up close, modelled roads, rock on slopes (11 Dec 2026)
Texture libraries checked: `F:\Codex\GameTextures_PBR` has PBR rock, bark, planks and masonry but **no ground**
(grass, soil, mud, gravel, asphalt); `E:\AntiGrav\JustBadTEXTURES` has the vegetation we want later
(Polish_Landscapes) and ground textures in JustBad's **tropical pixel-art** style (wrong for this basin). So:
- **Colour** stays Tom's map art (it already has the basin's autumn palette), far and near.
- **Detail** per land class (grass, forest floor, furrowed soil, marsh, gravel, asphalt, dirt track, riverbed):
  greyscale, mid-grey on average, multiplied onto the colour; normal and roughness too; fades out 25 → 220 m.
  **Placeholders** made by `tools/groundgen` (procedural, tileable, 512 px per 4 m). A proper ground set with the
  same names replaces them without code changes.
- **Rock** (`rock_cliff_rough_01` from GameTextures_PBR) on steep ground, triplanar with whiteout normals.
- **Surface map** baked with the terrain (`surface.png`, 4 m): land class, nearest road's class, signed distance to
  the road and rail edges. Distances are exact near lines (the grid distance stepped in 4 m stairs), so road edges
  are crisp at any distance.
- **The art's painted roads are painted out**: the art draws roads ~20 m wide and pale; with modelled 5–7 m roads
  the band read as a white field. The tracer inpaints the pale pixels near each road (and a band along the rail)
  from their surroundings (`colour.webp`) and gives the land under them its neighbours' class.
- **Roads are now traced on the band's centre**: the fine ridge filter followed one edge of the art's 5 px band
  (20 m off); roads use a coarser one (rail keeps the fine one: its tracks are thin).
- Built-up land gets grass detail (villages are mostly gardens; gravel made them a boulder field).
- The default start and the walk test now derive from the baked bridge (a 2° change after the retrace walked the
  autopilot off the 8 m deck). The road-grade test skips bridges (under a deck the ground is the river channel).
Shader: `Game/shaders/terrain.gdshader`; material and arrays: `Game/src/World/GroundMaterial.cs` (arrays built from
PNGs at runtime: an exported build will need them as imported Texture2DArray resources).

**Update (11 Dec 2026): Tom's Zone texture pack replaces the placeholders.** `content/textures` (100 tileable 512 px colour maps made for the Wierna Basin, with a roughness hint each). `tools/groundgen` now builds the ground layers from it: `layers.json` picks the material per layer (grass: wet verge grass, forest: oak forest duff, fields: sun-bleached fallow, marsh: reed-bed litter, roads: broken asphalt with hairlines, tracks: ochre rutted dirt, river bed: river pebbles, rail: weathered ballast), with a tile size and a tint each; normals come from the colour's lightness (the pack has none, so the relief is kept gentle). Up close the shader shows the material, tinted toward the map's local colour by its layer's tint (0 under forest: there the map shows the canopy); far away the map art. Water is drawn at 4 m. Known: rutted dirt doesn't follow a lane's curve yet; far banks show the 8 m mesh until proper LOD streaming.

**Update (11 Dec 2026): the Direct set replaces the first pack.** Tom's `Zone-Direct` textures (unpacked into `content/textures-direct`, 100 photo-style 512 px colour maps, each from its own generated swatch, no drawn detail) look far more real than the first pack (`content/textures`, kept). Same nine layers, Direct counterparts: wet verge grass, oak forest duff, sun-bleached fallow, reed-bed litter, roadside gravel, aged asphalt, ochre rutted dirt, river pebbles, railway ballast. `groundgen` reads both index formats for the roughness hints.

## D15 — The atmosphere: a real sun, a custom sky, fog in layers, weather as data (11 Dec 2026)
Built fresh (D9), for the Valheim idea: simple models, light and air doing the work.
- **Sun** (`Core/Sky/SunModel`): declination and hour angle for 49.5° N in mid-October (day 290): noon at ~31°,
  daylight ~7:00–17:00, low warm mornings and evenings. A simple moon rises as the sun sets. Tested.
- **Sky** (`Game/shaders/sky.gdshader`): gradient by sun height, warm glow toward a low sun, sun disc with a glow
  that widens in haze, procedural clouds lit from the sun's side (moonlit at night), stars hashed per direction
  cell. Sin-free hashes: `sin()` hashing lost GPU precision and drew wedges into the clouds.
- **Fog in layers** (`AtmosphereController`): distance fog tinted by the sky (aerial perspective), height fog under
  245 m, volumetric fog around the camera for sun shafts, and a mist `FogVolume` lying on the valley floor (thickest
  at dawn, dusk and night). Lesson: volumetric fog is per metre; 0.005–0.02 made the valley a white-out from the
  hills, 0.001–0.004 is right.
- **Light**: AgX tonemapping, SSAO, SSIL, SSR (the river), gentle glow, SDFGI; sun shadows over 700 m in four
  splits. Storms darken ambient light, fog and exposure, not only the sky.
- **Weather as data**: `content/atmosphere/weather.json` (clear autumn, overcast, morning mist, storm), eased over
  ~20 s when it changes. Keys: `[` `]` hour back/forward, `P` pause the clock, `F5` next weather; a day lasts 48 real
  minutes. `--time=` and `--weather=` for shots; `--perf` measures (vsync off): ~400 fps at 1600×900 on an RTX 3080
  with everything on.
- **Open, Tom's eye needed**: golden hour is very orange; mist reads pink from above; grass stays summer-green.
  Lightning for storms (and the surge) is the next atmosphere piece.

## D16 — Lightning, synthesized thunder, and the surge (11 Dec 2026)
- **Lightning** (`Core/Sky/Lightning`, tested): strikes as a Poisson process at the weather's rate (storm: 4 a
  minute; `lightning` in weather.json), landing uniformly over a 250–3500 m ring around the camera; bolts by
  midpoint displacement from a cloud base 1400 m up, with downward branches that die out in the air. Seeded.
- **In game** (`LightningController`): the bolt as camera-facing glowing ribbons, flickering in 2–4 pulses; an
  omni light at the strike lights the ground; the sky's flash lights the clouds *around the strike* (a global
  flash turned night into day) and the fog glows blue-white.
- **Thunder** (`Thunder`): no sound assets yet, so it is synthesized: brown noise low-passed into a rolling rumble,
  a sharp crack for strikes within ~1.2 km, arriving distance / 343 s after the flash, longer and duller the further
  away. Not yet judged by ear.
- **The surge** (`Core/Sky/Surge`, tested; `SurgeController`): warning 60 s → peak 40 s → fade 30 s from
  `content/atmosphere/surge.json`. It pulls sky, fog and light toward its colours, dims the sun, thickens clouds,
  raises lightning to 25 a minute, crawls fine glowing veins through the clouds (thin noise zero-crossings: the first
  try drew thick cartoon rivers), and ends its peak with one great strike close by. It emits `PhaseChanged` so factions
  and anomalies can react. **The colours are a first take, Tom's call.**
- Keys: `F6` starts a surge. Shots: `--surge=warning|peak|<seconds>`, `--strike=dx,dz`. `--perf` now measures by time
  (3 s settle, 8 s measure; at 400 fps the old 600 frames were 1.5 s): ~390 fps in a surge peak, worst frame 13 ms.

## D17 — Vegetation: Tom's Polish_Landscapes plants, baked by habitat, streamed in 256 m cells (11 Dec 2026)
- **Assets**: the *Varied* set of `E:\AntiGrav\JustBadTEXTURES\Polish_Landscapes` (same meshes as *Light*, eight leaf
  cards per species instead of two). 27 species in `content/vegetation/flora.json` (habitats, autumn). The source
  GLBs each embed the same textures in all three LODs, so `tools/flora/pack_flora.py` merges each specimen's LOD0–2 into
  one GLB sharing one set of textures (`Game/assets/flora`, 54 files, 67 MB; a first try appended the unused
  textures too: 184 MB).
- **Placement** (`Core/Vegetation`, tested on a made-up strip): three lattices (trees 6 m, shrubs 4 m, reeds 2.2 m);
  each cell rolls its own seeded dice, so a cell is a plant's id (BadWORLD later) and changing one never moves its
  neighbours. Habitats from land class, height, forest share, water distance and depth: forest (conifers take the hills
  above ~205 m), forest edge (birch, aspen, hazel), riverbank and marsh (alder, willow), shore and marsh (reeds, sedges),
  meadow (lone oaks, limes, hawthorn), orchards (fruit trees in rows on the lattice), villages (fruit, lime, elder,
  lilac). Never on roads, rail, deep water or cliffs. Baked by the WorldBaker into `plants.bin` (28 bytes a plant):
  1.66 M plants in under 5 s.
- **Drawing** (`VegetationView`, `foliage.gdshader`): cells built on workers and committed a few per frame; one
  MultiMesh per species and specimen per cell, its mesh switched LOD0/1/2 by distance; trees to 750 m, shrubs 300 m,
  reeds 160 m. The shader sways the plant and flutters leaves, lets light through them, and **turns them autumnal by
  the map's colour where they stand**, as much as the species turns.
- **Performance**: 128 m cells meant ~3000 draw calls and 37–44 fps. 256 m cells, foliage-only far LOD (trunks hide in
  the crown) and tree shadows within 120 m only: ~1000 draws, 84 fps in deep forest, 120 by the bridge (RTX 3080,
  1600×900, everything on).
- **Not yet**: trunk collision, BadWORLD
  export of plants, grass blades.
- Grass texture now repeats every 2 m (Tom: it looked too big).

## D18 — Impostors: every tree as a far card, one texture array, ~80 draws for the basin (11 Dec 2026)
- **Cards baked offline**: `-- --bake-impostors` (needs a window) renders each tree specimen's LOD0 from the side,
  unlit, orthographic, into a 256 px transparent PNG (`Game/assets/flora/impostors`, 40 cards, 1.6 MB, committed),
  plus each card's size in metres. Re-bake after re-packing the plants.
- **Drawn as one MultiMesh per 1 km cell holding every tree in it** (all species: the cards are layers of one
  `Texture2DArray`; per instance: layer, autumn, size). 682,670 cards in 80 cells.
- **Shader** (`impostor.gdshader`): the card turns toward the camera about the vertical; the crown is lit as if round;
  autumn colour from the map by the same rule as the 3D trees; cards nearer than 680 m collapse to nothing, and between
  680 and 760 m they dither in where the 3D trees (to 750 m) end. No visible seam at ground level.
- **Cost**: almost none. 117 fps by the bridge (was 120), 77 in deep forest (was 84), 132 looking over the whole basin
  from 600 m up (RTX 3080, 1600×900). The far hills are forested now instead of bald.

## D19 — Settlements: the art's roofs become BadBuilding buildings, merged per 256 m cell (11 Dec 2026)
- **Where buildings stand comes from the art.** The map draws every house as a little roof. The tracer
  (`tools/tracer/buildings.py`) finds compact patches of roof colour on built-up land, off the roads: red-brown tiles,
  grey slate or sheet, dark tar. First it finds big halls (closed-up grey roofs), then ordinary roofs. Each patch
  becomes a site in the recipe (`buildings`): position, its main axis, its size as drawn, its colour. Ids come from the
  position at 10 m (`building@x,z`).
- **Landmarks are placed by hand.** At the works the detection found yards, cars and coal heaps, and the
  great halls came out in pieces. The works halls, the hill compound's blocks and a school are in
  `tools/tracer/guides.json` (`buildings`), with real sizes and BadBuilding styles: industrial 1910–1970, brutalism,
  civic. Automatic finds inside the places that hold them are dropped.
- **Real sizes and types** (`Core/Buildings/SettlementPlanner`):
  - The art draws buildings ~2.6× too big, so sizes are divided by that and clamped.
  - Red roofs become houses (8–14 × 7–11 m). A third of the villages' houses use BadBuilding's wooden *podlasie*
    preset, and 60% of the farmsteads' houses. This is a look choice and easy to change.
  - Grey or dark roofs become barns (12–26 m), or sheds under 45 m².
  - Halls become farm cowsheds.
  - In the glasshouse place, grey roofs become greenhouses.
  - The positions are as drawn, so the gardens grow to real size around the houses.
  - Within 45 m of a road a building turns square to it, and BadBuilding gets the street, so it turns the front door
    to it.
  - Buildings are kept 2 m off roads (moved if they can be, up to 8 m or half their length) and 6 m off the rail.
  - They are not built in or within 3 m of water, nor where the ground falls more than 2.5 m across the footprint.
  - They don't overlap: hand-placed buildings win, then ids decide.
  - Each building's seed is the FNV hash of its id.
  - Result: 1,966 of 2,113 sites, namely 1,402 houses, 510 barns and sheds, 30 greenhouses, 12 cowsheds, 7 industrial
    halls, 4 brutalist blocks and 1 school.
- **BadBuilding is a git submodule** (`extern/BadBuilding`, pinned at `4f61a3b`). It is used as is, so improvements go
  upstream and the pin moves (D6). The world baker references `BadBuilding.Core`. The ground under each corner goes in
  as `Ground`, so BadBuilding builds the plinth and the terrain is not flattened.
- **Merged per 256 m cell, two levels** (`buildings.bin`, gzipped):
  - The detailed buildings: BadBuilding's LOD0, which is the same as its LOD1 today.
  - The bare masses (LOD2).
  - Each material's colour (sRGB) and roughness (metallic in the top bit) are packed into the vertex colour, so a
    cell is one draw per level. `building.gdshader` adds patchy tone and streaks down the walls.
  - The detailed buildings draw to 550 m and the masses beyond. The masses are also the collision, so the smoke
    test checks that a ray stops on a roof.
  - `buildings.json` indexes every building: id, place, position, size, style, levels, height.
  - Per-building Noor Interchange GLBs come later, with interiors (D7). This file is a render bake, not an
    interchange.
- **Winding**: BadBuilding writes glTF's counter-clockwise front faces and Godot wants clockwise, so the game swaps
  two corners per triangle. This applies to the collision faces too, which are one-sided.
- **The ground and plants make room**:
  - The tracer paints the detected roofs out of the ground colour, as it did with the roads. Otherwise grey ghosts
    of the art's oversized roofs lay around the real buildings.
  - No plant grows in a footprint; trees keep 4 m off the walls.
  - The land cover reads village gardens as orchard, which grows trees as thick as a forest, so within 60 m of a
    building an orchard counts as village.
- **Cost**: 2.16 M triangles near and 24 k far. The bake adds ~8 s and the load ~1.4 s. 118 fps in the central
  village (1,290 draws). The buildings file is 57 MB, git-ignored like the rest of the bake.
- **Still open**: no interiors and no doors that open; the buildings are at real human size (the D7 question); no decay
  yet; glasshouses use BadBuilding's farm greenhouse. Detection misses some roofs and finds a few non-roofs; fix
  those with guides.

## D20 — Settlement tuning: fewer false roofs, whole roofs, glasshouses by hand (11 Dec 2026)
Compared with the art, D19's buildings had four faults. Each is fixed as follows.
- **Autumn crowns came out as houses.** The orchards' orange trees passed the tile colour. Tiles are red-brown with
  green about equal to blue (g−b around 0.0–0.05). Crowns are orange-yellow, at 0.09 or more even at their 10th
  percentile. Red pixels need g−b < 0.085, and a red patch averaging over 0.07 is dropped.
- **Houses came out half-size and off-centre.** The art lights gabled roofs from one side, and only the bright slope
  matched. Each tiled patch now grows up to 3 px into the darker red-brown beside it.
- **Grey roofs.**
  - Grey now allows a little more colour (saturation up to 0.075). Tiles and grey roofs are found as separate
    patches, so they can't melt into the ground or each other.
  - Long thin patches are dropped as lanes, fences or shadows: longer than 3.5× their width for roofs, 6× for halls.
  - Grey roofs are houses too. Slate and sheet are common on houses, and only the main roads are traced, so the
    road can't decide. A mid-sized grey roof (40–160 m²) is a house by a road, otherwise 70% of the time in a village
    and 40% in a farmstead. The rest are barns; anything under 40 m² (30 for tiles) is a shed.
- **The glasshouse ranges are placed by hand.** The pale glass matched no roof colour. `guides.json` buildings take
  `rows: [count, spacing_m]`, and the four blocks make 66 greenhouses (150 m and 115 m long).
- **Placing a landmark no longer drops the automatic finds in its whole place.** That removed the ordinary houses
  sharing a place with the works or the glasshouses. Guides now list exclusion boxes (`no_auto_buildings_px`: the
  works yard, the two glass ranges), and the overlap check handles the rest.

Result: 1,471 buildings, namely 780 houses, 597 barns and sheds, 66 greenhouses, 16 cowsheds, 7 industrial halls,
4 brutalist blocks and 1 school. 107–116 fps in the village and at the glasshouses.

**Known limits:**
- The art draws houses 4–5× their real size and they are built real-sized, so plots look generous.
- Large irregular roofs and some dark ones are still missed; add them to `guides.json` where they matter.
- BadBuilding's greenhouse is opaque white film (good enough for tunnels); a glass type is still on the BadBuilding list.

## D21 — Houses and barns built 1.5× real size (Tom, 11 Dec 2026)
At real size (D19, D20) the villages read as empty: the art draws houses 4–5× too big and its plots are drawn to
match. Tom chose to scale them up.
- **Sizes.** `SettlementPlanner.Upscale` = 1.5 multiplies houses (now 12–21 × 10–16 m) and barns (18–39 × 10–18 m)
  after their clamps.
- **What is not scaled:**
  - Types are still decided on the real size.
  - Sheds stay real-size: scaled, they pass BadBuilding's 35 m² shed limit and turn into small barns.
  - Halls, greenhouses and hand-placed landmarks keep their sizes.
- **Bigger footprints need more room**:
  - Ground may fall 3.5 m across a footprint (was 2.5). Otherwise slope drops doubled.
  - Pushing a building off a road may go up to half its length (at least 8 m), in up to four steps.
- **Result:** 1,454 buildings (772 houses, 588 barns and sheds). 2.0 M triangles. 115 fps in the central village.
- **Not scaled for the characters.** Doors and storeys stay at human size (the D7 question): this only changes
  footprints.

## D22 — Water: Tom's River shader, one field per terrain tile (11 Dec 2026)
- **The shader is borrowed.** It comes from Tom's River project (`badsadcode/river`, `Game/Shaders/River.gdshader`,
  commit `719efe6`), as Riverborn uses it with one field in world coordinates. It brings:
  - flow-map ripples carried by the current, plus wind ripples on slow water;
  - refraction and absorption through the water to the bed;
  - screen-space reflections of banks and trees;
  - a foam lap line at the banks;
  - small vertex waves;
  - the underwater view.

  Its ripple and foam textures are generated in code (`ProceduralTextures`, borrowed unchanged as
  `WaterTextures.cs`). The water colour is River's default temperate, slightly turbid river.
- **One field per 1 km terrain tile** (`Game/src/World/WaterField.cs`), on the terrain's own 4 m grid.
  - The water meshes were already tile-local at 4 m, which is exactly how the shader samples its field: no
    segments, clips or rotation. Neighbouring tiles share their edge samples, so there is no seam.
  - `flow_tex` holds the current, the depth (water level − ground) and foam (none: the basin's rivers are slow).
  - `shape_tex` holds the water level, the signed shore distance, the ground and how calm the water is.
- **The current is baked** (`Core/Terrain/WaterFlow`, `water_flow.bin`, 1 MB gzipped):
  - A river flows along its traced course, downstream (the recipe lists points downstream).
  - Speed grows with width, from 0.35 to 0.9 m/s (the Wierna ~0.9, the brooks ~0.4). It is fastest mid-channel and
    falls to 15% at the banks over a smooth profile.
  - Lakes (inside their traced outlines) and ponds away from any river are still and fully calm.
  - The signed shore distance comes from distance fields of the wet and dry cells.
- **Two changes to the borrowed shader**, both marked in it:
  - `world_origin` is a plain uniform: Zone has no floating origin.
  - A sky term: water mirrors `sky_reflection` (the low sky's colour, set each frame from `AtmosphereController`)
    wherever the screen-space reflection finds nothing. Under SDFGI the engine's sky reflection on water comes out so
    dim that open water read as black.
- **Cost**: 122 fps looking down the Wierna (the village 118, as before).
- **Still open**:
  - The water colour is River's default, worth Tom's eye.
  - Nothing floats yet (the shader's `wave_time` is the clock a C# copy of the waves would share).
  - The 4 m grid is coarse for the brooks (8–12 m wide).
  - No rocks or whitewater, since the basin has no rapids.

## D23 — Brooks at 1 m; the water's look is a choice of presets (11 Dec 2026)
- **What was coarse.** On the 4 m terrain a 4–12 m brook was a channel two or three cells across, carved by a
  distance measured in whole cells. It stair-stepped, and the water just filled it. A finer water surface alone
  would not help: the ground had to be finer.
- **Not 2 m everywhere.** That would quadruple bake time, memory and terrain triangles everywhere, and a 4 m brook
  would still be only two cells across. Instead, the ground and water are refined only along the brooks.
- **One carve function** (`Core/Terrain/Brooks`):
  - A brook is a line of points every 2 m, each with its water level and half-width. Brooks are rivers narrower
    than 20 m; the Wierna is not one.
  - The ground is carved by the true distance to that line: a rounded bed, then a bank rising from the bed's edge.
    The bank eases up over 3 m, which removes the old profile's 0.5 m step at the waterline. At 1 m that step read
    as a little wall, and a steeper bank tripped the terrain shader's rock (over ~39°).
  - The generator now carves brooks last (after the Wierna and the lakes), sampling this function at 4 m. It saves
    the ground from before the brooks (bank tiles `b_x_z.r16`, 12 tiles) and the lines (`brooks.json`).
- **In the game** (`BrookDetail`):
  - Every 4 m quad with a corner on a brook's reshaped ground is split into 4×4 quads of 1 m. Their heights come
    from the same function on the bilinear bank, so the corners agree with the 4 m samples (to the 5 cm storage
    step). Edges shared with an unsplit quad follow its straight edge, so there are no cracks.
  - The brook's water is split the same way at the brook's own level (lakes and the Wierna keep theirs).
  - Collision: the split ground is a mesh collider, and the 4 m heightmap has holes (NaN) where every quad around
    a sample is split. The smoke test drops a ray on a brook: it lands on the fine bed, 1.02 m under the water.
- **The water field follows the lines too**: near a brook the shore distance and current come from its line, not
  from the 4 m wet mask.
- **The map art had to give way**:
  - The tracer paints a band along each brook out of the ground colour, like the roads.
  - Inside that band only the water keeps its class. The art's dark outline beside the painted brook had been
    classed as a one-pixel strip of marsh, whose mud blended into dark scallops on the banks.
- **Cost:** about 0.3 ms by the central village, within noise.
- **The water's look** is now `content/water/water.json`: named presets of the River shader's colour knobs
  (absorption, scatter, density, turbidity). `-- --water=<id>` tries one for a run. Four are offered side by side in
  `docs/shots/water_looks.png`: temperate (River's default, in use), tannin brown (Riverborn), clear green, Zone
  murk. **Tom chose D, Zone murk** (11 Dec 2026).
- Also new: `-- --noflora` shows the bare ground for looking at terrain and water.

## D24 — Ground textures at character scale, with variety (Tom, 11 Dec 2026)
Tom: "Textures are still way too big", and asked for hue variety.
- **Scale.** The characters are 1 m tall with eyes at 0.86 m (D7), so materials sized for people read twice as big.
  Every layer's repeat is roughly halved (`tools/groundgen/layers.json`): grass 2 → 1 m, forest floor and marsh
  4 → 1.6, soil 5 → 2, gravel, riverbed and ballast 3 → 1.2, asphalt and dirt track 4 → 2. Slope rock 6 → 3 m.
- **No visible repeat.** Small tiles show their grid, so each layer is sampled twice. The second sample is turned
  37°, shifted and 0.87× the size, and slow noise (about 3 tiles across) fades between the two. The normals are
  turned back into the ground's axes.
- **Variety.** Two scales of world-space noise (~45 m and ~11 m, plus ~23 m for saturation) turn the materials' hue by
  up to ±13° (YIQ rotation), saturation ±20% and brightness ±15%. This applies up close only; far away the map art
  already carries the basin's patchwork. The knobs are uniforms in `terrain.gdshader` (`hue_variety`,
  `sat_variety`, `value_variety`, `antitile`).
- **Cost:** none measurable (107 fps in the central village, as before).

## D25 — Solid tree trunks near the player (11 Dec 2026)
- **Measured from the models.** `tools/flora/pack_flora.py` cuts each specimen's LOD0 wood with a plane 0.8 m up and
  writes the trunk's centre (trunks lean: the oak's is 15 cm off its origin) and median radius into `flora.json`
  (`trunk_m`). It measures by cutting triangles, not by picking vertices, because a trunk that is one long cylinder
  has no vertices at 0.8 m (the Scots pine read as 0). The models' trunks are thick (beech and spruce 0.53 m, an old
  sessile oak 0.77 m); the colliders follow the models.
- **Only trees.** Shrubs and reeds you push through.
- **Around the player** (`VegetationView.FocusBody`): a cylinder (3 m tall) at every tree trunk within 40 m, turned
  and scaled with its plant. Rechecked every 3 m of movement; colliders are added and dropped as trees come and go
  (10 m of hysteresis), on one static body.
- **Tested in the gate:** `--treetest` puts the player 6 m from a lone tree near the start, walks at it for 5 s, and
  checks they moved, stopped at the bark (0.91 m from a 0.79 m trunk's centre) and didn't pass through.

## D26 — True first person: you are the chibi (Tom, 11 Dec 2026)
Tom chose the true body over floating arms or a hybrid.
- **The character model is the player's body** (`Game/src/Player/PlayerBody`): the first model in `content/characters`
  (made with BadCharacters), loaded at runtime with `GltfDocument`. It stands at the player's feet, turned 180°:
  BadCharacters models face +Z (the toes are at +Z, the right hand at −X).
- **Clips follow the movement** (an `AnimationTree`): idle, walk, run, sprint, backwards, strafes, crouch, crouch-walk,
  fall and swim cross-fade (0.2 s). The playback rate matches the feet to the ground speed, scaled with the height.
  When armed, a second layer filtered to the spine, arms and head blends in `RifleAim`.
- **The camera is in the head.** The chibi head is a big double-sided cube: from inside it you saw only its inside.
  The drawn body is single-sided, so from inside the head every face of it points away and vanishes, and a
  shadow-only copy with the original material keeps the whole shadow. The eye sits at the front of the head (0.13 m
  forward at 1 m), not its middle, so looking down clears the collar and shows your chest, boots and shadow.
- New switches: `--selfie` (a camera in front of the player, looking back), `--pitch=deg`, `--walk`.
- **Cost:** body and gun together ~0.9 ms (≈100 fps at the start, ~109 without). The shadow copy is ~0.3 ms of it;
  the gun casts no shadow (it barely shows under the eye, and its parts drawn into every cascade cost ~0.4 ms), and
  the muzzle-flash light is hidden between shots (an enabled light costs its range even at zero energy).

## D27 — Guns from BadGun, held by chibi hands (Tom, 11 Dec 2026)
- **Arsenals.** BadGun is a pinned submodule (`extern/BadGun`, `f36a707`). `tools/guns/make_guns.cmd` builds it and
  writes one faction arsenal per style Tom chose into `Game/assets/guns/<style>/`: `scrap` (BadGun's "survivor"),
  `vietnam`, `ww2`, and `modern` with wear 0.7. Each arsenal has a pistol, SMG, rifle, shotgun, sniper and LMG
  (24 guns, 8.6 MB), deterministic by seed, with a manifest of sockets, clips and optic.
- **The gun hangs off the eye** (`Game/src/Player/Weapon`), as in any first-person game, so the view stays steady
  while the body animates.
  - It is drawn at **0.6× BadGun's real size** (`Weapon.GunScale`): a real 1 m rifle on a 1 m chibi was the
    chibi's own height. A look knob.
  - At the hip the trigger hand sits low and right, within a chibi arm's 0.21 m reach. Aiming (right mouse) slides
    the gun's `SOCKET_ADS` to the eye.
- **The hands go onto the gun** (`ArmsIK`, Riverborn's two-bone solver). The right hand reaches the grip exactly.
  With chibi arms the left hand can't reach a long gun's support grip and stretches toward it.
- **Firing** (left mouse): a hitscan ray from the eye (8 pellets for a shotgun), recoil on a spring (the gun pushes
  back and tips up, the view climbs a little), the gun's own `Fire` clip, a muzzle flash light, a gunshot synthesized
  in code (no sound assets yet), and a mark where it hit. Fire rate and full-auto come per type. R plays the
  gun's `Reload` clip (no ammo yet). 1–6 pick the type, F7 the next arsenal.
- **Sights.**
  - Iron sights and red dots zoom 1.35×; you look through the real sight.
  - A magnifying optic (the manifest's magnification: 3×, 4×, 8×) hides the gun when fully aimed and shows a scope
    view instead (black ring, crosshair), at its magnification. The optic geometry closes the tube, so drawing
    through it would need a second render.
  - BadGun's glass comes opaque; it is drawn see-through.
- **Tested in the gate:** `--guntest` checks that the muzzle is ahead of and below the eye at the hip, the right hand
  is on the grip (0.000 m, measured on `skeleton_updated`, after the IK), and a shot at the ground hits.

## D28 — Houses you can walk into: rebuilt live, with BadBuilding's interiors (11 Dec 2026)
Tom: "Yes, build and push".
- **The interiors are BadBuilding's (its D45, pushed upstream as `f6c4754` and `6322202`)**, the house archetype added
  for Zone:
  - A hall from the front door to the back, rooms either side with doors onto it: living room and kitchen downstairs,
    bedrooms and a bathroom up a straight flight with an open well and a rail.
  - Furnished by NoorFengShui, with a threshold under the street door.
  - Zone's submodule is pinned at `6322202`.
- **The game rebuilds the house you approach.**
  - `Core/Buildings/BadBuildingBridge` holds the BadBuilding request builder and the mesh packing, moved from the
    baker so baker and game share them (Core now references `BadBuilding.Core`, which is engine-free).
  - `buildings.json` keeps each building's full plan (corners, ground, street, preset...), so the game makes the
    very building that was baked.
  - `HouseInteriors`: within 20 m of a house, the house and its interior are generated on a worker (~20 ms) and
    swapped in. Back out at 35 m.
- **Swapping.**
  - `buildings.bin` (version 2) tags every vertex with its building's slot in the cell (`UV2.x`). The building
    shader collapses the slot named by a per-instance uniform, so the baked copy disappears.
  - Collision is now one shape per building (the mass), so the live house's mass can be switched off.
  - The live exterior leaves out its window panes (the interior's glass is drawn see-through) and its front door
    leaf, so you see in and walk in.
  - Physics: the interior's boxes and ramps.
- **Light indoors.** The sky's ambient light doesn't reach in, and rooms were black.
  - An interior reflection probe fixed it but cost ~2.5 ms and 500 MB of video memory.
  - Instead the interior surfaces get a fill (`indoor_fill`, emission = albedo × the low sky's colour × 0.25, from
    the atmosphere every frame), so rooms dim with the day; the sun through the windows and SSAO do the rest.
  - Cost at a live house: ~91 fps (the start view ~97).
- **Tested in the gate:** `--housetest` finds the nearest two-storey house with an interior, puts the player 4 m
  outside its door, walks in (17 m, into the hall), and checks that a ray onto the middle of the flight lands on it
  (0.67 of a storey up).
- Also: `--shotframe=N` takes a shot later (with `--walk`, from inside).
- **Not yet:** barns, halls and other buildings stay shut; doors don't open or close (open leaves); no attics or
  cellars; the dev landmark labels show through walls.

## D29 — The Zone decays: BadBuilding's abandonment, set per place (11 Dec 2026)
Tom: "Yes, decay next".
- **The decay is BadBuilding's (its D46, pushed upstream as `17f1c63`; Zone's submodule is pinned there)**:
  - Panes broken (a dark void, shards in the corners) or boarded over; doors missing or boarded.
  - Roofs fallen in (ragged holes with a few rafters left), grime on every material.
  - Inside: grimier rooms, missing door leaves, looted furniture, rubble and loose boards on the floors, and an open
    ceiling with a heap of rubble under each roof hole.
  - It works by role, so every style decays.
- **How abandoned** (`SettlementPlanner.DecayOf`): each place has its own level, seeded by its id, from rough (0.35) to
  ruined (0.95); each building varies ±0.15 around it; outside any place 0.7. Across the basin 0.2–1.0, mean 0.61.
  It goes into the spec, the request and `buildings.json`, so the live houses (D28) decay exactly as baked.
- The live house leaves out the exterior's `void` quads as well as its panes, so you see into the rooms through the
  broken windows. Boards and shards stay.
- **Cost.** The bake has 3.39 M detailed triangles (was 2.0 M; roof holes are split finely only around the hole,
  after a first try split whole slopes and made 70 M) and ~13 s. No measurable change in frame time: 121 fps in
  the central village, 104 at the start. ~120 MB more video memory.
- The smoke test checks that the buildings are 0.3–0.9 abandoned on average.
- **Open (Tom's call):** how ruined the Zone should be. The 0.35–0.95 range per place is one knob in
  `SettlementPlanner.DecayOf`. Later, factions living somewhere (M4) should mend their places (low decay).

## D30 — Natural ground, textured buildings (11 Dec 2026)
Tom: the ground's specular was awful, and could the buildings be textured?

**Ground** (`terrain.gdshader`):
- The shine came from the layers' roughness maps, derived from colour photos: they ran smooth (0.5–0.7), and with the
  default specular a low sun turned every meadow into wet glare.
- Each layer now has its own specular and a least roughness (`LAYER_SPEC`, `LAYER_MIN_ROUGH`). Grass, leaf litter
  and fallow scatter light (specular 0.12–0.2, roughness ≥ 0.86–0.92). Marsh, riverbed and asphalt keep a little
  sheen. Far away 0.15; rock 0.4.
- **Height blending:** where land classes meet, the raised parts of one material (its lighter texels: pebbles, tufts,
  leaves) poke through the other, instead of the two smearing into a soft mix. The edges are ragged, as on real
  ground.
- **Cavity:** the texture's own dark crevices shade a little (AO, near only).
- **Distance:** past ~10 m the same material six times larger fades in, so the 1–2 m repeat doesn't line up into
  rows toward the horizon.
- This is real PBR: Godot's lighting was always physically based. What was wrong were the inputs. The pack has colour
  only; normals and roughness are still derived from it (D14). A pack with real normal, roughness and height maps
  would be the next step up.
- Cost: not measurable.

**Buildings** (`building.gdshader`, `BuildingTextures`):
- BadBuilding now says what each material is made of (its D47, `Surfaces`): plaster, brick, wood, roof tiles, fibre
  cement (eternit), metal, concrete, felt, floorboards, tiles, wallpaper, lino and stone. Styles tag their choices
  (plank cottages and Podlasie houses are wooden), roles give the rest, and untagged roofs go by colour (reddish clay,
  grey eternit, dark sheet metal). In Zone, flat roofs are felt.
- One texture per surface, chosen from Tom's Direct set (`tools/groundgen/building_layers.json`), built by the
  ground tool (`groundgen.py building_layers.json Game/assets/building`).
- The texture is **detail, not paint**: it modulates the building's own colour around the texture's average (its
  light and shade, plus 30 % of its colour), with its relief and roughness. BadBuilding's palettes still decide what a
  building looks like; the textures make them read as plaster, brick or boards.
- Mapping without UVs: each face is mapped on its own plane from its normal. Walls run along the wall with v up,
  slopes along the eave (tile rows run level), flat faces use world XZ. BadBuilding's faces are flat, so it doesn't
  swim.
- A vertex carries its layer + 1 in UV.x (0: none, e.g. glass and trims). The baked cells and the live houses share
  the textures.
- Cost: ~0.2 ms at the start view; video memory ~+3 MB (13 layers of 512 px).
- **Open (Tom's call):** which texture each surface uses (one line each in `building_layers.json`) and how strongly
  the texture's own colour shows (`surf_colour` 0.3, `surf_relief` 0.8).

## D31 — M4: the Zone is alive (BadFactions, Scavengers vs the Cordon) (11 Dec 2026)
Tom chose the two factions: **Scavengers** (free, living in the emptied villages, hunting artefacts) against **the
Cordon** (the military holding the works and the bridge, shooting the unlicensed). They start at war.

- **BadFactions** (git submodule `extern/BadFactions`, D6) runs the basin. Two additions went upstream, both off unless
  used, so its golden runs are unchanged:
  - **Patrols:** every `patrolEveryHours` a settlement may send a few fighters on a loop to a place within
    `patrolRangeHours` and home. Caravans and raids are planned once a day and are rare; patrols are what makes the
    factions visible on the land.
  - **Held groups** (`Groups.Hold`): while the game draws a squad as people, the simulation leaves it where the game
    puts it.
- **The Zone pack** (`content/factions/zone.pack.json`):
  - Resources: food, water, medicine, ammunition, artefacts; coupons are the currency.
  - Traits: Cordon discipline, free scavengers, communal.
  - Kinds: scavenger camp, Cordon base and checkpoint, each fed by its own work.
  - Zone events: sitting out a surge, a new artefact, a supply lorry, a fouled well, a smuggler, deserters.
- **Who lives where** (`content/factions/wierna.factions.json`; working, easy to change):
  - The Cordon's base is the Works and the hill compound; its checkpoints are the Southwestern bridge and the compound
    road.
  - Scavenger camps are Wierna (the central village), the Glasshouses and three smaller villages.
  - The other 23 settlements are empty places the squads pass through. Unnamed places take names from the pack.
  - The setup also says which character models each faction is drawn with. Placeholders for now: survivors for the
    Scavengers, stalkers for the Cordon.
- **Ways** (`Core/Factions/Routes.cs`, baked into `routes.json`):
  - BadFactions knows only places and hours; the game finds the ways. A* on a 32 m grid: water is closed except where a
    road crosses it (the bridges), roads are easy, forest and slopes harder, cliffs closed.
  - Each place links to its four nearest; then the pieces are joined until everything is reachable.
  - Road cells count wide (24 m) so a bridge is an unbroken chain, and the way is then snapped back onto the road so
    squads cross on the deck, not beside it.
  - 31 places, 78 ways, all connected. Edge hours are walking time at 4.5 km/h, slower in forest and on slopes.
- **Far and near** (`Game/src/World/FactionWorld.cs`):
  - The simulation advances hour by hour on the game's clock. Far away a squad is a point on its way (`Squads.Where`),
    carried on by the fraction of the hour.
  - Within 380 m it becomes its people (one to six chibis in a loose column, Walk/Idle clips, feet matched to 1.5 m/s)
    and the simulation holds it; past 560 m it is handed back (DeadRecon's hysteresis). At the end of its path it is
    released, so the simulation brings it home.
  - A label over the leader names the faction and what the squad is doing (a dev aid, like the place labels).
- **The clock was 60× too fast:** `AtmosphereController` advanced 30 game *minutes* per real *second*, so a day lasted
  48 seconds, though its own comment said 48 minutes. Now it is 30 game minutes per real minute, as documented. So
  far-off squads move 30× faster than walking (like the sun); squads near you walk at walking pace.
- Tests:
  - Core: a way crosses a river on its bridge, unreachable places stay apart, the basin starts with both factions
    patrolling and at war, the same world every time, positions along a way.
  - Smoke: two factions, the camps, squads out, every place reachable.
  - `--squadtest`: stand beside a squad; it comes into view as people, walks ≥ 8 m in 10 s on the ground, held by the
    simulation. With `--shot=` it photographs the column.
- Cost: the simulation is ~0.1 s to start (three warm-up days) and negligible per frame. The four character models
  load on workers at start, ~230 MB of video memory, the main cost: smaller character textures (BadCharacters) would
  cut it.
- **Not yet:**
  - Squads don't fight each other or the player, and they carry no guns (BadGun in their hands is next).
  - Raids that reach a place near you are left to the dice after 3 h: the game doesn't play them out yet.
  - Camps aren't populated with residents (BadFactions' `LocalArea`).
  - Cross-country ways ignore trees and buildings near the player.
  - The Cordon's activity should lower the decay of the places it holds (D29).
- **Open (Tom's call):** faction names and colours, which villages each holds, the models each is drawn with, and how
  often they patrol (`rules` in the setup).

## D9 — The atmosphere is built fresh
The earlier projects' lighting and atmosphere code was deliberately not studied (Tom wants to see a fresh take).
Their streaming, vegetation and simulation lessons are used freely.
