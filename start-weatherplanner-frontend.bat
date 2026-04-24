@echo off
setlocal

set "FRONTEND=H:\weatherplanner.frontend"
set "FRONTEND_URL=http://localhost:3002"
set "API_URL=http://localhost:5003"
set "FRONTEND_HOST=127.0.0.1"
set "FRONTEND_PORT=3002"
set "VITE_BIN=%FRONTEND%\node_modules\vite\bin\vite.js"

if not exist "%FRONTEND%\package.json" (
  echo [ERROR] WeatherPlanner frontend project not found:
  echo         %FRONTEND%
  pause
  exit /b 1
)

if not exist "%VITE_BIN%" (
  echo [ERROR] Local Vite binary not found:
  echo         %VITE_BIN%
  echo [INFO] Run npm install in %FRONTEND% first.
  pause
  exit /b 1
)

cd /d "%FRONTEND%"

echo [INFO] Starting WeatherPlanner frontend...
echo [INFO] Frontend URL: %FRONTEND_URL%
echo [INFO] API base URL: %API_URL%
echo [INFO] Frontend host: %FRONTEND_HOST%
echo [INFO] Frontend port: %FRONTEND_PORT%
echo.

set "VITE_API_BASE_URL=%API_URL%"
node "%VITE_BIN%" --host %FRONTEND_HOST% --port %FRONTEND_PORT%
