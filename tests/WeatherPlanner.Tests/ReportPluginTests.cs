using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.Plugins;

namespace WeatherPlanner.Tests;

public class ReportPluginTests
{
    [Fact]
    public async Task ExecuteAsyncShouldBuildComparisonReportFromMultipleWeatherResults()
    {
        var plugin = new ReportPlugin(NullLogger<ReportPlugin>.Instance);
        var context = new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new
                    {
                        StepId = "step-1",
                        Description = "查询北京天气",
                        Data = CreateWeatherResult("北京", "Beijing", 12, 18, 10),
                        Summary = "北京天气",
                        RawDataRef = "weather://step/1"
                    },
                    new
                    {
                        StepId = "step-2",
                        Description = "查询上海天气",
                        Data = CreateWeatherResult("上海", "Shanghai", 10, 24, 14),
                        Summary = "上海天气",
                        RawDataRef = "weather://step/2"
                    }
                }
            }
        };

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherReportResult>(result.Data);
        Assert.Equal("weather.compare", payload.ReportType);
        Assert.Equal(2, payload.Comparisons.Count);
        Assert.Contains("Highest temperature", payload.Summary);
        Assert.Contains("北京", payload.Narrative);
        Assert.Contains("上海", payload.Narrative);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildPeriodOverPeriodReportFromComparisonMetrics()
    {
        var plugin = new ReportPlugin(NullLogger<ReportPlugin>.Instance);
        var context = new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new
                    {
                        StepId = "compare-step",
                        Description = "环比分析",
                        Data = CreateComparisonResult("period_over_period"),
                        Summary = "环比分析完成",
                        RawDataRef = "compare://step/1"
                    }
                }
            }
        };

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherReportResult>(result.Data);
        Assert.Equal("weather.analysis.period_over_period", payload.ReportType);
        Assert.Equal("period_over_period", payload.AnalysisType);
        Assert.Equal("temperature", payload.Element);
        Assert.Equal(2, payload.Metrics.Count);
        Assert.Contains("changed by", payload.Narrative);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildExtremesReportFromComparisonMetrics()
    {
        var plugin = new ReportPlugin(NullLogger<ReportPlugin>.Instance);
        var context = new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new
                    {
                        StepId = "compare-step",
                        Description = "极值分析",
                        Data = CreateComparisonResult("extremes"),
                        Summary = "极值分析完成",
                        RawDataRef = "compare://step/2"
                    }
                }
            }
        };

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherReportResult>(result.Data);
        Assert.Equal("weather.analysis.extremes", payload.ReportType);
        Assert.Equal("extremes", payload.AnalysisType);
        Assert.Contains(payload.Metrics, metric => metric.City == "上海" && metric.MaxValue == 20d);
        Assert.Contains("max", payload.Narrative);
    }

    private static WeatherQueryResult CreateWeatherResult(string city, string locationName, double average, double maximum, double minimum)
    {
        return new WeatherQueryResult
        {
            Success = true,
            SourceName = "WeatherAPI",
            City = city,
            LocationName = locationName,
            TimeType = WeatherTimeType.Forecast,
            ReturnedPointCount = 3,
            HourlyData =
            [
                new HourlyWeatherData { Time = DateTime.UtcNow, Temperature = minimum },
                new HourlyWeatherData { Time = DateTime.UtcNow.AddHours(1), Temperature = average },
                new HourlyWeatherData { Time = DateTime.UtcNow.AddHours(2), Temperature = maximum }
            ],
            Summary = $"{locationName} weather summary"
        };
    }

    private static WeatherComparisonResult CreateComparisonResult(string analysisType)
    {
        return new WeatherComparisonResult
        {
            ResultType = analysisType == "extremes" ? "weather.compare.extremes" : "weather.compare.period_over_period",
            AnalysisType = analysisType,
            Element = "temperature",
            Summary = analysisType == "extremes"
                ? "Calculated extremes for 2 cities using temperature."
                : "Calculated period-over-period change for 2 cities using temperature.",
            Series =
            [
                new WeatherComparisonSeries
                {
                    City = "北京",
                    LocationName = "北京",
                    SourceName = "Open-Meteo",
                    Points =
                    [
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 0, 0, 0), Value = 10, HasValue = true },
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 1, 0, 0), Value = 12, HasValue = true },
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 2, 0, 0), Value = 14, HasValue = true }
                    ]
                },
                new WeatherComparisonSeries
                {
                    City = "上海",
                    LocationName = "上海",
                    SourceName = "Open-Meteo",
                    Points =
                    [
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 0, 0, 0), Value = 16, HasValue = true },
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 1, 0, 0), Value = 18, HasValue = true },
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 2, 0, 0), Value = 20, HasValue = true }
                    ]
                }
            ],
            Metrics = analysisType == "extremes"
                ?
                [
                    new WeatherAnalysisMetric
                    {
                        City = "北京",
                        MetricType = "extremes",
                        Element = "temperature",
                        MaxValue = 14,
                        MaxTime = new DateTime(2026, 4, 1, 2, 0, 0),
                        MinValue = 10,
                        MinTime = new DateTime(2026, 4, 1, 0, 0, 0),
                        Summary = "北京 max 14 at 04-01 02:00, min 10 at 04-01 00:00."
                    },
                    new WeatherAnalysisMetric
                    {
                        City = "上海",
                        MetricType = "extremes",
                        Element = "temperature",
                        MaxValue = 20,
                        MaxTime = new DateTime(2026, 4, 1, 2, 0, 0),
                        MinValue = 16,
                        MinTime = new DateTime(2026, 4, 1, 0, 0, 0),
                        Summary = "上海 max 20 at 04-01 02:00, min 16 at 04-01 00:00."
                    }
                ]
                :
                [
                    new WeatherAnalysisMetric
                    {
                        City = "北京",
                        MetricType = "period_change",
                        Element = "temperature",
                        BaseValue = 10,
                        CurrentValue = 14,
                        Delta = 4,
                        PercentChange = 40,
                        Summary = "北京 changed by 4 (40%) across the queried period."
                    },
                    new WeatherAnalysisMetric
                    {
                        City = "上海",
                        MetricType = "period_change",
                        Element = "temperature",
                        BaseValue = 16,
                        CurrentValue = 20,
                        Delta = 4,
                        PercentChange = 25,
                        Summary = "上海 changed by 4 (25%) across the queried period."
                    }
                ]
        };
    }
}
