using System.Text;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Plugins;

public class ReportPlugin : BasePlugin
{
    public ReportPlugin(ILogger<ReportPlugin>? logger = null) : base(logger)
    {
    }

    public override string Name => "ReportPlugin";
    public override string Description => "Weather comparison and report plugin - summarizes weather query or analysis results into a report";
    public override PluginCapabilityDescriptor Capability => new()
    {
        PluginName = Name,
        DisplayName = "报告生成",
        Category = PluginCategory.Report,
        Summary = "把天气查询或分析结果总结成可交付报告。",
        UserFacingCapabilities =
        [
            "支持天气结果汇总报告",
            "支持分析类报告和对比类报告",
            "支持把报告纳入交付结构和结果包"
        ]
    };

    public override Task<PluginResult> ExecuteAsync(PluginContext context)
    {
        try
        {
            var comparisonResult = ExtractComparisonResult(context);
            if (comparisonResult != null)
            {
                var comparisonReport = BuildAnalysisReport(comparisonResult);
                return Task.FromResult(Success(comparisonReport, comparisonReport.Summary));
            }

            var weatherResults = ExtractWeatherResults(context);
            if (weatherResults.Count == 0)
            {
                return Task.FromResult(Failure("No weather results available for report generation"));
            }

            var report = BuildWeatherReport(weatherResults);
            return Task.FromResult(Success(report, report.Summary));
        }
        catch (Exception ex)
        {
            Logger?.LogError(ex, "Report generation failed");
            return Task.FromResult(Failure($"Report generation failed: {ex.Message}"));
        }
    }

    private static WeatherReportResult BuildWeatherReport(IReadOnlyList<WeatherQueryResult> weatherResults)
    {
        var comparisons = weatherResults.Select(result =>
        {
            var averageTemperature = result.HourlyData.Count > 0
                ? result.HourlyData.Where(static item => item.Temperature.HasValue).Select(item => item.Temperature!.Value).DefaultIfEmpty().Average()
                : result.DailyData.Where(static item => item.TemperatureAvg.HasValue).Select(item => item.TemperatureAvg!.Value).DefaultIfEmpty().Average();

            var maxTemperature = result.HourlyData.Count > 0
                ? result.HourlyData.Where(static item => item.Temperature.HasValue).Select(item => item.Temperature!.Value).DefaultIfEmpty().Max()
                : result.DailyData.Where(static item => item.TemperatureMax.HasValue).Select(item => item.TemperatureMax!.Value).DefaultIfEmpty().Max();

            var minTemperature = result.HourlyData.Count > 0
                ? result.HourlyData.Where(static item => item.Temperature.HasValue).Select(item => item.Temperature!.Value).DefaultIfEmpty().Min()
                : result.DailyData.Where(static item => item.TemperatureMin.HasValue).Select(item => item.TemperatureMin!.Value).DefaultIfEmpty().Min();

            return new WeatherComparisonItem
            {
                City = result.City,
                LocationName = result.LocationName,
                SourceName = result.SourceName,
                QueryMode = result.TimeType.ToString(),
                ReturnedPointCount = result.ReturnedPointCount,
                AverageTemperature = Math.Round(averageTemperature, 1),
                MaximumTemperature = Math.Round(maxTemperature, 1),
                MinimumTemperature = Math.Round(minTemperature, 1),
                Summary = result.Summary ?? $"{result.LocationName} weather summary"
            };
        }).ToList();

        var hottest = comparisons.OrderByDescending(static item => item.MaximumTemperature).First();
        var coldest = comparisons.OrderBy(static item => item.MinimumTemperature).First();

        var summaryBuilder = new StringBuilder();
        summaryBuilder.Append($"Compared {comparisons.Count} weather results. ");
        summaryBuilder.Append($"Highest temperature: {hottest.City} {hottest.MaximumTemperature:0.#}C. ");
        summaryBuilder.Append($"Lowest temperature: {coldest.City} {coldest.MinimumTemperature:0.#}C.");

        return new WeatherReportResult
        {
            ReportType = "weather.compare",
            GeneratedAt = DateTime.UtcNow,
            Comparisons = comparisons,
            Summary = summaryBuilder.ToString(),
            Narrative = string.Join(Environment.NewLine, comparisons.Select(static item =>
                $"{item.City}: avg {item.AverageTemperature:0.#}C, max {item.MaximumTemperature:0.#}C, min {item.MinimumTemperature:0.#}C, source {item.SourceName}."))
        };
    }

