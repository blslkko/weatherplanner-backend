using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.DataSources;
using WeatherPlanner.Plugins;

namespace WeatherPlanner.Tests;

public class ComparePluginTests
{
    [Fact]
    public async Task ExecuteAsyncShouldBuildHourlyComparisonSeries()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("comparison");

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("comparison", payload.AnalysisType);
        Assert.Equal("temperature", payload.Element);
        Assert.Equal(2, payload.Series.Count);
        Assert.Equal(3, payload.Series[0].Points.Count);
        Assert.Contains("Compared 2 cities", payload.Summary);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildPeriodOverPeriodMetrics()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("period_over_period");

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.period_over_period", payload.ResultType);
        Assert.Equal("period_over_period", payload.AnalysisType);
        Assert.All(payload.Metrics, metric => Assert.Equal("period_change", metric.MetricType));
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.Delta == 4d);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildExtremesMetrics()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("extremes");

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.extremes", payload.ResultType);
        Assert.Equal("extremes", payload.AnalysisType);
        Assert.All(payload.Metrics, metric => Assert.Equal("extremes", metric.MetricType));
        Assert.Contains(payload.Metrics, metric => metric.City == "上海" && metric.MaxValue == 20d && metric.MinValue == 16d);
    }

    [Fact]
    public async Task ExecuteAsyncShouldInterpolateMissingHourlyPoints()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new { StepId = "step-1", Description = "查询北京上周天气", Data = CreateWeatherResultWithGap("北京", 10, null, 14) },
                    new { StepId = "step-2", Description = "查询上海上周天气", Data = CreateWeatherResultWithGap("上海", 16, 18, 20) }
                },
                ["comparisonElements"] = new[] { "temperature" },
                ["analysisType"] = "interpolation"
            }
        };

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.interpolation", payload.ResultType);
        Assert.Equal("interpolation", payload.AnalysisType);
        var beijingPoint = payload.Series.Single(series => series.City == "北京").Points[1];
        Assert.True(beijingPoint.HasValue);
        Assert.True(beijingPoint.IsInterpolated);
        Assert.Equal(12d, beijingPoint.Value);
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.InterpolatedPointCount == 1);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildMovingAverageSeries()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("moving_average");

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.moving_average", payload.ResultType);
        Assert.Equal("moving_average", payload.AnalysisType);
        Assert.All(payload.Metrics, metric => Assert.Equal("moving_average", metric.MetricType));
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.WindowSize == 3);
        Assert.Equal(12d, payload.Series.Single(series => series.City == "北京").Points[2].Value);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildStandardDeviationMetrics()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("standard_deviation");

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.standard_deviation", payload.ResultType);
        Assert.Equal("standard_deviation", payload.AnalysisType);
        Assert.All(payload.Metrics, metric => Assert.Equal("standard_deviation", metric.MetricType));
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.StandardDeviation > 1.6 && metric.StandardDeviation < 1.64);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildThresholdCountMetrics()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("threshold_count", 12d);

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.threshold_count", payload.ResultType);
        Assert.Equal("threshold_count", payload.AnalysisType);
        Assert.All(payload.Metrics, metric => Assert.Equal("threshold_count", metric.MetricType));
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.ThresholdCount == 2 && metric.ThresholdValue == 12d);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildThresholdDurationMetrics()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("threshold_duration", 12d);

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.threshold_duration", payload.ResultType);
        Assert.Equal("threshold_duration", payload.AnalysisType);
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.ThresholdDurationHours == 2 && metric.LongestThresholdDurationHours == 2);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildTrendMetrics()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("trend");

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.trend", payload.ResultType);
        Assert.Equal("trend", payload.AnalysisType);
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.TrendSlope == 2d && metric.ChangeRate == 2d);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildCorrelationMetrics()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("correlation");

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.correlation", payload.ResultType);
        Assert.Equal("correlation", payload.AnalysisType);
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.ComparedWith == "上海" && metric.CorrelationCoefficient.HasValue);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildPercentileMetrics()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("percentile");

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.percentile", payload.ResultType);
        Assert.Equal("percentile", payload.AnalysisType);
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.Percentile50 == 12d);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildAnomalyMetrics()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("anomaly");

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.anomaly", payload.ResultType);
        Assert.Equal("anomaly", payload.AnalysisType);
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.AnomalyValue == 2d);
    }

    [Fact]
    public async Task ExecuteAsyncShouldBuildAccumulatedPrecipitationMetrics()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = CreateContext("accumulated_precipitation", comparisonElement: "precipitation");

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("weather.compare.accumulated_precipitation", payload.ResultType);
        Assert.Equal("accumulated_precipitation", payload.AnalysisType);
        Assert.All(payload.Metrics, metric => Assert.Equal("precipitation", metric.Element));
        Assert.Contains(payload.Metrics, metric => metric.City == "北京" && metric.AccumulatedValue == 6d);
    }

    [Fact]
    public async Task ExecuteAsyncShouldInferComparisonElementFromWeatherResultsWhenFollowUpOmitsElement()
    {
        var plugin = new ComparePlugin(NullLogger<ComparePlugin>.Instance);
        var context = new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["allData"] = new object[]
                {
                    new { StepId = "step-1", Description = "查询北京降水", Data = CreatePrecipitationWeatherResult("北京", 1d, 2d, 3d) },
                    new { StepId = "step-2", Description = "查询上海降水", Data = CreatePrecipitationWeatherResult("上海", 0.5d, 1.5d, 2.5d) }
                },
                ["analysisType"] = "comparison"
            }
        };

        var result = await plugin.ExecuteAsync(context);

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherComparisonResult>(result.Data);
        Assert.Equal("precipitation", payload.Element);
        Assert.All(payload.Series.SelectMany(static series => series.Points), point => Assert.True(point.Value.HasValue));
    }

    private static PluginContext CreateContext(string analysisType, double? thresholdValue = null, string comparisonElement = "temperature")
    {
        var parameters = new Dictionary<string, object>
        {
            ["allData"] = new object[]
            {
                new { StepId = "step-1", Description = "查询北京天气", Data = CreateWeatherResult("北京", 10, 12, 14) },
                new { StepId = "step-2", Description = "查询上海天气", Data = CreateWeatherResult("上海", 16, 18, 20) }
            },
            ["comparisonElements"] = new[] { comparisonElement },
            ["analysisType"] = analysisType
        };

        if (thresholdValue.HasValue)
        {
            parameters["thresholdValue"] = thresholdValue.Value;
        }

        return new PluginContext
        {
            Parameters = parameters
        };
    }

    private static WeatherQueryResult CreateWeatherResult(string city, double first, double second, double third)
    {
        var start = new DateTime(2026, 4, 1, 0, 0, 0);
        return new WeatherQueryResult
        {
            Success = true,
            City = city,
            LocationName = city,
            SourceName = "Open-Meteo",
            HourlyData =
            [
                new HourlyWeatherData { Time = start, Temperature = first, Precipitation = 1d },
                new HourlyWeatherData { Time = start.AddHours(1), Temperature = second, Precipitation = 2d },
                new HourlyWeatherData { Time = start.AddHours(2), Temperature = third, Precipitation = 3d }
            ]
        };
    }

    private static WeatherQueryResult CreateWeatherResultWithGap(string city, double? first, double? second, double? third)
    {
        var start = new DateTime(2026, 4, 1, 0, 0, 0);
        return new WeatherQueryResult
        {
            Success = true,
            City = city,
            LocationName = city,
            SourceName = "Open-Meteo",
            HourlyData =
            [
                new HourlyWeatherData { Time = start, Temperature = first },
                new HourlyWeatherData { Time = start.AddHours(1), Temperature = second },
                new HourlyWeatherData { Time = start.AddHours(2), Temperature = third }
            ]
        };
    }

    private static WeatherQueryResult CreatePrecipitationWeatherResult(string city, double first, double second, double third)
    {
        var start = new DateTime(2026, 4, 1, 0, 0, 0);
        return new WeatherQueryResult
        {
            Success = true,
            City = city,
            LocationName = city,
            SourceName = "Open-Meteo",
            RequestedElements = ["precipitation"],
            HourlyData =
            [
                new HourlyWeatherData { Time = start, Temperature = 10, Precipitation = first },
                new HourlyWeatherData { Time = start.AddHours(1), Temperature = 11, Precipitation = second },
                new HourlyWeatherData { Time = start.AddHours(2), Temperature = 12, Precipitation = third }
            ]
        };
    }
}
