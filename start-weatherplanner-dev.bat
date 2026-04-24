@echo off
setlocal

set "ROOT=H:\WeatherPlanner"
set "FRONTEND=H:\weatherplanner.frontend"
set "API_URL=http://localhost:5003"
set "FRONTEND_URL=http://127.0.0.1:3002"
set "API_PORT=5003"
set "FRONTEND_PORT=3002"

if not exist "%ROOT%\start-weatherplanner-api.bat" (
  echo [ERROR] Missing API start script.
  pause
  exit /b 1
)

if not exist "%ROOT%\start-weatherplanner-frontend.bat" (
  echo [ERROR] Missing frontend start script.
  pause
  exit /b 1
)

if exist "%ROOT%\stop-weatherplanner-dev.bat" (
  echo [INFO] Cleaning up any previous WeatherPlanner dev processes...
  call "%ROOT%\stop-weatherplanner-dev.bat" /quiet
)

echo [INFO] Launching WeatherPlanner API and frontend...
echo [INFO] API:      %API_URL%
echo [INFO] Frontend: %FRONTEND_URL%
echo.

start "WeatherPlanner API" cmd /k ""%ROOT%\start-weatherplanner-api.bat""
start "WeatherPlanner Frontend" cmd /k ""%ROOT%\start-weatherplanner-frontend.bat""

echo [INFO] Both windows have been launched.
echo [INFO] Waiting for local services to become reachable...
call :WaitForPort %API_PORT% 45 "WeatherPlanner API"
call :WaitForPort %FRONTEND_PORT% 45 "WeatherPlanner Frontend"
echo [INFO] Open %FRONTEND_URL%
echo.
pause
exit /b 0

:WaitForPort
set "TARGET_PORT=%~1"
set "MAX_ATTEMPTS=%~2"
set "SERVICE_NAME=%~3"

if not defined TARGET_PORT exit /b 0
if not defined MAX_ATTEMPTS set "MAX_ATTEMPTS=30"
if not defined SERVICE_NAME set "SERVICE_NAME=Service"

set /a ATTEMPT=0
:WaitForPortLoop
set /a ATTEMPT+=1
for /f "tokens=5" %%I in ('netstat -ano ^| findstr :%TARGET_PORT% ^| findstr LISTENING') do (
  echo [INFO] %SERVICE_NAME% is listening on port %TARGET_PORT% (PID: %%I)
  exit /b 0
)

if %ATTEMPT% GEQ %MAX_ATTEMPTS% (
  echo [WARN] %SERVICE_NAME% did not start listening on port %TARGET_PORT% within the expected time.
  exit /b 0
)

timeout /t 1 /nobreak >nul
goto :WaitForPortLoop
