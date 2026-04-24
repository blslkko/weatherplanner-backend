using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.Plugins;

using System.Text.Json;

namespace WeatherPlanner.Tests;

public class ExportPluginTests
{
    [Fact]
    public async Task ExecuteAsyncShouldExportHourlyWeatherRowsInsteadOfFlattenedObject()
    {
        var plugin = new ExportPlugin(NullLogger<ExportPlugin>.Instance);
        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["data"] = CreateWeatherResult("北京", "Beijing")
            }
        });

        Assert.True(result.IsSuccess);
        var payload = result.Data!;
        var filePath = payload.GetType().GetProperty("filePath")!.GetValue(payload)!.ToString()!;

        try
        {
            var csv = await File.ReadAllTextAsync(filePath);
            Assert.Contains("\"time\",\"latitude\",\"longitude\",\"city\"", csv);
            Assert.Contains("\"temperature\",\"temperature_unit\"", csv);
            Assert.Contains("\"weather_condition\",\"source_name\"", csv);
            Assert.Contains("北京", csv);
            Assert.Contains("2026-04-08 00:00:00", csv);
            Assert.Contains("116.4074", csv);
            Assert.Contains("39.9042", csv);
            Assert.DoesNotContain("\"humidity\"", csv);
            Assert.DoesNotContain("\"wind_speed\"", csv);
            Assert.DoesNotContain("\"precipitation\"", csv);
            Assert.DoesNotContain("\"apparent_temperature\"", csv);
            Assert.DoesNotContain("\"air_quality\"", csv);
            Assert.DoesNotContain("\"pollen\"", csv);
            Assert.DoesNotContain("RequestedTask", csv);
            Assert.DoesNotContain("HourlyData", csv);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Fact]
    public async Task ExecuteAsyncShouldPreferHourlyComparisonCsvForComparisonWorkflow()
    {
        var plugin = new ExportPlugin(NullLogger<ExportPlugin>.Instance);
        var comparison = CreateComparisonResult("comparison");

        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new { StepId = "compare-1", Description = "逐小时对比", Data = comparison }
                }
            }
        });

        Assert.True(result.IsSuccess);
        var payload = result.Data!;
        var exportTarget = payload.GetType().GetProperty("exportTarget")!.GetValue(payload)!.ToString()!;
        var filePath = payload.GetType().GetProperty("filePath")!.GetValue(payload)!.ToString()!;
        Assert.Equal("hourly_comparison", exportTarget);

        try
        {
            var csv = await File.ReadAllTextAsync(filePath);
            Assert.Contains("\"time\"", csv);
            Assert.Contains("\"city\"", csv);
            Assert.Contains("\"comparison_group\"", csv);
            Assert.Contains("\"element\"", csv);
            Assert.Contains("\"value\"", csv);
            Assert.Contains("\"source_name\"", csv);
            Assert.Contains("\"has_value\"", csv);
            Assert.Contains("\"is_interpolated\"", csv);
            Assert.Contains("北京", csv);
            Assert.Contains("上海", csv);
            Assert.Contains("temperature", csv);
            Assert.DoesNotContain("Series", csv);
            Assert.DoesNotContain("Summary", csv);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Fact]
    public async Task ExecuteAsyncShouldExportDailyWeatherRowsWhenTargetRequestsDailyView()
    {
        var plugin = new ExportPlugin(NullLogger<ExportPlugin>.Instance);
        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["data"] = CreateProcessedWeatherResult("北京", "Beijing", "aggregate_daily", "mean"),
                ["exportTarget"] = "raw_daily_weather"
            }
        });

        Assert.True(result.IsSuccess);
        var payload = result.Data!;
        var filePath = payload.GetType().GetProperty("filePath")!.GetValue(payload)!.ToString()!;

        try
        {
            var csv = await File.ReadAllTextAsync(filePath);
            Assert.Contains("\"date\",\"latitude\",\"longitude\",\"city\"", csv);
            Assert.Contains("\"temperature_avg\",\"temperature_avg_unit\",\"temperature_max\",\"temperature_max_unit\",\"temperature_min\",\"temperature_min_unit\"", csv);
            Assert.Contains("\"weather_condition\",\"source_name\"", csv);
            Assert.Contains("2026-04-08 00:00:00", csv);
            Assert.DoesNotContain("2026-04-08 01:00:00", csv);
            Assert.Contains("15.75", csv);
            Assert.Contains("21.50", csv);
            Assert.Contains("10.00", csv);
            Assert.DoesNotContain("\"humidity\"", csv);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Fact]
    public async Task ExecuteAsyncShouldExportDailyWeatherRowsFromSerializedStepData()
    {
        var plugin = new ExportPlugin(NullLogger<ExportPlugin>.Instance);
        var serializedResult = JsonSerializer.SerializeToElement(CreateProcessedWeatherResult("上海", "Shanghai", "aggregate_daily", "mean"));

        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new { StepId = "weather-1", Description = "历史天气查询", Data = serializedResult }
                },
                ["exportTarget"] = "raw_daily_weather"
            }
        });

        Assert.True(result.IsSuccess);
        var payload = result.Data!;
        var filePath = payload.GetType().GetProperty("filePath")!.GetValue(payload)!.ToString()!;

        try
        {
            var csv = await File.ReadAllTextAsync(filePath);
            Assert.DoesNotContain("No data available", csv, StringComparison.Ordinal);
            Assert.Contains("\"date\",\"latitude\",\"longitude\",\"city\"", csv);
            Assert.Contains("\"temperature_avg\",\"temperature_avg_unit\",\"temperature_max\",\"temperature_max_unit\",\"temperature_min\",\"temperature_min_unit\"", csv);
            Assert.Contains("\"weather_condition\",\"source_name\"", csv);
            Assert.Contains("上海", csv);
            Assert.Contains("2026-04-08 00:00:00", csv);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Fact]
    public async Task ExecuteAsyncShouldExportWeeklyWeatherRowsWhenTargetRequestsWeeklyView()
    {
        var plugin = new ExportPlugin(NullLogger<ExportPlugin>.Instance);
        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["data"] = CreateProcessedWeatherResult("北京", "Beijing", "aggregate_weekly", "mean"),
                ["exportTarget"] = "raw_weekly_weather"
            }
        });

        Assert.True(result.IsSuccess);
        var payload = result.Data!;
        var filePath = payload.GetType().GetProperty("filePath")!.GetValue(payload)!.ToString()!;

        try
        {
            var csv = await File.ReadAllTextAsync(filePath);
            Assert.Contains("\"week_start\",\"latitude\",\"longitude\",\"city\"", csv);
            Assert.Contains("\"temperature_avg\",\"temperature_avg_unit\",\"temperature_max\",\"temperature_max_unit\",\"temperature_min\",\"temperature_min_unit\"", csv);
            Assert.Contains("\"weather_condition\",\"source_name\"", csv);
            Assert.Contains("2026-04-06 00:00:00", csv);
            Assert.DoesNotContain("2026-04-08 01:00:00", csv);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Theory]
    [InlineData("period_over_period")]
    [InlineData("extremes")]
    [InlineData("interpolation")]
    [InlineData("moving_average")]
    [InlineData("standard_deviation")]
    [InlineData("threshold_count")]
    [InlineData("threshold_duration")]
    [InlineData("trend")]
    [InlineData("correlation")]
    [InlineData("percentile")]
    [InlineData("anomaly")]
    [InlineData("accumulated_precipitation")]
    public async Task ExecuteAsyncShouldExportAnalysisMetricsCsv(string analysisType)
    {
        var plugin = new ExportPlugin(NullLogger<ExportPlugin>.Instance);
        var comparison = CreateComparisonResult(analysisType);

        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new { StepId = "analysis-1", Description = "分析结果", Data = comparison }
                }
            }
        });

        Assert.True(result.IsSuccess);
        var payload = result.Data!;
        var exportTarget = payload.GetType().GetProperty("exportTarget")!.GetValue(payload)!.ToString()!;
        var filePath = payload.GetType().GetProperty("filePath")!.GetValue(payload)!.ToString()!;
        Assert.Equal("analysis_metrics", exportTarget);

        try
        {
            var csv = await File.ReadAllTextAsync(filePath);
            Assert.Contains("\"city\"", csv);
            Assert.Contains("\"analysis_type\"", csv);
            Assert.Contains("\"metric_type\"", csv);
            Assert.Contains("\"element\"", csv);
            Assert.Contains("\"summary\"", csv);
            Assert.Contains(analysisType, csv);
            Assert.Contains("北京", csv);
            Assert.Contains("上海", csv);
            Assert.DoesNotContain("\"time\"", csv);
            Assert.DoesNotContain("\"comparison_group\"", csv);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Fact]
    public async Task ExecuteAsyncShouldKeepAnalysisMetricsWhenAllDataAlsoContainsWeatherResult()
    {
        var plugin = new ExportPlugin(NullLogger<ExportPlugin>.Instance);
        var comparison = CreateComparisonResult("moving_average");

        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new { StepId = "weather-1", Description = "天气查询", Data = CreateWeatherResult("北京", "Beijing") },
                    new { StepId = "analysis-1", Description = "分析结果", Data = comparison }
                }
            }
        });

        Assert.True(result.IsSuccess);
        var payload = result.Data!;
        var exportTarget = payload.GetType().GetProperty("exportTarget")!.GetValue(payload)!.ToString()!;
        var filePath = payload.GetType().GetProperty("filePath")!.GetValue(payload)!.ToString()!;
        Assert.Equal("analysis_metrics", exportTarget);

        try
        {
            var csv = await File.ReadAllTextAsync(filePath);
            Assert.DoesNotContain("No data available", csv, StringComparison.Ordinal);
            Assert.Contains("\"analysis_type\"", csv);
            Assert.Contains("\"metric_type\"", csv);
            Assert.Contains("moving_average", csv);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Fact]
    public async Task ExecuteAsyncShouldExportRegionalRankingRows()
    {
        var plugin = new ExportPlugin(NullLogger<ExportPlugin>.Instance);
        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new { StepId = "regional-1", Description = "区域排行", Data = CreateRegionalResult("regional_ranking") }
                }
            }
        });

        Assert.True(result.IsSuccess);
        var payload = result.Data!;
        var exportTarget = payload.GetType().GetProperty("exportTarget")!.GetValue(payload)!.ToString()!;
        var filePath = payload.GetType().GetProperty("filePath")!.GetValue(payload)!.ToString()!;
        Assert.Equal("regional_ranking", exportTarget);

        try
        {
            var csv = await File.ReadAllTextAsync(filePath);
            Assert.DoesNotContain("No data available", csv, StringComparison.Ordinal);
            Assert.Contains("\"region_name\"", csv);
            Assert.Contains("\"subregion_name\"", csv);
            Assert.Contains("\"rank\"", csv);
            Assert.Contains("\"element\"", csv);
            Assert.Contains("\"value\"", csv);
            Assert.Contains("北京市", csv);
            Assert.Contains("朝阳区", csv);
            Assert.Contains("chaoyang", csv);
            Assert.Contains("temperature", csv);
            Assert.Contains("mean", csv);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Fact]
    public async Task ExecuteAsyncShouldPreferRequestedElementForRegionalSnapshotExport()
    {
        var plugin = new ExportPlugin(NullLogger<ExportPlugin>.Instance);
        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new { StepId = "regional-1", Description = "区域快照", Data = CreateRegionalResult("regional_snapshot", includeSecondarySnapshotElement: true) }
                }
            }
        });

        Assert.True(result.IsSuccess);
        var payload = result.Data!;
        var exportTarget = payload.GetType().GetProperty("exportTarget")!.GetValue(payload)!.ToString()!;
        var filePath = payload.GetType().GetProperty("filePath")!.GetValue(payload)!.ToString()!;
        Assert.Equal("regional_snapshot", exportTarget);

        try
        {
            var csv = await File.ReadAllTextAsync(filePath);
            Assert.DoesNotContain("No data available", csv, StringComparison.Ordinal);
            Assert.Contains("\"element\"", csv);
            Assert.Contains("\"value\"", csv);
            Assert.Contains("\"subregion_name\"", csv);
            Assert.Contains("temperature", csv);
            Assert.DoesNotContain("cloud_cover", csv, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    private static WeatherQueryResult CreateWeatherResult(string city, string locationName)
    {
        return new WeatherQueryResult
        {
            Success = true,
            City = city,
            LocationName = locationName,
            Latitude = 39.9042,
            Longitude = 116.4074,
            SourceName = "WeatherAPI",
            RequestedElements = ["temperature"],
            HourlyData =
            [
                new HourlyWeatherData
                {
                    Time = new DateTime(2026, 4, 8, 0, 0, 0),
                    Temperature = 15.2,
                    Humidity = 61,
                    WindSpeed = 8.5,
                    Precipitation = 0.1,
                    WeatherCondition = "Cloudy"
                }
            ]
        };
    }

    private static RegionalWeatherQueryResult CreateRegionalResult(string deliveryMode, bool includeSecondarySnapshotElement = false)
    {
        var startTime = new DateTime(2026, 4, 22, 0, 0, 0);
        var endTime = new DateTime(2026, 4, 23, 0, 0, 0);
        var gridSlices = new List<RegionalGridSlice>
        {
            new()
            {
                ValidTime = startTime.AddHours(12),
                Element = "temperature",
                Unit = "C",
                Cells =
                [
                    new RegionalGridCell
                    {
                        Latitude = 39.92,
                        Longitude = 116.44,
                        Value = 24.6,
                        SubregionName = "朝阳区",
                        SubregionCode = "chaoyang"
                    }
                ]
            }
        };

        if (includeSecondarySnapshotElement)
        {
            gridSlices.Add(new RegionalGridSlice
            {
                ValidTime = startTime.AddHours(18),
                Element = "cloud_cover",
                Unit = "%",
                Cells =
                [
                    new RegionalGridCell
                    {
                        Latitude = 39.92,
                        Longitude = 116.44,
                        Value = 62,
                        SubregionName = "朝阳区",
                        SubregionCode = "chaoyang"
                    }
                ]
            });
        }

        return new RegionalWeatherQueryResult
        {
            Success = true,
            SourceName = "ECMWF Open Data",
            Region = new RegionSelector
            {
                RegionType = "administrative",
                Name = "北京市",
                AdminCode = "beijing"
            },
            TimeType = WeatherTimeType.Forecast,
            StartTime = startTime,
            EndTime = endTime,
            TimeZone = "Asia/Shanghai",
            RequestedInterval = "hourly",
            RequestedTask = new RegionalWeatherTaskRequest
            {
                Region = new RegionSelector
                {
                    RegionType = "administrative",
                    Name = "北京市",
                    AdminCode = "beijing"
                },
                QueryMode = "forecast",
                Granularity = "hourly",
                DeliveryMode = deliveryMode,
                Elements = ["temperature"],
                Processing = new RegionalWeatherProcessingOptions
                {
                    Mode = deliveryMode,
                    IncludeSubregions = true
                }
            },
            RequestedElements = ["temperature"],
            ReturnedElements = ["temperature"],
            Aggregations =
            [
                new RegionalAggregationValue
                {
                    Element = "temperature",
                    Statistic = "mean",
                    Value = 24.6,
                    Unit = "C"
                }
            ],
            SubregionRankings =
            [
                new RegionalSubregionRankingItem
                {
                    Name = "朝阳区",
                    Code = "chaoyang",
                    Element = "temperature",
                    Statistic = "mean",
                    Value = 24.6,
                    Rank = 1
                },
                new RegionalSubregionRankingItem
                {
                    Name = "东城区",
                    Code = "dongcheng",
                    Element = "temperature",
                    Statistic = "mean",
                    Value = 23.8,
                    Rank = 2
                }
            ],
            TimeSeries =
            [
                new RegionalSeriesPoint
                {
                    Time = startTime,
                    Values = new Dictionary<string, double?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["temperature"] = 22.1
                    }
                }
            ],
            GridSlices = gridSlices
        };
    }

    private static WeatherQueryResult CreateProcessedWeatherResult(string city, string locationName, string processingMode, string aggregation)
    {
        return new WeatherQueryResult
        {
            Success = true,
            City = city,
            LocationName = locationName,
            Latitude = 31.2304,
            Longitude = 121.4737,
            SourceName = "Open-Meteo",
            TimeType = WeatherTimeType.Historical,
            StartTime = new DateTime(2026, 4, 8, 0, 0, 0),
            EndTime = new DateTime(2026, 4, 14, 23, 0, 0),
            RequestedElements = ["temperature"],
            RequestedTask = new WeatherTaskRequest
            {
                QueryMode = "historical",
                Granularity = processingMode == "aggregate_weekly" ? "weekly" : "daily",
                Elements = ["temperature"],
                Processing = new WeatherTaskProcessingOptions
                {
                    Mode = processingMode,
                    RequestedAggregation = aggregation
                }
            },
            HourlyData = Enumerable.Range(0, 7 * 24)
                .Select(index => new HourlyWeatherData
                {
                    Time = new DateTime(2026, 4, 8, 0, 0, 0).AddHours(index),
                    Temperature = 10 + (index % 24) * 0.5,
                    Humidity = 60 + (index % 5),
                    WindSpeed = 8 + (index % 4),
                    Precipitation = index % 12 == 0 ? 1.2 : 0,
                    WeatherCondition = "Cloudy"
                })
                .ToList()
        };
    }

    private static WeatherComparisonResult CreateComparisonResult(string analysisType)
    {
        return new WeatherComparisonResult
        {
            ResultType = analysisType == "comparison" ? "weather.compare.series" : $"weather.compare.{analysisType}",
            AnalysisType = analysisType,
            Element = analysisType == "accumulated_precipitation" ? "precipitation" : "temperature",
            ComparedCities = ["北京", "上海"],
            Series =
            [
                new WeatherComparisonSeries
                {
                    City = "北京",
                    LocationName = "Beijing",
                    SourceName = "Open-Meteo",
                    Points =
                    [
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 0, 0, 0), Value = 10.1, HasValue = true, IsInterpolated = false },
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 1, 0, 0), Value = 11.2, HasValue = true, IsInterpolated = analysisType == "interpolation" },
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 2, 0, 0), Value = 14.0, HasValue = true, IsInterpolated = false }
                    ]
                },
                new WeatherComparisonSeries
                {
                    City = "上海",
                    LocationName = "Shanghai",
                    SourceName = "Open-Meteo",
                    Points =
                    [
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 0, 0, 0), Value = 13.4, HasValue = true, IsInterpolated = false },
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 1, 0, 0), Value = 14.1, HasValue = true, IsInterpolated = false },
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 2, 0, 0), Value = 16.2, HasValue = true, IsInterpolated = false }
                    ]
                }
            ],
            Metrics = BuildMetrics(analysisType)
        };
    }

    private static List<WeatherAnalysisMetric> BuildMetrics(string analysisType)
    {
        return analysisType switch
        {
            "period_over_period" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "period_change", Element = "temperature", BaseValue = 10.1, CurrentValue = 14.0, Delta = 3.9, PercentChange = 38.61, Summary = "北京 changed by 3.9 (38.61%) across the queried period." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "period_change", Element = "temperature", BaseValue = 13.4, CurrentValue = 16.2, Delta = 2.8, PercentChange = 20.9, Summary = "上海 changed by 2.8 (20.9%) across the queried period." }
            ],
            "extremes" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "extremes", Element = "temperature", MaxValue = 14.0, MaxTime = new DateTime(2026, 4, 1, 2, 0, 0), MinValue = 10.1, MinTime = new DateTime(2026, 4, 1, 0, 0, 0), Summary = "北京 max 14 at 04-01 02:00, min 10.1 at 04-01 00:00." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "extremes", Element = "temperature", MaxValue = 16.2, MaxTime = new DateTime(2026, 4, 1, 2, 0, 0), MinValue = 13.4, MinTime = new DateTime(2026, 4, 1, 0, 0, 0), Summary = "上海 max 16.2 at 04-01 02:00, min 13.4 at 04-01 00:00." }
            ],
            "interpolation" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "interpolation", Element = "temperature", OriginalPointCount = 2, InterpolatedPointCount = 1, CoverageRate = 100, Summary = "北京 interpolated 1 hourly points and now covers 3/3 points." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "interpolation", Element = "temperature", OriginalPointCount = 3, InterpolatedPointCount = 0, CoverageRate = 100, Summary = "上海 interpolated 0 hourly points and now covers 3/3 points." }
            ],
            "moving_average" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "moving_average", Element = "temperature", WindowSize = 3, AverageValue = 11.77, Summary = "北京 moving average calculated with a 3-point hourly window." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "moving_average", Element = "temperature", WindowSize = 3, AverageValue = 14.57, Summary = "上海 moving average calculated with a 3-point hourly window." }
            ],
            "standard_deviation" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "standard_deviation", Element = "temperature", AverageValue = 11.77, StandardDeviation = 1.6, Variance = 2.57, Summary = "北京 average 11.77, standard deviation 1.6." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "standard_deviation", Element = "temperature", AverageValue = 14.57, StandardDeviation = 1.19, Variance = 1.41, Summary = "上海 average 14.57, standard deviation 1.19." }
            ],
            "threshold_count" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "threshold_count", Element = "temperature", ThresholdValue = 12, ThresholdCount = 2, OriginalPointCount = 3, Summary = "北京 has 2 hourly points at or above 12 temperature." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "threshold_count", Element = "temperature", ThresholdValue = 12, ThresholdCount = 3, OriginalPointCount = 3, Summary = "上海 has 3 hourly points at or above 12 temperature." }
            ],
            "threshold_duration" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "threshold_duration", Element = "temperature", ThresholdValue = 12, ThresholdDurationHours = 2, LongestThresholdDurationHours = 2, OriginalPointCount = 3, Summary = "北京 stayed at or above 12 for 2 hour(s), longest continuous run 2 hour(s)." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "threshold_duration", Element = "temperature", ThresholdValue = 12, ThresholdDurationHours = 3, LongestThresholdDurationHours = 3, OriginalPointCount = 3, Summary = "上海 stayed at or above 12 for 3 hour(s), longest continuous run 3 hour(s)." }
            ],
            "trend" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "trend", Element = "temperature", BaseValue = 10.1, CurrentValue = 14.0, TrendSlope = 1.95, ChangeRate = 1.95, Summary = "北京 trend slope 1.95 per hour, average change rate 1.95." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "trend", Element = "temperature", BaseValue = 13.4, CurrentValue = 16.2, TrendSlope = 1.4, ChangeRate = 1.4, Summary = "上海 trend slope 1.4 per hour, average change rate 1.4." }
            ],
            "correlation" =>
            [
                new WeatherAnalysisMetric { City = "北京", ComparedWith = "上海", MetricType = "correlation", Element = "temperature", CorrelationCoefficient = 0.98, OriginalPointCount = 3, Summary = "北京 and 上海 correlation coefficient is 0.98 across 3 aligned points." },
                new WeatherAnalysisMetric { City = "上海", ComparedWith = "北京", MetricType = "correlation", Element = "temperature", CorrelationCoefficient = 0.98, OriginalPointCount = 3, Summary = "上海 and 北京 correlation coefficient is 0.98 across 3 aligned points." }
            ],
            "percentile" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "percentile", Element = "temperature", Percentile25 = 10.65, Percentile50 = 11.2, Percentile75 = 12.6, Percentile90 = 13.44, Summary = "北京 percentiles: p25 10.65, p50 11.2, p75 12.6, p90 13.44." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "percentile", Element = "temperature", Percentile25 = 13.75, Percentile50 = 14.1, Percentile75 = 15.15, Percentile90 = 15.78, Summary = "上海 percentiles: p25 13.75, p50 14.1, p75 15.15, p90 15.78." }
            ],
            "anomaly" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "anomaly", Element = "temperature", AverageValue = 11.77, CurrentValue = 14.0, AnomalyValue = 2.23, Summary = "北京 latest 14 vs mean 11.77, anomaly 2.23." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "anomaly", Element = "temperature", AverageValue = 14.57, CurrentValue = 16.2, AnomalyValue = 1.63, Summary = "上海 latest 16.2 vs mean 14.57, anomaly 1.63." }
            ],
            "accumulated_precipitation" =>
            [
                new WeatherAnalysisMetric { City = "北京", MetricType = "accumulated_precipitation", Element = "precipitation", AccumulatedValue = 6.0, OriginalPointCount = 3, Summary = "北京 accumulated 6 precipitation across 3 points." },
                new WeatherAnalysisMetric { City = "上海", MetricType = "accumulated_precipitation", Element = "precipitation", AccumulatedValue = 6.0, OriginalPointCount = 3, Summary = "上海 accumulated 6 precipitation across 3 points." }
            ],
            _ => []
        };
    }
}
