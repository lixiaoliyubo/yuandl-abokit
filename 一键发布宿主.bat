@echo off
rem ============================================================
rem  一键发布宿主：Release 发布 WPF 宿主（win-x64，框架依赖）
rem  -p:WebBuildEnabled=true 会自动执行 npm run build，
rem  并把前端产物复制进输出目录 web\ 子目录。
rem  产物目录：publish\win-x64
rem ============================================================
chcp 65001 >nul
setlocal

cd /d "%~dp0"

rem 🔴 先结束正在运行的实例：应用是常驻型（托盘/热键），上一版 exe 会一直锁着
rem    publish\win-x64 里的 DLL，不先停掉发布必然卡在「文件被占用」。
rem    没在跑时 taskkill 会报错，用 >nul 2>&1 吞掉（不影响 errorlevel 判断）。
echo [发布宿主] 结束正在运行的实例（若有）...
taskkill /F /IM Yuandl.DevTools.exe >nul 2>&1
rem 给文件系统一点时间释放句柄
timeout /t 1 /nobreak >nul

echo [发布宿主] dotnet publish（Release / win-x64，含前端构建）...
dotnet publish Yuandl.DevTools\Yuandl.DevTools.csproj -c Release -r win-x64 --self-contained false -p:WebBuildEnabled=true -o publish\win-x64
if errorlevel 1 goto :err

echo.
echo [发布宿主] 完成，产物目录：%~dp0publish\win-x64
start "" explorer "%~dp0publish\win-x64"
pause
exit /b 0

:err
echo.
echo [发布宿主] 失败，请检查 .NET 8 SDK / Node.js 环境（前端构建随发布一起执行）。
pause
exit /b 1

endlocal
