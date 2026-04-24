using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Plugins;

public class ExportPlugin : BasePlugin
{
    private readonly string _exportDirectory;
    private readonly IWeatherUnitConversionService _weatherUnitConversionService;

    public ExportPlugin(ILogger<ExportPlugin>? logger = null, IWeatherUnitConversionService? weatherUnitConversionService = null) : base(logger)
    {
        _exportDirectory = Path.Combine(Directory.GetCurrentDirectory(), "exports");
        Directory.CreateDirectory(_exportDirectory);
        _weatherUnitConversionService = weatherUnitConversionService ?? new WeatherUnitConversionService();
    }

    public override string Name => "ExportPlugin";
    public override string Description => "Data export plugin - exports weather data tables instead of internal workflow objects";
    public override PluginCapabilityDescriptor Capability => new()
    {
        PluginName = Name,
        DisplayName = "结果导出",
        Category = PluginCategory.Export,
        Summary = "把天气数据、分析结果和工作流结果导出为文件。",
        UserFacingCapabilities =
        [
            "支持导出 CSV 和 JSON 结果文件",
            "支持导出天气表格、分析结果和图表相关产物",
            "支持把导出文件打包进 artifact bundle"
        ]
    };

    public override async Task<PluginResult> ExecuteAsync(PluginContext context)
    {
        try
        {
            var format = context.Parameters.TryGetValue("format", out var f) ? f?.ToString()?.ToLowerInvariant() : "csv";
            var data = ResolveExportData(context);
            var fileName = context.Parameters.TryGetValue("fileName", out var fn) ? fn?.ToString() : null;
            var exportTarget = ResolveExportTarget(context, data);
            data = PrepareExportData(data, exportTarget);

            Logger?.LogInformation("Export format: {Format}, target: {Target}, Data: {HasData}", format, exportTarget, data != null);

            if (data == null)
            {
                return Failure("No data provided for export");
            }

            var timestamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
            fileName ??= $"weather_export_{timestamp}_{Guid.NewGuid():N}";

            string filePath;
            int recordCount;

            switch (format)
            {
                case "json":
                    filePath = await ExportToJsonAsync(data, fileName);
                    recordCount = 1;
                    break;
                case "csv":
                default:
                    var csvResult = await ExportToCsvAsync(data, fileName, exportTarget);
                    filePath = csvResult.filePath;
                    recordCount = csvResult.recordCount;
                    break;
            }

            var resultData = new
            {
                format,
                exportTarget,
                fileName = Path.GetFileName(filePath),
                filePath,
                recordCount,
                createdAt = DateTime.UtcNow
            };

            var artifactType = format == "json" ? "data_json" : "data_csv";
            return Success(
                resultData,
                $"Data exported to {format?.ToUpper()}: {Path.GetFileName(filePath)} ({recordCount} records)",
                [
                    new ChatArtifact
                    {
                        Type = artifactType,
                        FilePath = filePath,
                        Label = Path.GetFileName(filePath),
                        Description = exportTarget switch
                        {
                            "raw_hourly_weather" => "逐小时天气数据表",
                            "hourly_comparison" => "逐小时对比数据表",
                            "analysis_metrics" => "分析指标结果表",
                            "regional_summary" => "区域概况导出表",
                            "regional_ranking" => "区域排行导出表",
                            "regional_timeseries" => "区域时间序列导出表",
                            "regional_snapshot" => "区域快照格点导出表",
                            _ => "导出结果文件"
                        },
                        MediaType = format == "json" ? "application/json" : "text/csv"
                    }
                ]);
        }
        catch (Exception ex)
        {
            Logger?.LogError(ex, "Export failed");
            return Failure($"Export failed: {ex.Message}");
        }
    }

    private static object? ResolveExportData(PluginContext context)
    {
        if (context.Parameters.TryGetValue("allData", out var allData) && TryResolveAggregateExportData(allData, out var aggregateData))
        {
            return aggregateData;
        }

        if (context.Parameters.TryGetValue("data", out var directData) && ContainsExportableData(directData))
        {
            return directData;
        }

        if (context.Parameters.TryGetValue("allData", out allData) && TryResolveAggregateExportData(allData, out aggregateData))
        {
            return aggregateData;
        }

        return context.Parameters.TryGetValue("data", out var data) ? data : null;
    }

    private static bool TryResolveAggregateExportData(object? allData, out object? aggregateData)
    {
        aggregateData = null;

        if (allData is Array array && array.Length > 0)
        {
            aggregateData = array;
            return true;
        }

        if (allData is IEnumerable<object?> sequence)
        {
            var materialized = sequence.ToArray();
            if (materialized.Length > 0)
            {
                aggregateData = materialized;
                return true;
            }
        }

        return false;
    }

    private static string ResolveExportTarget(PluginContext context, object? data)
    {
        if (context.Parameters.TryGetValue("exportTarget", out var target) && !string.IsNullOrWhiteSpace(target?.ToString()))
        {
            return target!.ToString()!;
        }

        if (ContainsAnalysisMetricsResult(data))
        {
            return "analysis_metrics";
        }

        if (ContainsComparisonResult(data))
        {
            return "hourly_comparison";
        }

        if (ContainsWeatherResult(data))
        {
            return "raw_hourly_weather";
        }

        if (ContainsRegionalResult(data))
        {
            return ResolveRegionalExportTarget(data);
        }

        return "workflow_summary";
    }

    private object? PrepareExportData(object? data, string exportTarget)
    {
        if (data == null)
        {
            return null;
        }

        if (!RequiresWeatherPreprocessing(exportTarget))
        {
            return data;
        }

        var weatherResults = ExtractDataItems<WeatherQueryResult>(data);
        if (weatherResults.Count == 0)
        {
            return data;
        }

        var processedResults = weatherResults
            .Select(result => _weatherUnitConversionService.ConvertToDisplay(ProcessWeatherResultForExport(result, exportTarget)))
            .ToArray();

        return processedResults.Length == 1 ? processedResults[0] : processedResults;
    }

    private static bool RequiresWeatherPreprocessing(string exportTarget)
    {
        return exportTarget is "raw_hourly_weather" or "raw_daily_weather" or "raw_weekly_weather";
    }

