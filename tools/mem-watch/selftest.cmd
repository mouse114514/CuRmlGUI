@echo off
setlocal EnableExtensions
chcp 65001 >nul
rem =====================================================================
rem  工具链自检（不需要游戏，不需要 Steam）
rem
rem  检查三件事：
rem    1) 采集器 CuMemProbe 能编译
rem    2) CSV 列契约：采集器表头 <-> 行格式 <-> analyze_mem.py HEADER
rem    3) 分析器判定：健康->0 / 观察->1 / 泄漏->2 / 表头漂移->3
rem
rem  这是发布前的「工具能不能用」检查；真正的内存采集见 run_mem_check.cmd。
rem  退出码 0 = 全部通过，否则不要用这套工具做发布判定。
rem =====================================================================

set "ROOT=%~dp0..\.."
set "PROBE=%ROOT%\samples\CuMemProbe\CuMemProbe.csproj"
set "CONTRACT=%ROOT%\tools\mem-watch\CsvContractTest\CsvContractTest.csproj"
set "PY="
for %%i in (python python3 py) do if not defined PY (where %%i >nul 2>&1 && set "PY=%%i")

echo ============================================================
echo  CuMemProbe 工具链自检
echo  Python   : %PY%
echo ============================================================
echo.

if not defined PY (
    echo !! 找不到 python，无法运行分析器自检。
    exit /b 3
)

echo [1/3] 编译采集器 CuMemProbe...
dotnet build "%PROBE%" -c Debug --nologo -v q >nul 2>&1
if errorlevel 1 (
    echo !! CuMemProbe 编译失败：
    dotnet build "%PROBE%" -c Debug --nologo -v q
    goto :fail
)
echo        OK

echo [2/3] CSV 列契约校验...
dotnet build "%CONTRACT%" -c Debug --nologo -v q >nul 2>&1
if errorlevel 1 (
    echo !! CsvContractTest 编译失败：
    dotnet build "%CONTRACT%" -c Debug --nologo -v q
    goto :fail
)
set "CT=%ROOT%\tools\mem-watch\CsvContractTest\bin\Debug\CsvContractTest\CsvContractTest.exe"
if not exist "%CT%" (
    for /f "delims=" %%f in ('dir /s /b "%ROOT%\tools\mem-watch\CsvContractTest\bin\CsvContractTest.exe" 2^>nul') do set "CT=%%f"
)
if not exist "%CT%" (
    echo !! 找不到 CsvContractTest.exe
    goto :fail
)
"%CT%"
if errorlevel 1 goto :fail

echo [3/3] 分析器判定自检（合成数据）...
%PY% "%~dp0make_fixture.py" "%~dp0fixtures"
if errorlevel 1 goto :fail

echo.
echo ============================================================
echo  工具链自检全部通过：采集器可编译、列契约一致、判定可复现。
echo  下一步：run_mem_check.cmd 起游戏做真实采集。
echo ============================================================
exit /b 0

:fail
echo.
echo !! 自检未通过，先修工具链再做发布判定。
exit /b 1