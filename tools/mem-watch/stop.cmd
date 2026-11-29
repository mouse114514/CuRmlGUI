@echo off
setlocal EnableExtensions
chcp 65001 >nul
rem =====================================================================
rem  Phase 2 of the fully manual capture: disarm and analyze.
rem
rem  Again this touches no game process - you close the game yourself,
rem  or leave it running; either way the sampler stops as soon as the
rem  arm file is gone.
rem
rem  It analyzes the newest memwatch-*.csv in the plugin directory, so
rem  a still-running game does not matter (the writer is closed on the
rem  last frame after disarming).
rem
rem  Same batch rules as run_mem_check.cmd.
rem =====================================================================

set "GAME=%MEMWATCH_GAME%"
if "%GAME%"=="" set "GAME=C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown"
set "PLUGIN=%GAME%\BepInEx\plugins\CuMemProbe"
set "ARM=%PLUGIN%\memwatch.armed"

if not exist "%ARM%" goto :not_armed
echo [1/3] disarming sampler...
del "%ARM%"
goto :disarmed
:not_armed
echo !! memwatch.armed not found - nothing is armed right now.
echo    arming file: %ARM%
echo    still analyzing the newest capture anyway.
:disarmed

rem let the sampler flush its last frame before we read the file
ping 127.0.0.1 -n 4 >nul

echo [2/3] finding newest capture in %PLUGIN%
rem force UTF-8 from python regardless of the console code page
set "PYTHONIOENCODING=utf-8"
set "MEMWATCH_DIR=%PLUGIN%"
echo [3/3] analyzing...
echo.
python "%~dp0analyze_mem.py"
set "RC=%ERRORLEVEL%"
set "MEMWATCH_DIR="
goto :verdict

:verdict
echo.
echo ============================================================
if "%RC%"=="0" goto :v_ok
if "%RC%"=="1" goto :v_watch
if "%RC%"=="2" goto :v_leak
echo  verdict: analysis failed, RC=%RC%
goto :v_end
:v_ok
echo  verdict: HEALTHY - release is fine
goto :v_end
:v_watch
echo  verdict: WATCH - re-capture with a longer window
goto :v_end
:v_leak
echo  verdict: LEAK DETECTED - do not release
goto :v_end
:v_end
echo  report and raw CSV are in: %PLUGIN%
echo ============================================================
exit /b %RC%