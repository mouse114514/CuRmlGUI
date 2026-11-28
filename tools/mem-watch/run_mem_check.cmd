@echo off
setlocal EnableExtensions
chcp 65001 >nul
rem =====================================================================
rem  Runtime memory / performance health check (pre-release gate).
rem
rem  Flow: kill game -> arm sampler -> start game -> wait N s (operate the UI)
rem        -> kill game -> disarm -> analyze the newest CSV.
rem
rem  NOTE: this file MUST stay ASCII-only. cmd.exe decodes batch files with
rem  the console code page (GBK on zh-CN), so any non-ASCII byte here can
rem  swallow/split lines and produce errors like "'_check.cmd' is not
rem  recognized". Chinese output is produced by analyze_mem.py instead.
rem
rem  Usage:
rem      run_mem_check.cmd                default wait 240 s
rem      run_mem_check.cmd 300            wait 300 s
rem      MEMWATCH_GAME=D:\... run_mem_check.cmd
rem
rem  Ctrl+C leaves the arm file behind; delete plugins\CuMemProbe\memwatch.armed
rem  to fully disarm.
rem =====================================================================

set "ROOT=%~dp0..\.."
set "GAME=%MEMWATCH_GAME%"
if "%GAME%"=="" set "GAME=C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown"
set "PLUGIN=%GAME%\BepInEx\plugins\CuMemProbe"
set "ARM=%PLUGIN%\memwatch.armed"
set "WAIT=%1"
if "%WAIT%"=="" set "WAIT=%MEMWATCH_WAIT%"
if "%WAIT%"=="" set "WAIT=240"

echo ============================================================
echo  CuMemProbe runtime health check
echo  game   : %GAME%
echo  probe  : %PLUGIN%
echo  window : %WAIT% s
echo ============================================================
echo.

rem ---- 0) probe dll must be deployed ----
if not exist "%PLUGIN%\CuMemProbe.dll" (
    echo !! %PLUGIN%\CuMemProbe.dll not found
    echo    build: dotnet build "%ROOT%\samples\CuMemProbe\CuMemProbe.csproj" -c Debug
    echo    deploy: copy /y "%ROOT%\samples\CuMemProbe\bin\Debug\CuMemProbe.dll" "%PLUGIN%\"
    goto :fail
)

rem ---- 1) kill leftover game process ----
echo [1/6] killing leftover game process...
taskkill /f /im CasualtiesUnknown.exe >nul 2>&1
ping 127.0.0.1 -n 3 >nul

rem ---- 2) arm the sampler ----
echo [2/6] arming sampler...
if not exist "%PLUGIN%" mkdir "%PLUGIN%"
echo armed > "%ARM%"

rem ---- 3) start the game ----
echo [3/6] starting game: %GAME%\CasualtiesUnknown.exe
if not exist "%GAME%\CasualtiesUnknown.exe" goto :cleanup_fail
start "" /d "%GAME%" "%GAME%\CasualtiesUnknown.exe"
ping 127.0.0.1 -n 15 >nul
echo        game started; operate the UI now (open the glass panel, switch material, move the camera).

rem ---- 4) observation window ----
echo [4/6] observing %WAIT% s...
set /a n=0
:loop
if %n% geq %WAIT% goto :done
ping 127.0.0.1 -n 2 >nul
set /a n+=1
goto :loop
:done
echo        observation done.

rem ---- 5) kill game + disarm ----
echo [5/6] stopping game and disarming...
taskkill /f /im CasualtiesUnknown.exe >nul 2>&1
if exist "%ARM%" del "%ARM%"

rem ---- 6) analyze the newest capture ----
echo [6/6] analyzing newest capture...
echo.
set "MEMWATCH_DIR=%PLUGIN%"
python "%~dp0analyze_mem.py"
set "RC=%ERRORLEVEL%"
set "MEMWATCH_DIR="

echo.
echo ============================================================
if "%RC%"=="0" (
    echo  verdict: HEALTHY - release is fine
) else if "%RC%"=="1" (
    echo  verdict: WATCH - re-capture with a longer window
) else if "%RC%"=="2" (
    echo  verdict: LEAK DETECTED - do not release
) else (
    echo  verdict: analysis failed (RC=%RC%)
)
echo  report and raw CSV are in: %PLUGIN%
echo ============================================================
exit /b %RC%

:cleanup_fail
echo !! game executable not found, aborting.
if exist "%ARM%" del "%ARM%"
exit /b 3

:fail
if exist "%ARM%" del "%ARM%"
exit /b 3