    private WeatherQueryResult ProcessWeatherResultForExport(WeatherQueryResult source, string exportTarget)
    {
        var effectiveGranularity = ResolveEffectiveExportGranularity(source, exportTarget);
        if (effectiveGranularity.Equals("hourly", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(source.RequestedTask?.Processing.Mode, "fixed_time_slice", StringComparison.OrdinalIgnoreCase))
        {
            return source;
        }

        return effectiveGranularity switch
        {
            "fixed_time_slice" => SliceWeatherResultByFixedTime(source),
            _ => source
        };
    }

    private static string ResolveEffectiveExportGranularity(WeatherQueryResult source, string exportTarget)
    {
        if (string.Equals(source.RequestedTask?.Processing.Mode, "fixed_time_slice", StringComparison.OrdinalIgnoreCase))
        {
            return "fixed_time_slice";
        }

        return exportTarget switch
        {
            "raw_daily_weather" => "daily",
            "raw_weekly_weather" => "weekly",
            _ => "hourly"
        };
    }

    private static WeatherQueryResult SliceWeatherResultByFixedTime(WeatherQueryResult source)
    {
        var slice = source.RequestedTask?.Processing.FixedTimeSlice;
        if (string.IsNullOrWhiteSpace(slice) || !TryParseTime(slice, out var hour, out var minute))
        {
            return source;
        }

        var clone = CloneWeatherResult(source);
        clone.HourlyData = clone.HourlyData
            .Where(item => item.Time.Hour == hour && item.Time.Minute == minute)
            .OrderBy(item => item.Time)
            .ToList();
        clone.DailyData.Clear();
        clone.UpdateCoverageMetadata();
        return clone;
    }

    private static WeatherQueryResult AggregateWeatherResultToDaily(WeatherQueryResult source)
    {
        if (source.HourlyData.Count == 0)
        {
            return source;
        }

        var clone = CloneWeatherResult(source);
        clone.HourlyData = clone.HourlyData
            .GroupBy(static item => item.Time.Date)
            .Select(static group => AggregateHourlyBucket(group.Key, group))
            .OrderBy(static item => item.Time)
            .ToList();
        clone.DailyData.Clear();
        clone.RequestedInterval = "daily";
        clone.UpdateCoverageMetadata();
        return clone;
    }

    private static WeatherQueryResult AggregateWeatherResultToWeekly(WeatherQueryResult source)
    {
        var clone = CloneWeatherResult(source);

        if (clone.HourlyData.Count > 0)
        {
            clone.HourlyData = clone.HourlyData
                .GroupBy(static item => StartOfWeek(item.Time))
                .Select(static group => AggregateHourlyBucket(group.Key, group))
                .OrderBy(static item => item.Time)
                .ToList();
            clone.DailyData.Clear();
            clone.RequestedInterval = "weekly";
            clone.UpdateCoverageMetadata();
            return clone;
        }

        if (clone.DailyData.Count == 0)
        {
            return source;
        }

        clone.DailyData = clone.DailyData
            .GroupBy(static item => StartOfWeek(item.Date))
            .Select(static group => AggregateDailyBucket(group.Key, group))
            .OrderBy(static item => item.Date)
            .ToList();
        clone.RequestedInterval = "weekly";
        clone.UpdateCoverageMetadata();
        return clone;
    }

    private static HourlyWeatherData AggregateHourlyBucket(DateTime time, IEnumerable<HourlyWeatherData> bucket)
    {
        var items = bucket.ToList();
        return new HourlyWeatherData
        {
            Time = time,
            Temperature = Average(items.Select(static item => item.Temperature)),
            ApparentTemperature = Average(items.Select(static item => item.ApparentTemperature)),
            DewPoint = Average(items.Select(static item => item.DewPoint)),
            HeatIndex = Average(items.Select(static item => item.HeatIndex)),
            WindChill = Average(items.Select(static item => item.WindChill)),
            Humidity = Average(items.Select(static item => item.Humidity)),
            WindSpeed = Average(items.Select(static item => item.WindSpeed)),
            WindDirection = Average(items.Select(static item => item.WindDirection)),
            WindGust = Average(items.Select(static item => item.WindGust)),
            Pressure = Average(items.Select(static item => item.Pressure)),
            Precipitation = Sum(items.Select(static item => item.Precipitation)),
            ChanceOfRain = Average(items.Select(static item => item.ChanceOfRain)),
            ChanceOfSnow = Average(items.Select(static item => item.ChanceOfSnow)),
            CloudCover = Average(items.Select(static item => item.CloudCover)),
            Visibility = Average(items.Select(static item => item.Visibility)),
            UvIndex = Max(items.Select(static item => item.UvIndex)),
            Evapotranspiration = Sum(items.Select(static item => item.Evapotranspiration)),
            AirQuality = items.FirstOrDefault(static item => item.AirQuality != null)?.AirQuality,
            Pollen = items.FirstOrDefault(static item => item.Pollen != null)?.Pollen,
            WeatherCondition = items.Select(static item => item.WeatherCondition).FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item))
        };
    }

    private static DailyWeatherData AggregateDailyBucket(DateTime date, IEnumerable<DailyWeatherData> bucket)
    {
        var items = bucket.ToList();
        return new DailyWeatherData
        {
            Date = date,
            TemperatureMax = Max(items.Select(static item => item.TemperatureMax)),
            TemperatureMin = Min(items.Select(static item => item.TemperatureMin)),
            TemperatureAvg = Average(items.Select(static item => item.TemperatureAvg)),
            WindSpeedMax = Max(items.Select(static item => item.WindSpeedMax)),
            TotalPrecipitation = Sum(items.Select(static item => item.TotalPrecipitation)),
            HumidityAvg = Average(items.Select(static item => item.HumidityAvg)),
            UvIndexMax = Max(items.Select(static item => item.UvIndexMax)),
            PrecipitationProbability = Average(items.Select(static item => item.PrecipitationProbability)),
            ChanceOfSnow = Average(items.Select(static item => item.ChanceOfSnow)),
            Evapotranspiration = Sum(items.Select(static item => item.Evapotranspiration)),
            AirQuality = items.FirstOrDefault(static item => item.AirQuality != null)?.AirQuality,
            Pollen = items.FirstOrDefault(static item => item.Pollen != null)?.Pollen,
            WeatherCondition = items.Select(static item => item.WeatherCondition).FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item))
        };
    }

    private static WeatherQueryResult CloneWeatherResult(WeatherQueryResult source)
    {
        return new WeatherQueryResult
        {
            Success = source.Success,
            ResultType = source.ResultType,
            SourceName = source.SourceName,
            City = source.City,
            LocationName = source.LocationName,
            Latitude = source.Latitude,
            Longitude = source.Longitude,
            TimeType = source.TimeType,
            StartTime = source.StartTime,
            EndTime = source.EndTime,
            TimeZone = source.TimeZone,
            RequestedInterval = source.RequestedInterval,
            RequestedPointCount = source.RequestedPointCount,
            ReturnedPointCount = source.ReturnedPointCount,
            CoverageHours = source.CoverageHours,
            HasCompleteCoverage = source.HasCompleteCoverage,
            RequestedTask = source.RequestedTask,
            RequestedElements = source.RequestedElements.ToArray(),
            ReturnedElements = source.ReturnedElements.ToArray(),
            ErrorMessage = source.ErrorMessage,
            Summary = source.Summary,
            RequestedRange = new WeatherRangeMetadata
            {
                StartTime = source.RequestedRange.StartTime,
                EndTime = source.RequestedRange.EndTime
            },
            ReturnedRange = new WeatherRangeMetadata
            {
                StartTime = source.ReturnedRange.StartTime,
                EndTime = source.ReturnedRange.EndTime
            },
            HourlyData = source.HourlyData.Select(static item => new HourlyWeatherData
            {
                Time = item.Time,
                Temperature = item.Temperature,
                ApparentTemperature = item.ApparentTemperature,
                DewPoint = item.DewPoint,
                HeatIndex = item.HeatIndex,
                WindChill = item.WindChill,
                Humidity = item.Humidity,
                WindSpeed = item.WindSpeed,
                WindDirection = item.WindDirection,
                WindGust = item.WindGust,
                Pressure = item.Pressure,
                Precipitation = item.Precipitation,
                ChanceOfRain = item.ChanceOfRain,
                ChanceOfSnow = item.ChanceOfSnow,
                CloudCover = item.CloudCover,
                Visibility = item.Visibility,
                UvIndex = item.UvIndex,
                Evapotranspiration = item.Evapotranspiration,
                AirQuality = item.AirQuality,
                Pollen = item.Pollen,
                WeatherCondition = item.WeatherCondition
            }).ToList(),
            DailyData = source.DailyData.Select(static item => new DailyWeatherData
            {
                Date = item.Date,
                TemperatureMax = item.TemperatureMax,
                TemperatureMin = item.TemperatureMin,
                TemperatureAvg = item.TemperatureAvg,
                WindSpeedMax = item.WindSpeedMax,
                TotalPrecipitation = item.TotalPrecipitation,
                HumidityAvg = item.HumidityAvg,
                UvIndexMax = item.UvIndexMax,
                PrecipitationProbability = item.PrecipitationProbability,
                ChanceOfSnow = item.ChanceOfSnow,
                Evapotranspiration = item.Evapotranspiration,
                AirQuality = item.AirQuality,
                Pollen = item.Pollen,
                WeatherCondition = item.WeatherCondition
            }).ToList()
        };
    }

    private static DateTime StartOfWeek(DateTime value)
    {
        var difference = ((int)value.DayOfWeek + 6) % 7;
        return value.Date.AddDays(-difference);
    }

    private static bool TryParseTime(string value, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        var parts = value.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || !int.TryParse(parts[0], out hour))
        {
            return false;
        }

        if (parts.Length >= 2 && !int.TryParse(parts[1], out minute))
        {
            return false;
        }

        return hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
    }

    private static double? Average(IEnumerable<double?> values)
    {
        var items = values.Where(static value => value.HasValue).Select(static value => value!.Value).ToList();
        return items.Count == 0 ? null : items.Average();
    }

    private static double? Sum(IEnumerable<double?> values)
    {
        var items = values.Where(static value => value.HasValue).Select(static value => value!.Value).ToList();
        return items.Count == 0 ? null : items.Sum();
    }

    private static double? Max(IEnumerable<double?> values)
    {
        var items = values.Where(static value => value.HasValue).Select(static value => value!.Value).ToList();
        return items.Count == 0 ? null : items.Max();
    }

    private static double? Min(IEnumerable<double?> values)
    {
        var items = values.Where(static value => value.HasValue).Select(static value => value!.Value).ToList();
        return items.Count == 0 ? null : items.Min();
    }

    private static bool ContainsAnalysisMetricsResult(object? data)
    {
        if (data is WeatherComparisonResult comparison && comparison.AnalysisType is
            "period_over_period" or
            "extremes" or
            "interpolation" or
            "moving_average" or
            "standard_deviation" or
            "threshold_count" or
            "threshold_duration" or
            "trend" or
            "correlation" or
            "percentile" or
            "anomaly" or
            "accumulated_precipitation")
        {
            return true;
        }

        if (data is Array array)
        {
            return array.Cast<object?>().Any(item =>
            {
                var nested = ExtractNestedData(item) as WeatherComparisonResult;
                return nested?.AnalysisType is "period_over_period" or "extremes" or "interpolation" or "moving_average" or "standard_deviation" or "threshold_count" or "threshold_duration" or "trend" or "correlation" or "percentile" or "anomaly" or "accumulated_precipitation";
            });
        }

        return false;
    }

    private static bool ContainsComparisonResult(object? data)
    {
        if (data is WeatherComparisonResult)
        {
            return true;
        }

        if (data is Array array)
        {
            return array.Cast<object?>().Any(item => ExtractNestedData(item) is WeatherComparisonResult);
        }

        return false;
    }

    private static bool ContainsWeatherResult(object? data)
    {
        if (data is WeatherQueryResult)
        {
            return true;
        }

        if (data is Array array)
        {
            return array.Cast<object?>().Any(item => ExtractNestedData(item) is WeatherQueryResult);
        }

        return false;
    }

    private static bool ContainsRegionalResult(object? data)
    {
        if (TryConvertTo<RegionalWeatherQueryResult>(data, out _)
            || TryConvertTo(ExtractNestedData(data), out RegionalWeatherQueryResult? _))
        {
            return true;
        }

        if (data is Array array)
        {
            return array.Cast<object?>().Any(item => ExtractNestedData(item) is RegionalWeatherQueryResult);
        }

        return false;
    }

    private static string ResolveRegionalExportTarget(object? data)
    {
        var regionalResult = ExtractDataItems<RegionalWeatherQueryResult>(data!).LastOrDefault();
        return regionalResult?.RequestedTask?.DeliveryMode?.ToLowerInvariant() switch
        {
            "regional_ranking" => "regional_ranking",
            "regional_timeseries" => "regional_timeseries",
            "regional_snapshot" => "regional_snapshot",
            _ => "regional_summary"
        };
    }

    private async Task<(string filePath, int recordCount)> ExportToCsvAsync(object data, string baseFileName, string exportTarget)
    {
        var filePath = Path.Combine(_exportDirectory, $"{baseFileName}.csv");
        IReadOnlyList<Dictionary<string, object?>> records = exportTarget switch
        {
            "analysis_metrics" => BuildAnalysisMetricRecords(data),
            "hourly_comparison" => BuildHourlyComparisonRecords(data),
            "raw_hourly_weather" => BuildHourlyWeatherRecords(data),
            "raw_daily_weather" => BuildDailyWeatherRecords(data),
            "raw_weekly_weather" => BuildWeeklyWeatherRecords(data),
            "regional_summary" => BuildRegionalSummaryRecords(data),
            "regional_ranking" => BuildRegionalRankingRecords(data),
            "regional_timeseries" => BuildRegionalTimeSeriesRecords(data),
            "regional_snapshot" => BuildRegionalSnapshotRecords(data),
            _ => BuildFallbackRecords(data)
        };

        if (records.Count == 0)
        {
            await File.WriteAllTextAsync(filePath, "No data available\n", Encoding.UTF8);
            return (filePath, 0);
        }

        var columns = ResolveOrderedColumns(records);
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", columns.Select(static c => $"\"{c}\"")));

        foreach (var record in records)
        {
            var values = columns.Select(col =>
            {
                var value = record.TryGetValue(col, out var v) ? v : null;
                return $"\"{EscapeCsvValue(col, value)}\"";
            });
            sb.AppendLine(string.Join(",", values));
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), Encoding.UTF8);
        Logger?.LogInformation("Exported {Count} records to {FilePath} using target {Target}", records.Count, filePath, exportTarget);
        return (filePath, records.Count);
    }

    private async Task<string> ExportToJsonAsync(object data, string baseFileName)
    {
        var filePath = Path.Combine(_exportDirectory, $"{baseFileName}.json");
        var jsonContent = data is JsonElement jsonElement
            ? jsonElement.ToString()
            : JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });

        await File.WriteAllTextAsync(filePath, jsonContent, Encoding.UTF8);
        Logger?.LogInformation("Exported JSON to {FilePath}", filePath);
        return filePath;
    }

    private IReadOnlyList<Dictionary<string, object?>> BuildHourlyWeatherRecords(object data)
    {
        var weatherResults = ExtractDataItems<WeatherQueryResult>(data);
        var records = new List<Dictionary<string, object?>>();

        foreach (var result in weatherResults)
        {
            var requestedElements = ResolveRequestedElements(result);
            var unitMap = BuildColumnUnitMap(result);
            foreach (var hour in result.HourlyData.OrderBy(static item => item.Time))
            {
                var record = CreateWeatherMetadataRecord(result, "time", hour.Time);
                AddHourlyElementColumns(record, hour, requestedElements);
                AddUnitColumns(record, unitMap);
                AddOptionalWeatherCondition(record, hour.WeatherCondition);
                AddOptionalSource(record, result.SourceName);
                records.Add(record);
            }
        }

        return records;
    }

    private IReadOnlyList<Dictionary<string, object?>> BuildDailyWeatherRecords(object data)
    {
        var weatherResults = ExtractDataItems<WeatherQueryResult>(data);
        var records = new List<Dictionary<string, object?>>();

        foreach (var result in weatherResults)
        {
            var requestedElements = ResolveRequestedElements(result);
            var unitMap = BuildColumnUnitMap(result);
            if (result.DailyData.Count > 0)
            {
                foreach (var day in result.DailyData.OrderBy(static item => item.Date))
                {
                    var record = CreateWeatherMetadataRecord(result, "date", day.Date);
                    AddDailyElementColumns(record, day, requestedElements);
                    AddUnitColumns(record, unitMap);
                    AddOptionalWeatherCondition(record, day.WeatherCondition);
                    AddOptionalSource(record, result.SourceName);
                    records.Add(record);
                }

                continue;
            }

            foreach (var day in result.HourlyData
                         .OrderBy(static item => item.Time)
                         .GroupBy(static item => item.Time.Date))
            {
                var record = CreateWeatherMetadataRecord(result, "date", day.Key);
                AddAggregatedHourlyElementColumns(record, day, requestedElements);
                AddUnitColumns(record, unitMap);
                AddOptionalWeatherCondition(record, ResolveWeatherCondition(day.Select(static item => item.WeatherCondition)));
                AddOptionalSource(record, result.SourceName);
                records.Add(record);
            }
        }

        return records;
    }

    private IReadOnlyList<Dictionary<string, object?>> BuildWeeklyWeatherRecords(object data)
    {
        var weatherResults = ExtractDataItems<WeatherQueryResult>(data);
        var records = new List<Dictionary<string, object?>>();

        foreach (var result in weatherResults)
        {
            var requestedElements = ResolveRequestedElements(result);
            var unitMap = BuildColumnUnitMap(result);
            if (result.DailyData.Count > 0)
            {
                foreach (var week in result.DailyData
                             .OrderBy(static item => item.Date)
                             .GroupBy(static item => StartOfWeek(item.Date)))
                {
                    var record = CreateWeatherMetadataRecord(result, "week_start", week.Key);
                    AddWeeklyDailyElementColumns(record, week, requestedElements);
                    AddUnitColumns(record, unitMap);
                    AddOptionalWeatherCondition(record, ResolveWeatherCondition(week.Select(static item => item.WeatherCondition)));
                    AddOptionalSource(record, result.SourceName);
                    records.Add(record);
                }

                continue;
            }

            foreach (var week in result.HourlyData
                         .OrderBy(static item => item.Time)
                         .GroupBy(static item => StartOfWeek(item.Time)))
            {
                var record = CreateWeatherMetadataRecord(result, "week_start", week.Key);
                AddAggregatedHourlyElementColumns(record, week, requestedElements);
                AddUnitColumns(record, unitMap);
                AddOptionalWeatherCondition(record, ResolveWeatherCondition(week.Select(static item => item.WeatherCondition)));
                AddOptionalSource(record, result.SourceName);
                records.Add(record);
            }
        }

        return records;
    }

    private static IReadOnlyList<Dictionary<string, object?>> BuildRegionalSummaryRecords(object data)
    {
        var regionalResults = ExtractDataItems<RegionalWeatherQueryResult>(data);
        var records = new List<Dictionary<string, object?>>();

        foreach (var result in regionalResults)
        {
            foreach (var aggregation in result.Aggregations)
            {
                var record = CreateRegionalMetadataRecord(result);
                record["element"] = aggregation.Element;
                record["statistic"] = aggregation.Statistic;
                record["value"] = aggregation.Value;
                record["unit"] = aggregation.Unit;
                records.Add(record);
            }
        }

        return records;
    }

    private static IReadOnlyList<Dictionary<string, object?>> BuildRegionalRankingRecords(object data)
    {
        var regionalResults = ExtractDataItems<RegionalWeatherQueryResult>(data);
        var records = new List<Dictionary<string, object?>>();

        foreach (var result in regionalResults)
        {
            foreach (var ranking in result.SubregionRankings.OrderBy(static item => item.Rank))
            {
                var record = CreateRegionalMetadataRecord(result);
                record["subregion_name"] = ranking.Name;
                record["subregion_code"] = ranking.Code;
                record["element"] = ranking.Element;
                record["statistic"] = ranking.Statistic;
                record["value"] = ranking.Value;
                record["rank"] = ranking.Rank;
                records.Add(record);
            }
        }

        return records;
    }

    private static IReadOnlyList<Dictionary<string, object?>> BuildRegionalTimeSeriesRecords(object data)
    {
        var regionalResults = ExtractDataItems<RegionalWeatherQueryResult>(data);
        var records = new List<Dictionary<string, object?>>();

        foreach (var result in regionalResults)
        {
            foreach (var point in result.TimeSeries.OrderBy(static item => item.Time))
            {
                var record = CreateRegionalMetadataRecord(result);
                record["time"] = point.Time;

                foreach (var pair in point.Values.OrderBy(static item => item.Key, StringComparer.OrdinalIgnoreCase))
                {
                    record[NormalizeElementKey(pair.Key)] = pair.Value;
                }

                records.Add(record);
            }
        }

        return records;
    }

    private static IReadOnlyList<Dictionary<string, object?>> BuildRegionalSnapshotRecords(object data)
    {
        var regionalResults = ExtractDataItems<RegionalWeatherQueryResult>(data);
        var records = new List<Dictionary<string, object?>>();

        foreach (var result in regionalResults)
        {
            var latestSlice = ResolvePreferredRegionalSnapshotSlice(result);
            if (latestSlice == null)
            {
                continue;
            }

            foreach (var cell in latestSlice.Cells)
            {
                var record = CreateRegionalMetadataRecord(result);
                record["valid_time"] = latestSlice.ValidTime;
                record["element"] = latestSlice.Element;
                record["unit"] = latestSlice.Unit;
                record["cell_latitude"] = cell.Latitude;
                record["cell_longitude"] = cell.Longitude;
                record["value"] = cell.Value;
                record["subregion_name"] = cell.SubregionName;
                record["subregion_code"] = cell.SubregionCode;

                if (cell.Metadata.TryGetValue("regionGeometryAssignmentMethod", out var assignmentMethod))
                {
                    record["assignment_method"] = assignmentMethod;
                }

                records.Add(record);
            }
        }

        return records;
    }

    private static RegionalGridSlice? ResolvePreferredRegionalSnapshotSlice(RegionalWeatherQueryResult result)
    {
        var orderedSlices = result.GridSlices
            .OrderBy(static item => item.ValidTime)
            .ToList();
        if (orderedSlices.Count == 0)
        {
            return null;
        }

        foreach (var element in EnumeratePreferredRegionalElements(result))
        {
            var matchedSlice = orderedSlices.LastOrDefault(slice =>
                string.Equals(slice.Element, element, StringComparison.OrdinalIgnoreCase));
            if (matchedSlice != null)
            {
                return matchedSlice;
            }
        }

        return orderedSlices[^1];
    }

    private static IEnumerable<string> EnumeratePreferredRegionalElements(RegionalWeatherQueryResult result)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var element in result.RequestedTask?.Elements ?? [])
        {
            if (!string.IsNullOrWhiteSpace(element) && seen.Add(element))
            {
                yield return element;
            }
        }

        foreach (var element in result.RequestedElements)
        {
            if (!string.IsNullOrWhiteSpace(element) && seen.Add(element))
            {
                yield return element;
            }
        }

        foreach (var element in result.ReturnedElements)
        {
            if (!string.IsNullOrWhiteSpace(element) && seen.Add(element))
            {
                yield return element;
            }
        }
    }

    private static Dictionary<string, object?> CreateRegionalMetadataRecord(RegionalWeatherQueryResult result)
    {
        var record = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["region_name"] = result.Region.Name,
            ["region_type"] = result.Region.RegionType,
            ["source_name"] = result.SourceName,
            ["start_time"] = result.StartTime,
            ["end_time"] = result.EndTime,
            ["time_zone"] = result.TimeZone
        };

        if (!string.IsNullOrWhiteSpace(result.Region.AdminCode))
        {
            record["region_admin_code"] = result.Region.AdminCode;
        }

        if (!string.IsNullOrWhiteSpace(result.Region.RegionPackCode))
        {
            record["region_pack_code"] = result.Region.RegionPackCode;
        }

        if (!string.IsNullOrWhiteSpace(result.RequestedTask?.DeliveryMode))
        {
            record["regional_delivery_mode"] = result.RequestedTask.DeliveryMode;
        }

        if (!string.IsNullOrWhiteSpace(result.RequestedTask?.Processing.FocusedMemberName))
        {
            record["focused_member_name"] = result.RequestedTask.Processing.FocusedMemberName;
        }

        if (!string.IsNullOrWhiteSpace(result.RequestedTask?.Processing.FocusedMemberCode))
        {
            record["focused_member_code"] = result.RequestedTask.Processing.FocusedMemberCode;
        }

        return record;
    }

    private static IReadOnlyList<string> ResolveRequestedElements(WeatherQueryResult result)
    {
        var requested = result.RequestedElements
            .Where(static element => !string.IsNullOrWhiteSpace(element))
            .Select(NormalizeElementKey)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (requested.Count > 0)
        {
            return requested;
        }

        var returned = result.ReturnedElements
            .Where(static element => !string.IsNullOrWhiteSpace(element))
            .Select(NormalizeElementKey)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (returned.Count > 0)
        {
            return returned;
        }

        var inferred = new List<string>();
        if (result.HourlyData.Any(static item => item.Temperature.HasValue)) inferred.Add("temperature");
        if (result.HourlyData.Any(static item => item.Humidity.HasValue)) inferred.Add("humidity");
        if (result.HourlyData.Any(static item => item.WindSpeed.HasValue)) inferred.Add("wind_speed");
        if (result.HourlyData.Any(static item => item.Precipitation.HasValue)) inferred.Add("precipitation");
        if (result.HourlyData.Any(static item => item.CloudCover.HasValue)) inferred.Add("cloud_cover");
        if (result.HourlyData.Any(static item => item.Visibility.HasValue)) inferred.Add("visibility");
        if (result.HourlyData.Any(static item => item.UvIndex.HasValue)) inferred.Add("uv_index");
        if (result.DailyData.Any(static item => item.TemperatureAvg.HasValue || item.TemperatureMax.HasValue || item.TemperatureMin.HasValue)) inferred.Add("temperature");
        if (result.DailyData.Any(static item => item.HumidityAvg.HasValue)) inferred.Add("humidity");
        if (result.DailyData.Any(static item => item.TotalPrecipitation.HasValue)) inferred.Add("precipitation");
        if (result.DailyData.Any(static item => item.UvIndexMax.HasValue)) inferred.Add("uv_index");
        return inferred.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private Dictionary<string, string> BuildColumnUnitMap(WeatherQueryResult result)
    {
        return _weatherUnitConversionService.BuildColumnUnitMap(result);
    }

    private static void AddUnitColumns(Dictionary<string, object?> record, IReadOnlyDictionary<string, string> unitMap)
    {
        foreach (var key in record.Keys.ToList())
        {
            if (!unitMap.TryGetValue(key, out var unit) || string.IsNullOrWhiteSpace(unit))
            {
                continue;
            }

            record[$"{key}_unit"] = unit;
        }
    }

    private static Dictionary<string, object?> CreateWeatherMetadataRecord(WeatherQueryResult result, string timeKey, DateTime timeValue)
    {
        var record = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            [timeKey] = timeValue,
            ["latitude"] = result.Latitude,
            ["longitude"] = result.Longitude
        };

        if (ShouldIncludeCity(result))
        {
            record["city"] = result.City;
        }

        return record;
    }

    private static bool ShouldIncludeCity(WeatherQueryResult result)
    {
        if (string.IsNullOrWhiteSpace(result.City))
        {
            return false;
        }

        return !LooksLikeCoordinateLabel(result.City);
    }

    private static bool LooksLikeCoordinateLabel(string value)
    {
        return value.Contains("latitude", StringComparison.OrdinalIgnoreCase)
               || value.Contains("longitude", StringComparison.OrdinalIgnoreCase)
               || Regex.IsMatch(value, @"^-?\d+(?:\.\d+)?\s*,\s*-?\d+(?:\.\d+)?$");
    }

    private static void AddHourlyElementColumns(Dictionary<string, object?> record, HourlyWeatherData hour, IReadOnlyList<string> requestedElements)
    {
        foreach (var element in requestedElements)
        {
            switch (element)
            {
                case "temperature":
                    AddIfHasValue(record, "temperature", hour.Temperature);
                    break;
                case "apparent_temperature":
                    AddIfHasValue(record, "apparent_temperature", hour.ApparentTemperature);
                    break;
                case "dew_point":
                    AddIfHasValue(record, "dew_point", hour.DewPoint);
                    break;
                case "heat_index":
                    AddIfHasValue(record, "heat_index", hour.HeatIndex);
                    break;
                case "wind_chill":
                    AddIfHasValue(record, "wind_chill", hour.WindChill);
                    break;
                case "humidity":
                    AddIfHasValue(record, "humidity", hour.Humidity);
                    break;
                case "wind_speed":
                    AddIfHasValue(record, "wind_speed", hour.WindSpeed);
                    break;
                case "wind_direction":
                    AddIfHasValue(record, "wind_direction", hour.WindDirection);
                    break;
                case "wind_gust":
                    AddIfHasValue(record, "wind_gust", hour.WindGust);
                    break;
                case "pressure":
                    AddIfHasValue(record, "pressure", hour.Pressure);
                    break;
                case "precipitation":
                    AddIfHasValue(record, "precipitation", hour.Precipitation);
                    break;
                case "chance_of_rain":
                    AddIfHasValue(record, "chance_of_rain", hour.ChanceOfRain);
                    break;
                case "chance_of_snow":
                    AddIfHasValue(record, "chance_of_snow", hour.ChanceOfSnow);
                    break;
                case "cloud_cover":
                    AddIfHasValue(record, "cloud_cover", hour.CloudCover);
                    break;
                case "visibility":
                    AddIfHasValue(record, "visibility", hour.Visibility);
                    break;
                case "uv_index":
                    AddIfHasValue(record, "uv_index", hour.UvIndex);
                    break;
                case "evapotranspiration":
                    AddIfHasValue(record, "evapotranspiration", hour.Evapotranspiration);
                    break;
                case "air_quality" when hour.AirQuality != null:
                    record["air_quality"] = JsonSerializer.Serialize(hour.AirQuality);
                    break;
                case "pollen" when hour.Pollen != null:
                    record["pollen"] = JsonSerializer.Serialize(hour.Pollen);
                    break;
            }
        }
    }

    private static void AddDailyElementColumns(Dictionary<string, object?> record, DailyWeatherData day, IReadOnlyList<string> requestedElements)
    {
        foreach (var element in requestedElements)
        {
            switch (element)
            {
                case "temperature":
                    AddIfHasValue(record, "temperature_avg", day.TemperatureAvg);
                    AddIfHasValue(record, "temperature_max", day.TemperatureMax);
                    AddIfHasValue(record, "temperature_min", day.TemperatureMin);
                    break;
                case "wind_speed":
                    AddIfHasValue(record, "wind_speed_max", day.WindSpeedMax);
                    break;
                case "humidity":
                    AddIfHasValue(record, "humidity_avg", day.HumidityAvg);
                    break;
                case "precipitation":
                    AddIfHasValue(record, "precipitation_total", day.TotalPrecipitation);
                    AddIfHasValue(record, "precipitation_probability", day.PrecipitationProbability);
                    break;
                case "chance_of_snow":
                    AddIfHasValue(record, "chance_of_snow", day.ChanceOfSnow);
                    break;
                case "uv_index":
                    AddIfHasValue(record, "uv_index_max", day.UvIndexMax);
                    break;
                case "evapotranspiration":
                    AddIfHasValue(record, "evapotranspiration_total", day.Evapotranspiration);
                    break;
                case "air_quality" when day.AirQuality != null:
                    record["air_quality"] = JsonSerializer.Serialize(day.AirQuality);
                    break;
                case "pollen" when day.Pollen != null:
                    record["pollen"] = JsonSerializer.Serialize(day.Pollen);
                    break;
            }
        }
    }

    private static void AddWeeklyDailyElementColumns(
        Dictionary<string, object?> record,
        IGrouping<DateTime, DailyWeatherData> group,
        IReadOnlyList<string> requestedElements)
    {
        foreach (var element in requestedElements)
        {
            switch (element)
            {
                case "temperature":
                    AddIfHasValue(record, "temperature_avg", Average(group.Select(static item => item.TemperatureAvg)));
                    AddIfHasValue(record, "temperature_max", Max(group.Select(static item => item.TemperatureMax)));
                    AddIfHasValue(record, "temperature_min", Min(group.Select(static item => item.TemperatureMin)));
                    break;
                case "wind_speed":
                    AddIfHasValue(record, "wind_speed_max", Max(group.Select(static item => item.WindSpeedMax)));
                    break;
                case "humidity":
                    AddIfHasValue(record, "humidity_avg", Average(group.Select(static item => item.HumidityAvg)));
                    break;
                case "precipitation":
                    AddIfHasValue(record, "precipitation_total", Sum(group.Select(static item => item.TotalPrecipitation)));
                    AddIfHasValue(record, "precipitation_probability", Average(group.Select(static item => item.PrecipitationProbability)));
                    break;
                case "chance_of_snow":
                    AddIfHasValue(record, "chance_of_snow", Average(group.Select(static item => item.ChanceOfSnow)));
                    break;
                case "uv_index":
                    AddIfHasValue(record, "uv_index_max", Max(group.Select(static item => item.UvIndexMax)));
                    break;
                case "evapotranspiration":
                    AddIfHasValue(record, "evapotranspiration_total", Sum(group.Select(static item => item.Evapotranspiration)));
                    break;
            }
        }
    }

    private static void AddAggregatedHourlyElementColumns(
        Dictionary<string, object?> record,
        IEnumerable<HourlyWeatherData> bucket,
        IReadOnlyList<string> requestedElements)
    {
        var items = bucket.ToList();
        foreach (var element in requestedElements)
        {
            switch (element)
            {
                case "temperature":
                    AddRangeStatistics(record, "temperature", items.Select(static item => item.Temperature));
                    break;
                case "apparent_temperature":
                    AddRangeStatistics(record, "apparent_temperature", items.Select(static item => item.ApparentTemperature));
                    break;
                case "dew_point":
                    AddRangeStatistics(record, "dew_point", items.Select(static item => item.DewPoint));
                    break;
                case "heat_index":
                    AddRangeStatistics(record, "heat_index", items.Select(static item => item.HeatIndex));
                    break;
                case "wind_chill":
                    AddRangeStatistics(record, "wind_chill", items.Select(static item => item.WindChill));
                    break;
                case "humidity":
                    AddRangeStatistics(record, "humidity", items.Select(static item => item.Humidity));
                    break;
                case "wind_speed":
                    AddRangeStatistics(record, "wind_speed", items.Select(static item => item.WindSpeed));
                    break;
                case "pressure":
                    AddRangeStatistics(record, "pressure", items.Select(static item => item.Pressure));
                    break;
                case "cloud_cover":
                    AddRangeStatistics(record, "cloud_cover", items.Select(static item => item.CloudCover));
                    break;
                case "visibility":
                    AddRangeStatistics(record, "visibility", items.Select(static item => item.Visibility));
                    break;
                case "uv_index":
                    AddRangeStatistics(record, "uv_index", items.Select(static item => item.UvIndex));
                    break;
                case "wind_direction":
                    AddIfHasValue(record, "wind_direction_avg", Average(items.Select(static item => item.WindDirection)));
                    break;
                case "wind_gust":
                    AddRangeStatistics(record, "wind_gust", items.Select(static item => item.WindGust));
                    break;
                case "precipitation":
                    AddIfHasValue(record, "precipitation_total", Sum(items.Select(static item => item.Precipitation)));
                    AddIfHasValue(record, "precipitation_max", Max(items.Select(static item => item.Precipitation)));
                    break;
                case "chance_of_rain":
                    AddRangeStatistics(record, "chance_of_rain", items.Select(static item => item.ChanceOfRain));
                    break;
                case "chance_of_snow":
                    AddRangeStatistics(record, "chance_of_snow", items.Select(static item => item.ChanceOfSnow));
                    break;
                case "evapotranspiration":
                    AddIfHasValue(record, "evapotranspiration_total", Sum(items.Select(static item => item.Evapotranspiration)));
                    AddIfHasValue(record, "evapotranspiration_max", Max(items.Select(static item => item.Evapotranspiration)));
                    break;
                case "air_quality":
                case "pollen":
                    break;
            }
        }
    }

    private static void AddRangeStatistics(Dictionary<string, object?> record, string prefix, IEnumerable<double?> values)
    {
        AddIfHasValue(record, $"{prefix}_avg", Average(values));
        AddIfHasValue(record, $"{prefix}_max", Max(values));
        AddIfHasValue(record, $"{prefix}_min", Min(values));
    }

    private static void AddIfHasValue(Dictionary<string, object?> record, string key, double? value)
    {
        if (value.HasValue)
        {
            record[key] = value.Value;
        }
    }

    private static void AddOptionalWeatherCondition(Dictionary<string, object?> record, string? weatherCondition)
    {
        if (!string.IsNullOrWhiteSpace(weatherCondition))
        {
            record["weather_condition"] = weatherCondition;
        }
    }

    private static void AddOptionalSource(Dictionary<string, object?> record, string? sourceName)
    {
        if (!string.IsNullOrWhiteSpace(sourceName))
        {
            record["source_name"] = sourceName;
        }
    }

    private static string? ResolveWeatherCondition(IEnumerable<string?> values)
    {
        return values
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .GroupBy(static value => value!, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count())
            .Select(group => group.Key)
            .FirstOrDefault();
    }

    private static string NormalizeElementKey(string element)
    {
        return element.Trim().ToLowerInvariant() switch
        {
            "uv" => "uv_index",
            _ => element.Trim().ToLowerInvariant()
        };
    }

    private static IReadOnlyList<Dictionary<string, object?>> BuildHourlyComparisonRecords(object data)
    {
        var comparison = ExtractDataItems<WeatherComparisonResult>(data).FirstOrDefault();
        if (comparison == null)
        {
            return [];
        }

        var comparisonGroup = $"{string.Join("_", comparison.ComparedCities)}_{comparison.Element}".Trim('_');
        return comparison.Series
            .SelectMany(series => series.Points.Select(point => new Dictionary<string, object?>
            {
                ["comparison_group"] = comparisonGroup,
                ["city"] = series.City,
                ["location_name"] = series.LocationName,
                ["time"] = point.Time,
                ["element"] = comparison.Element,
                ["value"] = point.Value,
                ["source_name"] = series.SourceName,
                ["has_value"] = point.HasValue,
                ["is_interpolated"] = point.IsInterpolated
            }))
            .OrderBy(static row => row["time"])
            .ThenBy(static row => row["city"])
            .ToList();
    }

    private static IReadOnlyList<Dictionary<string, object?>> BuildAnalysisMetricRecords(object data)
    {
        var comparison = ExtractDataItems<WeatherComparisonResult>(data).FirstOrDefault();
        if (comparison == null)
        {
            return [];
        }

        return comparison.Metrics
            .Select(metric => new Dictionary<string, object?>
            {
                ["analysis_type"] = comparison.AnalysisType,
                ["metric_type"] = metric.MetricType,
                ["city"] = metric.City,
                ["compared_with"] = metric.ComparedWith,
                ["element"] = metric.Element,
                ["base_value"] = metric.BaseValue,
                ["current_value"] = metric.CurrentValue,
                ["delta"] = metric.Delta,
                ["percent_change"] = metric.PercentChange,
                ["max_value"] = metric.MaxValue,
                ["max_time"] = metric.MaxTime,
                ["min_value"] = metric.MinValue,
                ["min_time"] = metric.MinTime,
                ["average_value"] = metric.AverageValue,
                ["standard_deviation"] = metric.StandardDeviation,
                ["variance"] = metric.Variance,
                ["window_size"] = metric.WindowSize,
                ["threshold_value"] = metric.ThresholdValue,
                ["threshold_count"] = metric.ThresholdCount,
                ["threshold_duration_hours"] = metric.ThresholdDurationHours,
                ["longest_threshold_duration_hours"] = metric.LongestThresholdDurationHours,
                ["percentile_25"] = metric.Percentile25,
                ["percentile_50"] = metric.Percentile50,
                ["percentile_75"] = metric.Percentile75,
                ["percentile_90"] = metric.Percentile90,
                ["anomaly_value"] = metric.AnomalyValue,
                ["accumulated_value"] = metric.AccumulatedValue,
                ["trend_slope"] = metric.TrendSlope,
                ["change_rate"] = metric.ChangeRate,
                ["correlation_coefficient"] = metric.CorrelationCoefficient,
                ["original_point_count"] = metric.OriginalPointCount,
                ["interpolated_point_count"] = metric.InterpolatedPointCount,
                ["coverage_rate"] = metric.CoverageRate,
                ["summary"] = metric.Summary
            })
            .ToList();
    }

    private static IReadOnlyList<Dictionary<string, object?>> BuildFallbackRecords(object data)
    {
        var records = new List<Dictionary<string, object?>>();

        if (data is JsonElement jsonElement)
        {
            if (jsonElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in jsonElement.EnumerateArray())
                {
                    records.Add(item.ValueKind == JsonValueKind.Object
                        ? item.EnumerateObject().ToDictionary(static p => p.Name, static p => GetJsonValue(p.Value))
                        : new Dictionary<string, object?> { ["value"] = item.ToString() });
                }

                return records;
            }

            if (jsonElement.ValueKind == JsonValueKind.Object)
            {
                records.Add(jsonElement.EnumerateObject().ToDictionary(static p => p.Name, static p => GetJsonValue(p.Value)));
                return records;
            }
        }

        if (data is Array array)
        {
            foreach (var item in array.Cast<object?>())
            {
                var nested = ExtractNestedData(item);
                if (nested != null)
                {
                    records.Add(FlattenObject(nested));
                }
            }

            return records;
        }

        if (data != null)
        {
            records.Add(FlattenObject(data));
        }

        return records;
    }

    private static IReadOnlyList<T> ExtractDataItems<T>(object data)
    {
        var results = new List<T>();

        if (TryConvertTo(data, out T? direct))
        {
            results.Add(direct);
            return results;
        }

        if (data is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in jsonElement.EnumerateArray())
            {
                if (TryConvertTo(item, out T? typed))
                {
                    results.Add(typed);
                    continue;
                }

                var nested = ExtractNestedData(item);
                if (TryConvertTo(nested, out typed))
                {
                    results.Add(typed);
                }
            }

            return results;
        }

        if (data is Array array)
        {
            foreach (var item in array.Cast<object?>())
            {
                var nested = ExtractNestedData(item);
                if (TryConvertTo(nested, out T? typed))
                {
                    results.Add(typed);
                }
            }
        }

        return results;
    }

    private static bool ContainsExportableData(object? value)
    {
        if (value == null)
        {
            return false;
        }

        return TryConvertTo<WeatherQueryResult>(value, out _)
            || TryConvertTo<WeatherComparisonResult>(value, out _)
            || TryConvertTo<RegionalWeatherQueryResult>(value, out _)
            || TryConvertTo(ExtractNestedData(value), out WeatherQueryResult? _)
            || TryConvertTo(ExtractNestedData(value), out WeatherComparisonResult? _)
            || TryConvertTo(ExtractNestedData(value), out RegionalWeatherQueryResult? _);
    }

    private static object? ExtractNestedData(object? container)
    {
        if (container == null)
        {
            return null;
        }

        if (container is JsonElement jsonElement)
        {
            if (jsonElement.ValueKind == JsonValueKind.Object
                && jsonElement.TryGetProperty("Data", out var nestedData))
            {
                return nestedData;
            }

            return jsonElement;
        }

        var dataProperty = container.GetType().GetProperty("Data");
        return dataProperty?.GetValue(container) ?? container;
    }

    private static bool TryConvertTo<T>(object? value, out T typed)
    {
        if (value is T direct)
        {
            typed = direct;
            return true;
        }

        if (value is JsonElement jsonElement)
        {
            try
            {
                var deserialized = jsonElement.Deserialize<T>();
                if (deserialized != null)
                {
                    typed = deserialized;
                    return true;
                }
            }
            catch (JsonException)
            {
            }
        }

        typed = default!;
        return false;
    }

    private static object? GetJsonValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => element.ToString()
        };
    }

    private static List<string> ResolveOrderedColumns(IReadOnlyList<Dictionary<string, object?>> records)
    {
        var nonEmptyColumns = records
            .SelectMany(static record => record)
            .Where(static pair => HasMeaningfulCellValue(pair.Value))
            .Select(static pair => pair.Key)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var ordered = new List<string>();
        foreach (var key in new[]
                   {
                       "time", "date", "week_start", "valid_time", "start_time", "end_time",
                       "latitude", "longitude", "city",
                       "region_name", "region_type", "region_admin_code", "region_pack_code",
                       "regional_delivery_mode", "focused_member_name", "focused_member_code",
                       "subregion_name", "subregion_code", "rank",
                       "cell_latitude", "cell_longitude",
                       "element", "statistic", "value", "unit", "time_zone", "assignment_method",
                       "temperature", "temperature_unit", "temperature_avg", "temperature_avg_unit", "temperature_max", "temperature_max_unit", "temperature_min", "temperature_min_unit",
                       "apparent_temperature", "apparent_temperature_unit", "apparent_temperature_avg", "apparent_temperature_avg_unit", "apparent_temperature_max", "apparent_temperature_max_unit", "apparent_temperature_min", "apparent_temperature_min_unit",
                       "dew_point", "dew_point_unit", "dew_point_avg", "dew_point_avg_unit", "dew_point_max", "dew_point_max_unit", "dew_point_min", "dew_point_min_unit",
                       "heat_index", "heat_index_unit", "heat_index_avg", "heat_index_avg_unit", "heat_index_max", "heat_index_max_unit", "heat_index_min", "heat_index_min_unit",
                       "wind_chill", "wind_chill_unit", "wind_chill_avg", "wind_chill_avg_unit", "wind_chill_max", "wind_chill_max_unit", "wind_chill_min", "wind_chill_min_unit",
                       "humidity", "humidity_unit", "humidity_avg", "humidity_avg_unit", "humidity_max", "humidity_max_unit", "humidity_min", "humidity_min_unit",
                       "wind_speed", "wind_speed_unit", "wind_speed_avg", "wind_speed_avg_unit", "wind_speed_max", "wind_speed_max_unit", "wind_speed_min", "wind_speed_min_unit",
                       "wind_direction", "wind_direction_avg",
                       "wind_gust", "wind_gust_unit", "wind_gust_avg", "wind_gust_avg_unit", "wind_gust_max", "wind_gust_max_unit", "wind_gust_min", "wind_gust_min_unit",
                       "pressure", "pressure_unit", "pressure_avg", "pressure_avg_unit", "pressure_max", "pressure_max_unit", "pressure_min", "pressure_min_unit",
                       "precipitation", "precipitation_unit", "precipitation_total", "precipitation_total_unit", "precipitation_max", "precipitation_max_unit", "precipitation_probability",
                       "chance_of_rain", "chance_of_rain_avg", "chance_of_rain_max", "chance_of_rain_min",
                       "chance_of_snow", "chance_of_snow_avg", "chance_of_snow_max", "chance_of_snow_min",
                       "cloud_cover", "cloud_cover_unit", "cloud_cover_avg", "cloud_cover_avg_unit", "cloud_cover_max", "cloud_cover_max_unit", "cloud_cover_min", "cloud_cover_min_unit",
                       "visibility", "visibility_unit", "visibility_avg", "visibility_avg_unit", "visibility_max", "visibility_max_unit", "visibility_min", "visibility_min_unit",
                       "uv_index", "uv_index_unit", "uv_index_avg", "uv_index_avg_unit", "uv_index_max", "uv_index_max_unit", "uv_index_min", "uv_index_min_unit",
                       "evapotranspiration", "evapotranspiration_unit", "evapotranspiration_total", "evapotranspiration_total_unit", "evapotranspiration_max", "evapotranspiration_max_unit",
                       "weather_condition", "air_quality", "pollen", "source_name"
                   })
        {
            if (nonEmptyColumns.Remove(key))
            {
                ordered.Add(key);
            }
        }

        ordered.AddRange(nonEmptyColumns.OrderBy(static key => key, StringComparer.OrdinalIgnoreCase));
        return ordered;
    }

    private static bool HasMeaningfulCellValue(object? value)
    {
        return value switch
        {
            null => false,
            string str => !string.IsNullOrWhiteSpace(str),
            _ => true
        };
    }

    private static string EscapeCsvValue(string column, object? value)
    {
        if (value == null)
        {
            return string.Empty;
        }

        var str = value switch
        {
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            double d when column.Equals("latitude", StringComparison.OrdinalIgnoreCase)
                         || column.Equals("longitude", StringComparison.OrdinalIgnoreCase)
                => d.ToString("0.0000", CultureInfo.InvariantCulture),
            float f when column.Equals("latitude", StringComparison.OrdinalIgnoreCase)
                        || column.Equals("longitude", StringComparison.OrdinalIgnoreCase)
                => f.ToString("0.0000", CultureInfo.InvariantCulture),
            decimal m when column.Equals("latitude", StringComparison.OrdinalIgnoreCase)
                          || column.Equals("longitude", StringComparison.OrdinalIgnoreCase)
                => m.ToString("0.0000", CultureInfo.InvariantCulture),
            double d => d.ToString("0.00", CultureInfo.InvariantCulture),
            float f => f.ToString("0.00", CultureInfo.InvariantCulture),
            decimal m => m.ToString("0.00", CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };

        return str.Replace("\"", "\"\"").Replace("\n", " ").Replace("\r", string.Empty);
    }

    private static Dictionary<string, object?> FlattenObject(object data)
    {
        var dict = new Dictionary<string, object?>();
        foreach (var prop in data.GetType().GetProperties())
        {
            var value = prop.GetValue(data);
            if (value == null)
            {
                dict[prop.Name] = null;
                continue;
            }

            var valueType = value.GetType();
            dict[prop.Name] = value is string || valueType.IsPrimitive || value is DateTime || value is decimal
                ? value
                : value.ToString();
        }

        return dict;
    }
}
