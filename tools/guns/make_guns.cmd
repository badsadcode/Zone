@echo off
rem The Zone's guns (D27): one BadGun arsenal per style Tom chose (scrap = "survivor", vietnam, modern worn, ww2),
rem written to Game/assets/guns/<style>/. BadGun is the submodule extern/BadGun (pinned). Deterministic: same seed,
rem same bytes. Run from anywhere: tools\guns\make_guns.cmd
setlocal
cd /d "%~dp0..\.."
if not exist extern\BadGun\dist\cli.js (
  pushd extern\BadGun && call npm ci --no-audit --no-fund && call npm run build && popd || exit /b 1
)
for %%S in (scrap vietnam ww2) do (
  if exist Game\assets\guns\%%S rmdir /s /q Game\assets\guns\%%S
  node extern\BadGun\dist\cli.js --faction --style %%S --seed 1 --out Game\assets\guns\%%S || exit /b 1
)
if exist Game\assets\guns\modern rmdir /s /q Game\assets\guns\modern
node extern\BadGun\dist\cli.js --faction --style modern --seed 1 --param wear=0.7 --out Game\assets\guns\modern || exit /b 1
rem Only the separate guns (no combined arsenal file), and no bows: the Zone shoots.
for /r Game\assets\guns %%F in (*_arsenal.glb *_arsenal.json *-bow.* *-crossbow.*) do del "%%F"
echo guns written to Game\assets\guns
