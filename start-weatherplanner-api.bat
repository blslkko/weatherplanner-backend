@echo off
setlocal

set "ROOT=H:\WeatherPlanner"
set "API_PROJECT=%ROOT%\src\WeatherPlanner.Api\WeatherPlanner.Api.csproj"
set "API_URL=http://localhost:5003"

if not exist "%API_PROJECT%" (
  echo [ERROR] WeatherPlanner API project not found:
  echo         %API_PROJECT%
  pause
  exit /b 1
)

echo.
echo [INFO] Starting WeatherPlanner API at %API_URL%
echo [INFO] Health check: %API_URL%/health
echo.

dotnet run --project "%API_PROJECT%" --urls %API_URL%
