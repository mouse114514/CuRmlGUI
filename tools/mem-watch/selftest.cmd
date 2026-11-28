@echo off
setlocal EnableExtensions
chcp 65001 >nul
rem =====================================================================
rem  Toolchain self-test (no game, no Steam required).
rem
rem  Checks:
rem    1) sampler CuMemProbe compiles
rem    2) CSV column contract: sampler header <-> row format <-> analyzer HEADER
rem    3) analyzer verdicts: healthy->0 / watch->1 / leak->2 / header drift->3
rem
rem  This validates the tool itself; the real capture is run_mem_check.cmd.
rem  Exit code 0 = all good, otherwise do NOT use this tool as a release gate.
rem
rem  NOTE: this file MUST stay ASCII-only (see run_mem_check.cmd for why).
rem =====================================================================

set "ROOT=%~dp0..\.."
set "PROBE=%ROOT%\samples\CuMemProbe\CuMemProbe.csproj"
set "CONTRACT=%ROOT%\tools\mem-watch\CsvContractTest\CsvContractTest.csproj"
set "PY="
for %%i in (python python3 py) do if not defined PY (where %%i >nul 2>&1 && set "PY=%%i")

echo ============================================================
echo  CuMemProbe toolchain self-test
echo  python   : %PY%
echo ============================================================
echo.

if not defined PY (
    echo !! python not found; cannot self-test the analyzer.
    exit /b 3
)

echo [1/3] building sampler CuMemProbe...
dotnet build "%PROBE%" -c Debug --nologo -v q >nul 2>&1
if errorlevel 1 (
    echo !! CuMemProbe build failed:
    dotnet build "%PROBE%" -c Debug --nologo -v q
    goto :fail
)
echo        OK

echo [2/3] CSV column contract check...
dotnet build "%CONTRACT%" -c Debug --nologo -v q >nul 2>&1
if errorlevel 1 (
    echo !! CsvContractTest build failed:
    dotnet build "%CONTRACT%" -c Debug --nologo -v q
    goto :fail
)
set "CT=%ROOT%\tools\mem-watch\CsvContractTest\bin\Debug\CsvContractTest\CsvContractTest.exe"
if not exist "%CT%" (
    for /f "delims=" %%f in ('dir /s /b "%ROOT%\tools\mem-watch\CsvContractTest\bin\CsvContractTest.exe" 2^>nul') do set "CT=%%f"
)
if not exist "%CT%" (
    echo !! CsvContractTest.exe not found
    goto :fail
)
"%CT%"
if errorlevel 1 goto :fail

echo [3/3] analyzer verdict self-test (synthetic data)...
%PY% "%~dp0make_fixture.py" "%~dp0fixtures"
if errorlevel 1 goto :fail

echo.
echo ============================================================
echo  toolchain self-test PASSED.
echo  next: run_mem_check.cmd to capture from the real game.
echo ============================================================
exit /b 0

:fail
echo.
echo !! self-test FAILED; fix the toolchain before using it as a gate.
exit /b 1