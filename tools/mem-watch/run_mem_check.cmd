@echo off
setlocal EnableExtensions
chcp 65001 >nul
rem =====================================================================
rem  发布前运行时内存 / 性能检查
rem
rem  流程: 杀游戏 -> arm 采集器 -> 起游戏 -> 等 WAIT 秒(期间你去操作 UI)
rem        -> 杀游戏 -> 解除 arm -> 分析最新一份 CSV
rem
rem  用法:
rem      run_mem_check.cmd                     默认等 240 秒
rem      run_mem_check.cmd 300                  等 300 秒
rem      MEMWATCH_GAME=D:\... run_mem_check.cmd  覆盖游戏目录
rem
rem  Ctrl+C 中断不会清理 arm 文件，下次启动游戏会继续采样；
rem  手动删除 plugins\CuMemProbe\memwatch.armed 即可彻底关闭。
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
echo  CuMemProbe 运行时检查
echo  游戏目录 : %GAME%
echo  探针目录 : %PLUGIN%
echo  观察窗口 : %WAIT% 秒
echo ============================================================
echo.

rem ── 0) 探针 DLL 必须已部署 ─────────────────────────────────
if not exist "%PLUGIN%\CuMemProbe.dll" (
    echo !! 未找到 %PLUGIN%\CuMemProbe.dll
    echo    先构建: dotnet build "%ROOT%\samples\CuMemProbe\CuMemProbe.csproj" -c Debug
    echo    再部署: copy /y "%ROOT%\samples\CuMemProbe\bin\Debug\CuMemProbe.dll" "%PLUGIN%\"
    goto :fail
)

rem ── 1) 杀掉残留游戏进程 ─────────────────────────────────────
echo [1/6] 清理残留游戏进程...
taskkill /f /im CasualtiesUnknown.exe >nul 2>&1
ping 127.0.0.1 -n 3 >nul

rem ── 2) arm 采集器 ───────────────────────────────────────────
echo [2/6] arm 采集器...
if not exist "%PLUGIN%" mkdir "%PLUGIN%"
echo armed > "%ARM%"

rem ── 3) 启动游戏 ─────────────────────────────────────────────
echo [3/6] 启动游戏: %GAME%\CasualtiesUnknown.exe
if not exist "%GAME%\CasualtiesUnknown.exe" goto :cleanup_fail
start "" /d "%GAME%" "%GAME%\CasualtiesUnknown.exe"
ping 127.0.0.1 -n 15 >nul
echo        游戏已启动，请在窗口内操作 UI（打开玻璃面板、来回切换材质、移动视角）。

rem ── 4) 等观察窗口 ───────────────────────────────────────────
echo [4/6] 观察 %WAIT% 秒...
set /a n=0
:loop
if %n% geq %WAIT% goto :done
ping 127.0.0.1 -n 2 >nul
set /a n+=1
goto :loop
:done
echo        观察窗口结束。

rem ── 5) 杀游戏 + 解除 arm ────────────────────────────────────
echo [5/6] 结束游戏并解除 arm...
taskkill /f /im CasualtiesUnknown.exe >nul 2>&1
if exist "%ARM%" del "%ARM%"

rem ── 6) 分析 ─────────────────────────────────────────────────
echo [6/6] 分析最新一份采集数据...
echo.
set "MEMWATCH_DIR=%PLUGIN%"
python "%~dp0analyze_mem.py"
set "RC=%ERRORLEVEL%"
set "MEMWATCH_DIR="

echo.
echo ============================================================
if "%RC%"=="0" (
    echo  判定: 健康，可以发布
) else if "%RC%"=="1" (
    echo  判定: 有观察项，建议延长观察窗口后复采
) else if "%RC%"=="2" (
    echo  判定: 发现泄漏，禁止发布
) else (
    echo  判定: 分析失败（RC=%RC%）
)
echo  报告与原始 CSV 都在: %PLUGIN%
echo ============================================================
exit /b %RC%

:cleanup_fail
echo !! 找不到游戏可执行文件，中止。
if exist "%ARM%" del "%ARM%"
exit /b 3

:fail
if exist "%ARM%" del "%ARM%"
exit /b 3