@echo off
setlocal EnableExtensions
chcp 65001 >nul
rem =====================================================================
rem  Phase 1 of the fully manual capture: arm the sampler only.
rem
rem  This touches NOTHING else. No game process is started, killed or
rem  restarted. The sampler becomes active about a second later (it polls
rem  for this file every 60 frames) and starts a fresh CSV.
rem
rem  Then: get the game into the state you actually want to audit - scene
rem  entered, glass panels open - and run stop.cmd whenever you are done.
rem
rem  Same batch rules as run_mem_check.cmd: ASCII-only, no "%VAR%\",
rem  no parens in echo text, label guards instead of blocks.
rem =====================================================================

set "GAME=%MEMWATCH_GAME%"
if "%GAME%"=="" set "GAME=C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown"
set "ROOT=%~dp0..\.."
set "PLUGIN=%GAME%\BepInEx\plugins\CuMemProbe"
set "ARM=%PLUGIN%\memwatch.armed"
set "PROBE_DLL=%PLUGIN%\CuMemProbe.dll"
set "PROBE_CS=%ROOT%\samples\CuMemProbe\bin\Debug\CuMemProbe.dll"

if exist "%PROBE_DLL%" goto :have_dll
echo !! sampler dll not found:
echo    %PROBE_DLL%
echo    build : dotnet build "%ROOT%\samples\CuMemProbe\CuMemProbe.csproj" -c Debug
echo    deploy: copy /y "%PROBE_CS%" "%PLUGIN%"
goto :fail
:have_dll

if not exist "%PLUGIN%" goto :mkdir
goto :made_dir
:mkdir
mkdir "%PLUGIN%"
:made_dir

echo armed > "%ARM%"

echo ============================================================
echo  sampler armed
echo  arm file : %ARM%
echo.
echo  Next, get the game into the state you want to audit:
echo    scene entered, glass panels open, whatever you are reviewing.
echo  Do NOT restart the game for this - the boot/loading state is not
echo  the state being audited.
echo.
echo  When you are done, run stop.cmd from here.
echo ============================================================
exit /b 0

:fail
exit /b 3