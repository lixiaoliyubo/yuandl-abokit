@echo off
rem ============================================================
rem  一键启动宿主（开发模式）：Debug 构建 + 运行 WPF 宿主
rem  Debug 默认直连 http://localhost:8868 的 Vite dev server；
rem  探测不可达时自动回退到本地 web\ 产物，不会白屏。
rem  建议先运行「一键启动前端.bat」再运行本脚本。
rem ============================================================
chcp 65001 >nul
setlocal

cd /d "%~dp0"

echo [宿主] 构建并启动（Debug，直连前端 dev server）...
dotnet run --project src\Yuandl.DevTools\Yuandl.DevTools.csproj
if errorlevel 1 (
    echo.
    echo [宿主] 启动失败，请检查 .NET 8 SDK 是否已安装。
    pause
    exit /b 1
)

endlocal
