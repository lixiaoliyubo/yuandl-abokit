@echo off
rem ============================================================
rem  一键启动（前后端一次执行）
rem  1) 新窗口启动 Vite dev server（前端，热更新，端口 8868）
rem  2) 等 8868 就绪后，新窗口启动 WPF 宿主（Debug，直连 dev server）
rem  两个进程在各自独立窗口运行；本窗口可在启动完成后关闭。
rem ============================================================
chcp 65001 >nul
setlocal enabledelayedexpansion

cd /d "%~dp0"

rem ---------- 1) 启动前端 dev server ----------
echo [一键启动] 启动前端 Vite dev server（新窗口）...
start "Yuandl 前端 dev server" /D "%~dp0" cmd /k call "%~dp0一键启动前端.bat"

rem ---------- 2) 等前端端口 8868 就绪 ----------
rem 宿主启动时对 dev server 只做一次探测：探不到就回退到旧 web\ 产物，
rem 会出现「改了代码却看到旧界面」。所以必须等端口真正监听再启动宿主。
rem 用 netstat 查 LISTENING 状态（这是真在监听，不同于 TIME_WAIT 误报）。
rem 不用 PowerShell：精简 PATH 下它可能不在（见一键启动前端.bat 的踩坑记录）。
echo [一键启动] 等待前端就绪（localhost:8868），首次启动需装依赖+预打包，可能要一两分钟...
set "READY="
for /L %%i in (1,1,180) do (
    if not defined READY (
        netstat -ano 2>nul | findstr "8868" | findstr "LISTENING" >nul 2>&1
        if not errorlevel 1 set "READY=1"
        if not defined READY (
            set /a "SEC=%%i"
            echo [一键启动] 等待中... !SEC! 秒（前端窗口若报错请查看）
            timeout /t 1 /nobreak >nul
        )
    )
)

if not defined READY (
    echo.
    echo [一键启动] 前端在 180 秒内未就绪，请检查前端窗口的报错。
    echo [一键启动] 宿主暂不启动，避免回退到旧产物。
    pause
    exit /b 1
)
echo [一键启动] 前端已就绪。

rem ---------- 3) 启动宿主 ----------
echo [一键启动] 启动 WPF 宿主（新窗口，Debug 直连 dev server）...
start "Yuandl 宿主" /D "%~dp0" cmd /k call "%~dp0一键启动宿主.bat"

echo.
echo [一键启动] 前后端均已拉起。分别在上述两个窗口查看日志。
echo [一键启动] 本窗口可直接关闭，不影响已启动的前后端。
timeout /t 3 /nobreak >nul
endlocal
exit /b 0