    private static WeatherReportResult BuildAnalysisReport(WeatherComparisonResult comparisonResult)
    {
        var reportType = comparisonResult.AnalysisType switch
        {
            "period_over_period" => "weather.analysis.period_over_period",
            "extremes" => "weather.analysis.extremes",
            "interpolation" => "weather.analysis.interpolation",
            "moving_average" => "weather.analysis.moving_average",
            "standard_deviation" => "weather.analysis.standard_deviation",
            "threshold_count" => "weather.analysis.threshold_count",
            "threshold_duration" => "weather.analysis.threshold_duration",
            "trend" => "weather.analysis.trend",
            "correlation" => "weather.analysis.correlation",
            "percentile" => "weather.analysis.percentile",
            "anomaly" => "weather.analysis.anomaly",
            "accumulated_precipitation" => "weather.analysis.accumulated_precipitation",
            _ => "weather.compare"
        };

        var narrativeLines = new List<string>();
        if (comparisonResult.Metrics.Count > 0)
        {
            narrativeLines.AddRange(comparisonResult.Metrics.Select(static metric => metric.Summary));
        }
        else
        {
            narrativeLines.AddRange(comparisonResult.Series.Select(series =>
                $"{series.City}: {series.Points.Count(point => point.HasValue)} valid hourly points for {comparisonResult.Element}."));
        }

        var comparisons = BuildComparisonItems(comparisonResult);

        return new WeatherReportResult
        {
            ReportType = reportType,
            GeneratedAt = DateTime.UtcNow,
            Comparisons = comparisons,
            Summary = comparisonResult.Summary,
            Narrative = string.Join(Environment.NewLine, narrativeLines),
            AnalysisType = comparisonResult.AnalysisType,
            Element = comparisonResult.Element,
            Metrics = comparisonResult.Metrics
        };
    }

    private static List<WeatherComparisonItem> BuildComparisonItems(WeatherComparisonResult comparisonResult)
    {
        var items = new List<WeatherComparisonItem>();
        foreach (var series in comparisonResult.Series)
        {
            var values = series.Points.Where(static point => point.HasValue && point.Value.HasValue).Select(static point => point.Value!.Value).ToList();
            var metric = comparisonResult.Metrics.FirstOrDefault(item => string.Equals(item.City, series.City, StringComparison.OrdinalIgnoreCase));
            items.Add(new WeatherComparisonItem
            {
                City = series.City,
                LocationName = series.LocationName,
                SourceName = series.SourceName,
                QueryMode = comparisonResult.AnalysisType,
                ReturnedPointCount = series.Points.Count(static point => point.HasValue),
                AverageTemperature = values.Count > 0 ? Math.Round(values.Average(), 1) : 0,
                MaximumTemperature = metric?.MaxValue ?? (values.Count > 0 ? Math.Round(values.Max(), 1) : 0),
                MinimumTemperature = metric?.MinValue ?? (values.Count > 0 ? Math.Round(values.Min(), 1) : 0),
                Summary = metric?.Summary ?? $"{series.City} analysis summary"
            });
        }

        return items;
    }

    private static WeatherComparisonResult? ExtractComparisonResult(PluginContext context)
    {
        if (context.Parameters.TryGetValue("allData", out var allData) && allData is Array dataArray)
        {
            foreach (var item in dataArray)
            {
                var dataProperty = item?.GetType().GetProperty("Data");
                var value = dataProperty?.GetValue(item);
                if (value is WeatherComparisonResult comparisonResult)
                {
                    return comparisonResult;
                }
            }
        }

        return context.Parameters.TryGetValue("data", out var data) ? data as WeatherComparisonResult : null;
    }

    private static List<WeatherQueryResult> ExtractWeatherResults(PluginContext context)
    {
        var results = new List<WeatherQueryResult>();

        if (context.Parameters.TryGetValue("allData", out var allData) && allData is Array dataArray)
        {
            foreach (var item in dataArray)
            {
                var dataProperty = item?.GetType().GetProperty("Data");
                var value = dataProperty?.GetValue(item);
                if (value is WeatherQueryResult weatherResult)
                {
                    results.Add(weatherResult);
                }
            }
        }

        if (results.Count == 0 && context.Parameters.TryGetValue("data", out var data) && data is WeatherQueryResult singleWeatherResult)
        {
            results.Add(singleWeatherResult);
        }

        return results;
    }
}

public class WeatherReportResult
{
    public string ReportType { get; set; } = string.Empty;
    public DateTime GeneratedAt { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string Narrative { get; set; } = string.Empty;
    public string? AnalysisType { get; set; }
    public string? Element { get; set; }
    public List<WeatherAnalysisMetric> Metrics { get; set; } = [];
    public List<WeatherComparisonItem> Comparisons { get; set; } = [];
}

public class WeatherComparisonItem
{
    public string City { get; set; } = string.Empty;
    public string LocationName { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public string QueryMode { get; set; } = string.Empty;
    public int ReturnedPointCount { get; set; }
    public double AverageTemperature { get; set; }
    public double MaximumTemperature { get; set; }
    public double MinimumTemperature { get; set; }
    public string Summary { get; set; } = string.Empty;
}
