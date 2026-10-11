@echo off
rem ==========================================================================
rem   Verify the Node runtime used by this command session
rem ==========================================================================
rem   Vite 8 (Rolldown) requires node:util#styleText, added in Node 20.12,
rem   so Node ^20.19 || >=22.12 is required. With an older runtime you get:
rem     SyntaxError: The requested module 'node:util' does not provide an
rem     export named 'styleText'
rem
rem   Behaviour:
rem     * NODE_DIR, if set, is prepended to PATH (explicit override).
rem     * Otherwise the node already on PATH is used and only verified.
rem     * No version is ever picked automatically. This matters: the managed
rem       Node under .workbuddy can be OLDER than the system Node, so
rem       auto-selecting it would silently DOWNGRADE the runtime.
rem
rem   Usage:  call tools\use-node.cmd
rem ==========================================================================

if defined NODE_DIR if exist "%NODE_DIR%\node.exe" (
  set "PATH=%NODE_DIR%;%PATH%"
  echo [use-node] NODE_DIR override: %NODE_DIR%
)

set "NODE_MAJOR="
set "NODE_MINOR="
for /f "tokens=1,2 delims=." %%a in ('node -p process.versions.node') do (
  set "NODE_MAJOR=%%a"
  set "NODE_MINOR=%%b"
)

if not defined NODE_MAJOR (
  echo [use-node] ERROR: node was not found on PATH.
  echo [use-node] Install Node 22 LTS ^(https://nodejs.org^) or set NODE_DIR.
  exit /b 1
)

if not defined NODE_MINOR set "NODE_MINOR=0"

set "NODE_OK="
if %NODE_MAJOR% GEQ 23 set "NODE_OK=1"
if %NODE_MAJOR% EQU 22 if %NODE_MINOR% GEQ 12 set "NODE_OK=1"
if %NODE_MAJOR% EQU 20 if %NODE_MINOR% GEQ 19 set "NODE_OK=1"

if not defined NODE_OK (
  echo [use-node] ERROR: Node v%NODE_MAJOR%.%NODE_MINOR% is too old.
  echo [use-node] Vite 8 requires v20.19+ ^(in the 20.x line^) or v22.12+.
  echo [use-node] Upgrade to Node 22 LTS, or point NODE_DIR at a newer build.
  exit /b 1
)

echo [use-node] Node v%NODE_MAJOR%.%NODE_MINOR% OK
node -v
exit /b 0
