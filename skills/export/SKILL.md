---
name: export
description: Data export workflow. Triggered when user explicitly requests to export or download data.
triggers:
  - 导出
  - 下载
  - export
  - 下载数据
  - 导出Excel
---

# Export Workflow (Reference)

## Applicable Scenarios

- Export weather data to file
- Download historical data
- Generate Excel/CSV export

## Suggested Steps (LLM can adjust based on situation)

### 1. Gather Data

Execute the underlying query first (e.g., weather query).

### 2. Determine Format

- Excel (.xlsx)
- CSV (.csv)
- JSON (.json)

### 3. Format and Export

Use ExportPlugin to generate the file.

### 4. Provide Download

Return file path or download link to user.

## Related Tools

- ExportPlugin
- WeatherPlugin (if data needs to be queried first)
