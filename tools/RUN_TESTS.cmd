@echo off
rem Everything that must pass before a push: Core tests, game build, asset import, headless smoke.
setlocal
set GODOT=F:\Godot4.8\Godot_v4.8-stable_mono_win64_console.exe
cd /d "%~dp0.."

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

echo == ALL PASSED
exit /b 0

:fail
echo == FAILED
exit /b 1
