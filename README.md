# Zone

*Working title.* An open-world first-person game in a fictional anomalous zone, the **Wierna Basin**: factions, a
living world, anomalies that break the rules, and light and weather doing the heavy lifting. From **Bad Ideas Works**.

- Plan: [docs/TECH_PLAN.md](docs/TECH_PLAN.md) · decisions: [docs/DECISIONS.md](docs/DECISIONS.md) ·
  borrowed code: [docs/PROVENANCE.md](docs/PROVENANCE.md)
- Design master: [design/wierna-basin-v2/](design/wierna-basin-v2/) (Tom's map pack)

## Running it

Needs the **.NET 10 SDK** and **Godot 4.8 .NET** at `F:\Godot4.8\`.

BadBuilding is a git submodule: clone with `--recursive`, or run `git submodule update --init` once.

```powershell
tools\RUN_TESTS.cmd    # Core tests, game build, headless smoke: must pass before a push
tools\RUN_GAME.cmd     # run the game (bakes the world first if it is missing)
```

The world pipeline: `python -I tools/tracer/trace.py` (map art → recipe, see [tools/tracer](tools/tracer/README.md)),
then `dotnet run -c Release --project tools/WorldBaker` (recipe → terrain, buildings, plants → `Game/world/wierna`,
git-ignored).

**BadWORLD:** open `zone.badworld-game.json` in BadWORLD (*Open game…*, then *Refresh* to export). Sculpt the terrain,
move or add landmarks, leave notes; *Save* writes `Game/badworld/` and the game applies it at load (D12).
`-- --badworldtest` reports what was applied.

Or open `Game/project.godot` in Godot 4.8, press Build, then Run.

In the game: **WASD** walk, **Shift** sprint, **Ctrl** crouch, **Space** jump, mouse to look (**Esc** frees the mouse,
click to take it back), **F8** fly camera (hold right mouse to look, WASD/QE, Shift faster).
**Left mouse** fires, **right mouse** aims, **1–6** pistol / SMG / rifle / shotgun / sniper / LMG, **F7** the next arsenal,
**R** reload. `-- --gun=scrap/smg` starts with that gun; `-- --selfie` looks at yourself.
**[** / **]** an hour back or forward, **P** pause the clock, **F5** next weather. **F6** starts a surge. `-- --time=17 --weather=storm` to
start at a moment; `-- --perf` measures frame time. You start south of the
southwestern bridge; `-- --start=x,z,heading` starts elsewhere. `-- --water=<id>` tries a water look from `content/water/water.json`;
`-- --noflora` shows the bare ground.
The factions (D31) live on their own: squads within ~400 m of you walk as people; `-- --squadtest` checks one
(`--shot=<png>` photographs it).

Layout: `Core/` pure C# (world frame, recipe, rules), `Game/` the Godot project, `Tests/` headless tests,
`tools/` scripts, `design/` design masters, `docs/` plan and decisions.

*Where bad ideas receive suspiciously serious engineering.*
