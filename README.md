# WeatherPlanner Backend

WeatherPlanner Backend is a natural-language-driven weather workflow engine.

This repository contains the backend services for:

- natural-language weather query understanding
- clarification and intent gating
- workflow planning and plugin execution
- chart, export, and report delivery
- scheduled task execution and history tracking
- regional forecast and analysis support

## Repository Scope

This repository includes:

- ASP.NET Core API entrypoint
- core domain models and interfaces
- infrastructure services
- weather data sources and routing
- workflow plugins
- automated tests
- architecture and competition documentation

The frontend for this system lives in a separate repository:

- [weatherplanner-frontend](https://github.com/blslkko/weatherplanner-frontend)

## Local Structure

- `src/WeatherPlanner.Api`: API host and controllers
- `src/WeatherPlanner.Core`: core models and interfaces
- `src/WeatherPlanner.DataSources`: data-source adapters and routing
- `src/WeatherPlanner.Infrastructure`: orchestration and workflow services
- `src/WeatherPlanner.Plugins`: query, analysis, chart, export, and report plugins
- `tests/WeatherPlanner.Tests`: automated tests
- `docs`: architecture, plans, demos, and competition materials

## Configuration

Sensitive keys are intentionally not committed.

Set the following environment variables before running the backend:

- `MINIMAX_API_KEY`
- `WEATHERAPI_API_KEY`
- `GEMINI_API_KEY`

The application configuration templates are stored in:

- `src/WeatherPlanner.Api/appsettings.json`
- `src/WeatherPlanner.Api/appsettings.Development.json`

## Run Locally

Example:

```powershell
$env:MINIMAX_API_KEY="your-key"
$env:WEATHERAPI_API_KEY="your-key"
$env:GEMINI_API_KEY="your-key"
dotnet run --project .\src\WeatherPlanner.Api\WeatherPlanner.Api.csproj
```

## Evidence Note

This private repository was initialized as a versioned snapshot on 2026-04-24 for development continuity and authorship evidence preservation.
