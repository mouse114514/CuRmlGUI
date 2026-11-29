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
rem    4) batch-file lint: the .cmd drivers stay ASCII-only and free of the
rem       quoting sequences that broke them twice (needs node; skipped if absent)
rem
rem  This validates the tool itself; the real capture is run_mem_check.cmd.
rem  Exit code 0 = all good, otherwise do NOT use this tool as a release gate.
rem
rem  Batch pitfalls must never regress (see run_mem_check.cmd header):
rem  ASCII-only; no "%VAR%\" sequences; no parens inside echo text;
rem  label guards instead of parenthesized blocks when paths are involved.
rem =====================================================================

set "ROOT=%~dp0..\.."
set "PROBE=%ROOT%\samples\CuMemProbe\CuMemProbe.csproj"
set "CONTRACT=%ROOT%\tools\mem-watch\CsvContractTest\CsvContractTest.csproj"
set "PY="
for %%i in (python python3 py) do if not defined PY (where %%i >nul 2>&1 && set "PY=%%i")
set "NODE="
for %%i in (node nodejs) do if not defined NODE (where %%i >nul 2>&1 && set "NODE=%%i")

echo ============================================================
echo  CuMemProbe toolchain self-test
echo  python   : %PY%
echo  node     : %NODE%
echo ============================================================
echo.

if defined PY goto :have_py
echo !! python not found; cannot self-test the analyzer.
exit /b 3

:have_py

echo [1/4] building sampler CuMemProbe...
dotnet build "%PROBE%" -c Debug --nologo -v q >nul 2>&1
if not errorlevel 1 goto :probe_built
echo !! CuMemProbe build failed:
dotnet build "%PROBE%" -c Debug --nologo -v q
goto :fail
:probe_built
echo        OK

echo [2/4] CSV column contract check...
dotnet build "%CONTRACT%" -c Debug --nologo -v q >nul 2>&1
if not errorlevel 1 goto :contract_built
echo !! CsvContractTest build failed:
dotnet build "%CONTRACT%" -c Debug --nologo -v q
goto :fail
:contract_built
set "CT="
for /f "delims=" %%f in ('dir /s /b "%ROOT%\tools\mem-watch\CsvContractTest\bin\CsvContractTest.exe" 2^>nul') do set "CT=%%f"
if defined CT goto :have_contract
echo !! CsvContractTest.exe not found
goto :fail
:have_contract
"%CT%"
if not errorlevel 1 goto :contract_ok
goto :fail
:contract_ok

echo [3/4] analyzer verdict self-test on synthetic data...
set "PYTHONIOENCODING=utf-8"
%PY% "%~dp0make_fixture.py" "%~dp0fixtures"
if not errorlevel 1 goto :fixture_ok
goto :fail
:fixture_ok

echo [4/4] batch-file lint...
if not defined NODE goto :no_node
%NODE% "%~dp0lint_cmds.js"
if not errorlevel 1 goto :lint_ok
goto :fail
:lint_ok
goto :have_node
:no_node
echo        skipped - node not found
:have_node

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