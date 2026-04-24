using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.DataSources;
using WeatherPlanner.Plugins;

namespace WeatherPlanner.Tests;

public class ChartPluginTests
{
    [Fact]
    public async Task ExecuteAsyncShouldGenerateLineChartArtifactAndVisualization()
    {
        var plugin = new ChartPlugin(NullLogger<ChartPlugin>.Instance);
        var comparison = CreateComparisonResult();

        var context = new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["data"] = comparison
            }
        };

        var result = await plugin.ExecuteAsync(context);

        try
        {
            Assert.True(result.IsSuccess);
            var payload = Assert.IsType<WeatherChartResult>(result.Data);
            Assert.EndsWith(".png", payload.FilePath, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(payload.FilePath));
            Assert.NotEmpty(result.Artifacts);
            var visualization = Assert.Single(result.Visualizations);
            Assert.Equal("line_chart", visualization.Type);
            Assert.Equal("time", visualization.Spec.Encoding.X);
            Assert.Equal("temperature", visualization.Spec.Encoding.Y);
        }
        finally
        {
            if (result.Data is WeatherChartResult chart && File.Exists(chart.FilePath))
            {
                File.Delete(chart.FilePath);
            }
        }
    }

    [Fact]
    public async Task ExecuteAsyncShouldGeneratePieVisualizationForAggregatedMetrics()
    {
        var plugin = new ChartPlugin(NullLogger<ChartPlugin>.Instance);
        var comparison = CreateComparisonResult();
        comparison.AnalysisType = "accumulated_precipitation";
        comparison.Metrics =
        [
            new WeatherAnalysisMetric { City = "北京", Element = "precipitation", AccumulatedValue = 6d, Summary = "北京累计降水 6mm" },
            new WeatherAnalysisMetric { City = "上海", Element = "precipitation", AccumulatedValue = 12d, Summary = "上海累计降水 12mm" }
        ];

        var context = new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["data"] = comparison,
                ["chartType"] = "pie_chart"
            }
        };

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Artifacts);
        var visualization = Assert.Single(result.Visualizations);
        Assert.Equal("pie_chart", visualization.Type);
        Assert.Equal(2, visualization.Spec.Dataset.Rows.Count);
    }

    [Fact]
    public async Task ExecuteAsyncShouldGenerateGaugeCardsForWeatherResult()
    {
        var plugin = new ChartPlugin(NullLogger<ChartPlugin>.Instance);
        var context = new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["data"] = CreateWeatherResult(),
                ["chartType"] = "gauge_card"
            }
        };

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Artifacts);
        Assert.True(result.Visualizations.Count >= 1);
        Assert.All(result.Visualizations, visualization => Assert.Equal("gauge_card", visualization.Type));
    }

    [Fact]
    public async Task ExecuteAsyncShouldPreferLatestWeatherResultFromAllDataForLineChart()
    {
        var plugin = new ChartPlugin(NullLogger<ChartPlugin>.Instance);
        var hourly = CreateWeatherResult();
        hourly.City = "旧小时结果";
        hourly.LocationName = "旧小时结果";
        hourly.HourlyData =
        [
            new HourlyWeatherData { Time = new DateTime(2026, 4, 1, 0, 0, 0), Temperature = 10 },
            new HourlyWeatherData { Time = new DateTime(2026, 4, 1, 1, 0, 0), Temperature = 12 }
        ];

        var daily = CreateWeatherResult();
        daily.City = "新日级结果";
        daily.LocationName = "新日级结果";
        daily.HourlyData =
        [
            new HourlyWeatherData { Time = new DateTime(2026, 4, 1, 0, 0, 0), Temperature = 11 },
            new HourlyWeatherData { Time = new DateTime(2026, 4, 2, 0, 0, 0), Temperature = 13 }
        ];

        var context = new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new PluginDataEnvelope { Data = hourly },
                    new PluginDataEnvelope { Data = daily }
                }
            }
        };

        var result = await plugin.ExecuteAsync(context);

        try
        {
            Assert.True(result.IsSuccess);
            var chart = Assert.IsType<WeatherChartResult>(result.Data);
            Assert.EndsWith(".png", chart.FilePath, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(chart.FilePath));
            var artifact = Assert.Single(result.Artifacts);
            Assert.Contains("chart", artifact.Label, StringComparison.OrdinalIgnoreCase);
            var visualization = Assert.Single(result.Visualizations);
            Assert.Equal("line_chart", visualization.Type);
            var rows = visualization.Spec.Dataset.Rows;
            Assert.Equal(2, rows.Count);
            Assert.All(rows, row => Assert.Equal("新日级结果", row["city"]));
        }
        finally
        {
            if (result.Data is WeatherChartResult chart && File.Exists(chart.FilePath))
            {
                File.Delete(chart.FilePath);
            }
        }
    }

    [Fact]
    public async Task ExecuteAsyncShouldInferMetricFromWeatherResultWhenFollowUpOmitsMetric()
    {
        var plugin = new ChartPlugin(NullLogger<ChartPlugin>.Instance);
        var weatherResult = CreateWeatherResult();
        weatherResult.City = "上海";
        weatherResult.LocationName = "上海";
        weatherResult.RequestedElements = ["precipitation"];
        weatherResult.HourlyData =
        [
            new HourlyWeatherData
            {
                Time = new DateTime(2026, 4, 1, 0, 0, 0),
                Temperature = 22,
                Precipitation = 1.5
            },
            new HourlyWeatherData
            {
                Time = new DateTime(2026, 4, 1, 1, 0, 0),
                Temperature = 23,
                Precipitation = 0.8
            }
        ];

        var context = new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["data"] = weatherResult
            }
        };

        var result = await plugin.ExecuteAsync(context);

        try
        {
            Assert.True(result.IsSuccess);
            var visualization = Assert.Single(result.Visualizations);
            Assert.Equal("precipitation", visualization.Spec.Encoding.Y);
            Assert.All(visualization.Spec.Dataset.Rows, row => Assert.True(row.ContainsKey("precipitation")));
            Assert.All(visualization.Spec.Dataset.Rows, row => Assert.False(row.ContainsKey("temperature")));
        }
        finally
        {
            if (result.Data is WeatherChartResult chart && File.Exists(chart.FilePath))
            {
                File.Delete(chart.FilePath);
            }
        }
    }

    private static WeatherComparisonResult CreateComparisonResult()
    {
        return new WeatherComparisonResult
        {
            Element = "temperature",
            ComparedCities = ["北京", "上海"],
            AnalysisType = "comparison",
            TimeRange = new WeatherRangeMetadata
            {
                StartTime = new DateTime(2026, 4, 1, 0, 0, 0),
                EndTime = new DateTime(2026, 4, 1, 1, 0, 0)
            },
            Series =
            [
                new WeatherComparisonSeries
                {
                    City = "北京",
                    SourceName = "Open-Meteo",
                    Points =
                    [
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 0, 0, 0), Value = 10, HasValue = true },
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 1, 0, 0), Value = 12, HasValue = true }
                    ]
                },
                new WeatherComparisonSeries
                {
                    City = "上海",
                    SourceName = "Open-Meteo",
                    Points =
                    [
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 0, 0, 0), Value = 16, HasValue = true },
                        new WeatherComparisonPoint { Time = new DateTime(2026, 4, 1, 1, 0, 0), Value = 18, HasValue = true }
                    ]
                }
            ]
        };
    }

    private static WeatherQueryResult CreateWeatherResult()
    {
        return new WeatherQueryResult
        {
            Success = true,
            City = "北京",
            LocationName = "北京",
            SourceName = "Open-Meteo",
            StartTime = new DateTime(2026, 4, 1, 0, 0, 0),
            EndTime = new DateTime(2026, 4, 1, 0, 0, 0),
            TimeZone = "Asia/Shanghai",
            HourlyData =
            [
                new HourlyWeatherData
                {
                    Time = new DateTime(2026, 4, 1, 0, 0, 0),
                    Temperature = 18.5,
                    WindSpeed = 5.2
                }
            ]
        };
    }

    private sealed class PluginDataEnvelope
    {
        public object? Data { get; set; }
    }
}
