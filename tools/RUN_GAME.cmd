@echo off
rem Builds and runs Zone. Extra arguments go to the game (after --).
setlocal
cd /d "%~dp0.."
dotnet build Game\Zone.csproj --nologo -v q || exit /b 1
start "" "F:\Godot4.8\Godot_v4.8-stable_mono_win64.exe" --path Game -- %*
