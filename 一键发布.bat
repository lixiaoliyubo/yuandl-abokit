@echo off
rem ============================================================
rem  一键发布（本地）：前端构建 + 宿主 Release 发布 + 合并 + 安全裁剪 + 打包
rem  用法：一键发布.bat [版本号]   例：一键发布.bat 0.1.37
rem        不带版本号时从最近的 v* tag 推断（如 v0.1.36 → 0.1.36）
rem
rem  产物（都在本地，不上传 GitHub/Gitee）：
rem    publish\abokit-win-x64\          可直接双击 AboKit.exe 运行的完整目录
rem    abokit-v<版本>-win-x64.zip       可上传 Release 的发行包
rem    abokit-v<版本>-win-x64.zip.sha256 哈希旁挂文件
rem
rem  流程对齐 CI（.github/workflows/release.yml）：前端 build → 宿主 publish
rem  → 合并 dist 到 web\ → 用示例配置替换真实配置 → 打包 + SHA-256。
rem ============================================================
chcp 65001 >nul
setlocal enabledelayedexpansion
cd /d "%~dp0"

rem 系统 Node 优先（部分环境 PATH 里的 node 缺 npm 模块）
if exist "C:\Program Files\nodejs\npm.cmd" set "PATH=C:\Program Files\nodejs;%PATH%"

rem ---------- 版本号 ----------
set "VER=%~1"
if not defined VER (
    set "RAWVER="
    for /f "delims=" %%v in ('git describe --tags --abbrev=0 2^>nul') do set "RAWVER=%%v"
    if defined RAWVER set "VER=!RAWVER:v=!"
)
if not defined VER set "VER=0.1.0"
echo [一键发布] 版本号 = %VER%

set "PUBDIR=publish\abokit-win-x64"
set "ZIP=abokit-v%VER%-win-x64.zip"

rem ---------- 1) 结束运行中的实例 ----------
echo [1/6] 结束正在运行的 AboKit 实例（若有）...
taskkill /F /IM AboKit.exe >nul 2>&1

rem ---------- 2) 发布前清空整个 publish 目录 ----------
echo [2/6] 清空 publish 目录（含所有旧版本产物与临时文件）...
if exist "publish" rmdir /s /q "publish"
if exist "publish" (
    echo [错误] 无法清空 publish 目录，可能仍被占用，请关闭宿主后重试。
    goto :fail
)
if exist "Yuandl.Web\dist" rmdir /s /q "Yuandl.Web\dist"

rem ---------- 3) 构建前端 ----------
echo [3/6] 构建前端（npm run build：门禁 + 类型检查 + Vite）...
pushd "Yuandl.Web"
if not exist "node_modules" (
    echo [前端] 首次运行，正在安装依赖 ...
    call npm install --no-audit --no-fund
    if errorlevel 1 goto :fail_popd
)
call npm run build
if errorlevel 1 goto :fail_popd
popd

rem ---------- 4) 发布宿主 ----------
echo [4/6] 发布宿主（dotnet publish win-x64 Release，框架依赖）...
dotnet publish src\Yuandl.AboKit\Yuandl.AboKit.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=false -p:WebBuildEnabled=false -p:Version=%VER% -p:InformationalVersion=%VER% -o "%PUBDIR%"
if errorlevel 1 goto :fail

rem ---------- 5) 合并前端产物 + 安全裁剪 ----------
echo [5/6] 合并前端产物到 web\ 并做安全裁剪...
if not exist "%PUBDIR%\web" mkdir "%PUBDIR%\web"
xcopy /E /I /Y "Yuandl.Web\dist\*" "%PUBDIR%\web\" >nul
if errorlevel 1 goto :fail
if not exist "%PUBDIR%\AboKit.exe" (
    echo [错误] 发布包缺少 AboKit.exe。
    goto :fail
)
if not exist "%PUBDIR%\web\index.html" (
    echo [错误] 发布包缺少 web\index.html。
    goto :fail
)

rem 安全红线：真实 appsettings.json 含数据库凭据与 AI 密钥，不得进包
copy /Y "src\Yuandl.AboKit\appsettings.example.json" "%PUBDIR%\appsettings.json" >nul
if errorlevel 1 goto :fail
findstr /C:"Uid=" "%PUBDIR%\appsettings.json" >nul
if not errorlevel 1 (
    echo [错误] appsettings.json 仍含数据库凭据，禁止发布。
    goto :fail
)
rem 删除环境覆盖层（appsettings.Development.json 等含本机口令）
for %%f in ("%PUBDIR%\appsettings.*.json") do del /q "%%f" >nul 2>&1
echo [安全] 已用示例配置替换真实配置，环境覆盖层已清理。

rem ---------- 6) 打包 zip + SHA-256 ----------
echo [6/6] 打包 zip 并生成 SHA-256...
powershell -NoProfile -Command "Compress-Archive -Path '%PUBDIR%\*' -DestinationPath '%ZIP%' -Force; $h=(Get-FileHash -LiteralPath '%ZIP%' -Algorithm SHA256).Hash.ToLower(); [IO.File]::WriteAllText('%ZIP%.sha256', $h + '  ' + '%ZIP%'); Write-Host ('SHA-256: ' + $h)"
if errorlevel 1 (
    echo [警告] 打包 zip 失败，但前端与宿主产物已生成在 %PUBDIR%，可直接运行。
    goto :done
)

echo.
echo ============================================================
echo [一键发布] 完成！
echo   可运行目录：%~dp0%PUBDIR%
echo   发行包    ：%~dp0%ZIP%
echo   哈希文件  ：%~dp0%ZIP%.sha256
echo ============================================================
start "" explorer "%~dp0publish"
exit /b 0

:done
echo.
echo [一键发布] 产物目录：%~dp0%PUBDIR%
start "" explorer "%~dp0publish"
exit /b 0

:fail_popd
popd
:fail
echo.
echo [一键发布] 失败，请检查上方报错（Node.js / .NET 8 SDK / 前端门禁）。
pause
exit /b 1
