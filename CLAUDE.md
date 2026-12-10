# Working on Zone

Standing rules for any Claude session in this repository.

* Read `docs/TECH_PLAN.md` first; log every decision with its reason in `docs/DECISIONS.md` (next D number).
* Godot 4.8 .NET is not on PATH: `F:\Godot4.8\Godot_v4.8-stable_mono_win64_console.exe`. .NET 10 SDK.
* `tools\RUN_TESTS.cmd` must pass before every push: Core tests, game build, headless smoke.
* Check in the real game before saying something works. Shaders: check they compile (look for `SHADER ERROR` in the
  log); no `return` in `fragment()`.
* Code borrowed from other studio projects gets a row in `docs/PROVENANCE.md`. Improvements to studio tools
  (BadBuilding, BadFactions, BadCharacters, BadGun, BadWORLD) go into those repos, not forks here (D6).
* Coordinates: `Core/World/MapFrame.cs` converts between map art and the world; nothing converts by hand (D4).
* Pause and ask Tom before significant artistic decisions (looks, palettes, styles); technical fixes need no pause.
* Never rewrite pushed history; undo with a new commit.
