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

echo [前端] 启动 Vite dev server: http://localhost:8868
call npm run dev
goto :end

:err
echo.
echo [前端] 命令执行失败，请检查 Node.js 是否已安装（要求 20.19+ / 22.12+）。
pause
exit /b 1

:end
endlocal
