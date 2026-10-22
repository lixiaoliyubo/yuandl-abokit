@echo off
rem ============================================================
rem  一键发布前端：npm run build（含硬编码颜色检查 + vue-tsc 类型检查）
rem  产物目录：Yuandl.Web\dist
rem ============================================================
chcp 65001 >nul
setlocal

cd /d "%~dp0Yuandl.Web"

rem 依赖未安装时先装依赖
if not exist node_modules (
    echo [前端] 首次运行，正在安装依赖 ...
    call npm install --no-audit --no-fund
    if errorlevel 1 goto :err
)

echo [前端] npm run build（颜色检查 + 类型检查 + vite build）...
call npm run build
if errorlevel 1 goto :err

echo.
echo [前端] 完成，产物目录：%~dp0Yuandl.Web\dist
start "" explorer "%~dp0Yuandl.Web\dist"
pause
exit /b 0

:err
echo.
echo [前端] 构建失败，请根据上方报错修复后重试。
pause
exit /b 1

endlocal
