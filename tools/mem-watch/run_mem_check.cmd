@echo off
setlocal EnableExtensions
chcp 65001 >nul
rem =====================================================================
rem  Runtime memory / performance capture (pre-release gate).
rem
rem  This script does NOT start or kill the game. It only arms the sampler,
rem  waits, disarms and analyzes. Why: the game has to be in the state you
rem  actually want to audit - scene entered, glass panels open - not in its
rem  fresh-boot/loading state. A forced restart would spend the first part of
rem  the window on scene loading and texture streaming, which is itself the
rem  biggest memory spike and would poison the whole trend line.
rem
rem  Flow:
rem    1) arm the sampler                 3) wait N s
rem    2) you get into the scene + press Enter   4) disarm + analyze
rem
rem  Usage:
rem      run_mem_check.cmd                wait 240 s
rem      run_mem_check.cmd 600            wait 600 s
rem      MEMWATCH_GAME=D:\... run_mem_check.cmd
rem
rem  Need fully manual control? Use arm.cmd + stop.cmd instead.
rem
rem  Batch pitfalls must never regress (all seen in the wild):
rem    * ASCII-only - cmd.exe decodes batch files with the console code page
rem      (GBK on zh-CN); non-ASCII bytes can swallow/split lines.
rem    * never "%VAR%\" - the backslash escapes the quote and an expanded
rem      "C:\Program Files (x86)\..." path splits at the first space.
rem    * never put ( or ) inside echo text living in a block.
rem    * prefer label guards over parenthesized blocks when paths are involved.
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
set "PROBE_DLL=%PLUGIN%\CuMemProbe.dll"
set "PROBE_CS=%ROOT%\samples\CuMemProbe\bin\Debug\CuMemProbe.dll"

echo ============================================================
echo  CuMemProbe runtime health check
echo  game   : %GAME%
echo  probe  : %PLUGIN%
echo  window : %WAIT% s after you press Enter
echo ============================================================
echo.

rem ---- 0) probe dll must be deployed (label guard, no block) ----
if exist "%PROBE_DLL%" goto :probe_ok
echo !! sampler dll not found:
echo    %PROBE_DLL%
echo    build : dotnet build "%ROOT%\samples\CuMemProbe\CuMemProbe.csproj" -c Debug
echo    deploy: copy /y "%PROBE_CS%" "%PLUGIN%"
goto :fail
:probe_ok

echo [1/4] arming sampler...
if not exist "%PLUGIN%" mkdir "%PLUGIN%"
echo armed > "%ARM%"

echo [2/4] sampler armed. Now get the game into the state you want to audit:
echo        scene entered, glass panels open, whatever you are reviewing.
echo.
set "READY="
set /p "READY=        press Enter to start the %WAIT% s window: "
echo        window running...

echo [3/4] observing %WAIT% s...
set /a n=0
:loop
if %n% geq %WAIT% goto :done
ping 127.0.0.1 -n 2 >nul
set /a n+=1
goto :loop
:done
echo        observation done.

echo [4/4] disarming and analyzing...
if exist "%ARM%" del "%ARM%"
ping 127.0.0.1 -n 3 >nul
rem force UTF-8 from python regardless of the console code page, so the
rem Chinese report survives the chcp setting
set "PYTHONIOENCODING=utf-8"
set "MEMWATCH_DIR=%PLUGIN%"
python "%~dp0analyze_mem.py"
set "RC=%ERRORLEVEL%"
set "MEMWATCH_DIR="
goto :verdict

:fail
if exist "%ARM%" del "%ARM%"
exit /b 3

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