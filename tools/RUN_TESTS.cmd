@echo off
rem Everything that must pass before a push: Core tests, game build, asset import, headless smoke.
setlocal
set GODOT=F:\Godot4.8\Godot_v4.8-stable_mono_win64_console.exe
cd /d "%~dp0.."

rem BadBuilding (D19) is a submodule: fetch it on a fresh clone.
if not exist extern\BadBuilding\src\BadBuilding.Core git submodule update --init || goto :fail
if not exist extern\BadFactions\engine\BadFactions.Core git submodule update --init || goto :fail

echo == Core tests
dotnet test Tests\Zone.Core.Tests -c Release --nologo -v q || goto :fail

echo == Game build
dotnet build Game\Zone.csproj --nologo -v q || goto :fail

echo == Bake world
dotnet run -c Release --project tools\WorldBaker || goto :fail

echo == Import
"%GODOT%" --headless --path Game --import || goto :fail

echo == Smoke
"%GODOT%" --headless --path Game -- --smoke || goto :fail

echo == Walk (autopilot over the bridge, physics faster than real time)
"%GODOT%" --headless --fixed-fps 60 --path Game -- --walktest || goto :fail

echo == Trees (walk into a trunk: it must stop you at the bark)
"%GODOT%" --headless --fixed-fps 60 --path Game -- --treetest || goto :fail

echo == Gun (the rifle at the hip, the hand on its grip, a shot that hits)
"%GODOT%" --headless --fixed-fps 60 --path Game -- --guntest || goto :fail

echo == House (walk through a two-storey house's front door; its stairs are solid)
"%GODOT%" --headless --fixed-fps 60 --path Game -- --housetest || goto :fail
"%GODOT%" --headless --fixed-fps 60 --path Game -- --squadtest || goto :fail

echo == ALL PASSED
exit /b 0

:fail
echo == FAILED
exit /b 1
