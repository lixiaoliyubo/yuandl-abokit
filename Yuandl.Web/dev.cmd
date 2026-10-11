@echo off
rem ==========================================================================
rem   Dev launcher: Vite dev server (hot reload)
rem ==========================================================================
rem   Verifies the Node runtime, checks that the dev-server port can be bound,
rem   then starts Vite.
rem   In another terminal run:
rem     dotnet build Yuandl.DevTools.sln -c Debug
rem   Debug already points the host at this dev server (see Yuandl.DevTools.csproj),
rem   and the host falls back to the built web\ assets when this server is not running.
rem
rem   Why the port check: vite.config.ts sets server.strictPort = true, so the
rem   port is fixed on purpose (the host URL above hardcodes it). When 5173 is
rem   taken, Vite fails with a raw stack trace instead of moving to another port.
rem
rem   The check actually tries to bind instead of scanning netstat, because
rem   netstat also reports CLIENT-side TIME_WAIT entries whose remote port is
rem   5173. Those do not block binding, so scanning would raise false alarms.
rem ==========================================================================

call "%~dp0..\tools\use-node.cmd"
if errorlevel 1 (
  echo [dev] Aborting: the Node runtime check failed.
  exit /b 1
)

node -e "var s=require('net').createServer();s.on('error',function(){process.exit(1)});s.on('listening',function(){s.close();process.exit(0)});s.listen(5173,'localhost')" >nul 2>&1
if errorlevel 1 (
  echo.
  echo [dev] Port 5173 cannot be bound: another process is listening on it,
  echo [dev] or a previous dev server has not finished shutting down.
  echo [dev] Inspect the owner with:
  echo [dev]   netstat -ano ^| findstr LISTENING ^| findstr ":5173"
  echo.
  exit /b 1
)

cd /d "%~dp0"

if not exist "node_modules\.bin\vite.cmd" (
  echo [dev] Dependencies are missing; running npm install first...
  call npm install --no-audit --no-fund
  if errorlevel 1 (
    echo [dev] npm install failed.
    exit /b 1
  )
)

npm run dev
