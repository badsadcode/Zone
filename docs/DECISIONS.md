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
Open until Tom decides.

## D8 — Texture streaming on from the start
`rendering/textures/streaming/enabled=true`. Reason: retrofitting VRAM budgets late is painful. How imported
textures opt in (whether they become `StreamedTexture2D` on import or need an import option) is verified in M1;
until then the setting is harmless.

## D9 — The atmosphere is built fresh
The earlier projects' lighting and atmosphere code was deliberately not studied (Tom wants to see a fresh take).
Their streaming, vegetation and simulation lessons are used freely.
