@echo off
rem ============================================================
rem  一键启动前端：安装依赖（按需） + 启动 Vite dev server
rem  用途：日常开发，配合「一键启动宿主.bat」实现前端热更新
rem ============================================================
chcp 65001 >nul
setlocal

cd /d "%~dp0Yuandl.Web"

rem 依赖未安装（或 package.json 变更后首次运行）时先装依赖
if not exist node_modules (
    echo [前端] 首次运行，正在安装依赖 ...
    call npm install --no-audit --no-fund
    if errorlevel 1 goto :err
)

rem ============================================================
rem  🔴 依赖变更检测（2026-10-30 踩坑：宿主白屏）
rem  Vite 的预打包缓存（node_modules\.vite\deps）是按当时的依赖算出来的。
rem  改了 package.json 并重装依赖后，若沿用旧缓存，dev server 会一直回
rem  504 (Outdated Optimize Dep)：pinia / element-plus 这些依赖拿不到，
rem  应用根本不挂载 —— 宿主连上来就是**纯白屏**，而控制台只有一条 504，
rem  极易被误判成前端代码炸了。
rem
rem  判定方式：给 package-lock.json 算 SHA1 存成指纹文件，指纹不一致就 --force。
rem  🔴 不用 powershell 比时间戳：精简 PATH 下 powershell 可能根本不在（实测
rem     双击与从 Git Bash 调用的 PATH 不同），失败会被 errorlevel 误判成「变过」。
rem     certutil 是系统自带，稳。
rem ============================================================
set "FORCE="
set "LOCKHASH="
for /f "skip=1 tokens=1" %%H in ('certutil -hashfile "package-lock.json" SHA1 2^>nul') do (
    if not defined LOCKHASH set "LOCKHASH=%%H"
)
set "CACHEDHASH="
if exist "node_modules\.vite\.yd-lock-hash" set /p CACHEDHASH=<"node_modules\.vite\.yd-lock-hash"

if /i not "%LOCKHASH%"=="%CACHEDHASH%" (
    set "FORCE=--force"
    if not exist "node_modules\.vite" md "node_modules\.vite"
    >"node_modules\.vite\.yd-lock-hash" echo %LOCKHASH%
)

if defined FORCE (
    echo [前端] 检测到依赖变更，强制重建预打包缓存（--force）...
    echo [前端] 启动 Vite dev server: http://localhost:8868
    call npm run dev -- --force
) else (
    echo [前端] 启动 Vite dev server: http://localhost:8868
    call npm run dev
)
goto :end

:err
echo.
echo [前端] 命令执行失败，请检查 Node.js 是否已安装（要求 20.19+ / 22.12+）。
pause
exit /b 1

:end
endlocal
