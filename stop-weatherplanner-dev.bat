@echo off
setlocal

set "QUIET_MODE=0"
if /I "%~1"=="/quiet" set "QUIET_MODE=1"
if /I "%~1"=="--quiet" set "QUIET_MODE=1"
if /I "%~1"=="--no-pause" set "QUIET_MODE=1"

powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$quiet = [int]$env:QUIET_MODE; " ^
  "Write-Host '[INFO] Stopping WeatherPlanner local services...'; " ^
  "Write-Host ''; " ^
  "$windowTitles = @('WeatherPlanner API','WeatherPlanner Frontend'); " ^
  "foreach ($title in $windowTitles) { Write-Host ('[INFO] Closing window titled ' + $title); taskkill /FI ('WINDOWTITLE eq ' + $title) /T /F *> $null }; " ^
  "$processMatchers = @(@{ Name='dotnet'; Hint='WeatherPlanner.Api.csproj' }, @{ Name='WeatherPlanner.Api.exe'; Hint='WeatherPlanner.Api' }, @{ Name='node.exe'; Hint='H:\weatherplanner.frontend' }, @{ Name='npm-cli.js'; Hint='H:\weatherplanner.frontend' }); " ^
  "foreach ($matcher in $processMatchers) { " ^
  "  Get-CimInstance Win32_Process | Where-Object { $_.Name -eq $matcher.Name -and $_.CommandLine -like ('*' + $matcher.Hint + '*') } | ForEach-Object { " ^
  "    Write-Host ('[INFO] Stopping ' + $matcher.Name + ' (PID: ' + $_.ProcessId + ') matching ' + $matcher.Hint); " ^
  "    taskkill /PID $_.ProcessId /T /F *> $null " ^
  "  } " ^
  "}; " ^
  "foreach ($port in 5003,3002,3000) { " ^
  "  netstat -ano | Select-String (':' + $port + '.*LISTENING') | ForEach-Object { " ^
  "    $parts = ($_ -split '\s+') | Where-Object { $_ }; " ^
  "    $pid = $parts[-1]; " ^
  "    Write-Host ('[INFO] Stopping process on port ' + $port + ' (PID: ' + $pid + ')'); " ^
  "    taskkill /PID $pid /T /F *> $null " ^
  "  } " ^
  "}; " ^
  "Write-Host ''; " ^
  "Write-Host '[INFO] WeatherPlanner local services stop request completed.'; " ^
  "Write-Host '[INFO] If a window remains open, you can close it manually.'; " ^
  "Write-Host ''; " ^
  "if ($quiet -ne 1) { Read-Host 'Press Enter to continue' | Out-Null }"

exit /b %ERRORLEVEL%
