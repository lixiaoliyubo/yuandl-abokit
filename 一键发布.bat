@echo off
rem ============================================================
rem  一键发布（唯一发布入口）：先清空旧产物 → 构建前端 → 发布宿主
rem  1) 结束运行中的实例、清空 publish 与 dist（避免旧文件残留累积）
rem  2) 显式 npm run build 构建前端（过程可见、失败即停）
rem  3) dotnet publish 发布宿主，并把 dist 复制进 publish\win-x64\web\
rem     传 WebSkipNpmBuild=true 跳过内部重复构建，但保留产物复制
rem  产物目录：publish\win-x64
rem ============================================================
chcp 65001 >nul
setlocal

cd /d "%~dp0"

rem 优先用系统 Node：某些环境 PATH 里的 node 缺 npm 模块（双击时一般不受影响，此处兜底）
if exist "C:\Program Files\nodejs\npm.cmd" set "PATH=C:\Program Files\nodejs;%PATH%"

echo [1/4] 结束正在运行的实例（若有）...
taskkill /F /IM Yuandl.DevTools.exe >nul 2>&1
timeout /t 2 /nobreak >nul

echo [2/4] 清空旧产物（publish\win-x64 与 Yuandl.Web\dist）...
if exist "publish\win-x64" rmdir /s /q "publish\win-x64"
if exist "publish\win-x64" (echo 清空失败：publish\win-x64 仍被占用，请关闭宿主后重试 & goto :err)
if exist "Yuandl.Web\dist" rmdir /s /q "Yuandl.Web\dist"

echo [3/4] 构建前端（npm run build，含类型检查）...
pushd "Yuandl.Web"
if not exist "node_modules" (
    echo [前端] 首次运行，正在安装依赖 ...
    call npm install --no-audit --no-fund
    if errorlevel 1 goto :err_popd
)
call npm run build
if errorlevel 1 goto :err_popd
popd

echo [4/4] 发布宿主（复制前端产物到 web 目录 + 裁剪冗余 DLL）...
dotnet publish src\Yuandl.DevTools\Yuandl.DevTools.csproj -c Release -r win-x64 --self-contained false -p:WebBuildEnabled=true -p:WebSkipNpmBuild=true -o publish\win-x64
if errorlevel 1 goto :err

echo.
echo [发布] 完成，前后端产物均在：%~dp0publish\win-x64
start "" explorer "%~dp0publish\win-x64"
pause
exit /b 0

:err_popd
popd
:err
echo.
echo [发布] 失败，请检查 Node.js / .NET 8 SDK 环境及上方报错。
pause
exit /b 1