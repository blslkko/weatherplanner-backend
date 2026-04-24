---
name: weather-query
description: Weather data query workflow. Triggered when user queries weather, forecast, or historical weather.
triggers:
  - 天气
  - 气温
  - 温度
  - 预报
  - 下雨
  - 下雪
  - 湿度
  - 风速
  - 气压
---

# Weather Query Workflow (Reference)

## Applicable Scenarios

- Current weather query
- Weather forecast query
- Historical weather query
- Statistical analysis query

## Suggested Steps (LLM can adjust based on situation)

### 1. Parse Parameters

- City → Coordinates
- Time range
- Query type (current/forecast/historical/statistics)

### 2. Select Data Source

```
If forecast query with GRIB2 data available:
    → Use Grib2DataSource
Else if historical query within range:
    → Use Open-Meteo Historical
Else:
    → Use Open-Meteo Forecast
```

### 3. Execute Query

Call appropriate data source plugin based on query type.

### 4. Process Results

- Small data → Natural language description
- Medium data → Description with key figures
- Large data → Semantic aggregation → Summary

## Related Tools

- WeatherPlugin
- WeatherDataSourcePlugin
