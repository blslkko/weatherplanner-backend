using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Plugins;

public class ComparePlugin : BasePlugin
{
    public ComparePlugin(ILogger<ComparePlugin>? logger = null) : base(logger)
    {
    }

    public override string Name => "ComparePlugin";
    public override string Description => "Weather analysis plugin - dispatches multi-dataset comparison and advanced analysis";
    public override PluginCapabilityDescriptor Capability => new()
    {
        PluginName = Name,
        DisplayName = "多数据集对比",
        Category = PluginCategory.Analysis,
        Summary = "对多个城市或多个结果集做对比和高级分析。",
        UserFacingCapabilities =
        [
            "支持多城市天气对比",
            "支持相关性、趋势、极值和对比分析",
            "支持生成用于图表和报告的对比结果"
        ]
    };

    public override Task<PluginResult> ExecuteAsync(PluginContext context)
    {
        try
        {
            var weatherResults = ExtractWeatherResults(context);
            if (weatherResults.Count < 2)
            {
                return Task.FromResult(Failure("At least two weather results are required for comparison."));
            }

            var element = ResolveComparisonElement(context, weatherResults);
            var analysisType = ResolveAnalysisType(context);
            var comparison = analysisType switch
            {
                "period_over_period" => BuildPeriodOverPeriod(weatherResults, element),
                "extremes" => BuildExtremes(weatherResults, element),
                "interpolation" => BuildInterpolation(weatherResults, element),
                "moving_average" => BuildMovingAverage(weatherResults, element),
                "standard_deviation" => BuildStandardDeviation(weatherResults, element),
                "threshold_count" => BuildThresholdCount(weatherResults, element, ResolveThresholdValue(context, element)),
                "threshold_duration" => BuildThresholdDuration(weatherResults, element, ResolveThresholdValue(context, element)),
                "trend" => BuildTrend(weatherResults, element),
                "correlation" => BuildCorrelation(weatherResults, element),
                "percentile" => BuildPercentile(weatherResults, element),
                "anomaly" => BuildAnomaly(weatherResults, element),
                "accumulated_precipitation" => BuildAccumulatedPrecipitation(weatherResults, element),
                _ => BuildComparison(weatherResults, element)
            };

            return Task.FromResult(Success(comparison, comparison.Summary));
        }
        catch (Exception ex)
        {
            Logger?.LogError(ex, "Weather comparison failed");
            return Task.FromResult(Failure($"Weather comparison failed: {ex.Message}"));
        }
    }

    private static WeatherComparisonResult BuildComparison(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var allTimes = weatherResults
            .SelectMany(static result => result.HourlyData.Select(item => item.Time))
            .Distinct()
            .OrderBy(static time => time)
            .ToList();

        var series = BuildSeries(weatherResults, allTimes, element);
        var coverage = BuildCoverage(series);

        return new WeatherComparisonResult
        {
            ResultType = "weather.compare.series",
            AnalysisType = "comparison",
            Element = element,
            Granularity = "hourly",
            ComparedCities = weatherResults.Select(static item => item.City).ToList(),
            TimeRange = new WeatherRangeMetadata
            {
                StartTime = allTimes.FirstOrDefault(),
                EndTime = allTimes.LastOrDefault()
            },
            Coverage = coverage,
            Series = series,
            Summary = $"Compared {weatherResults.Count} cities across {allTimes.Count} hourly points for {element}."
        };
    }

    private static WeatherComparisonResult BuildPeriodOverPeriod(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.period_over_period";
        comparison.AnalysisType = "period_over_period";

        var metrics = new List<WeatherAnalysisMetric>();
        foreach (var series in comparison.Series)
        {
            var values = series.Points.Where(static point => point.HasValue && point.Value.HasValue).Select(static point => point.Value!.Value).ToList();
            if (values.Count < 2)
            {
                metrics.Add(new WeatherAnalysisMetric
                {
                    City = series.City,
                    MetricType = "period_change",
                    Element = element,
                    Summary = $"{series.City} has insufficient data for period-over-period analysis."
                });
                continue;
            }

            var baseline = values.First();
            var latest = values.Last();
            var delta = latest - baseline;
            var percent = Math.Abs(baseline) < 0.001 ? (double?)null : delta / baseline * 100d;

            metrics.Add(new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "period_change",
                Element = element,
                BaseValue = Math.Round(baseline, 2),
                CurrentValue = Math.Round(latest, 2),
                Delta = Math.Round(delta, 2),
                PercentChange = percent.HasValue ? Math.Round(percent.Value, 2) : null,
                Summary = percent.HasValue
                    ? $"{series.City} changed by {delta:0.##} ({percent:0.##}%) across the queried period."
                    : $"{series.City} changed by {delta:0.##} across the queried period."
            });
        }

        comparison.Metrics = metrics;
        comparison.Summary = $"Calculated period-over-period change for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildExtremes(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.extremes";
        comparison.AnalysisType = "extremes";

        var metrics = new List<WeatherAnalysisMetric>();
        foreach (var series in comparison.Series)
        {
            var availablePoints = series.Points.Where(static point => point.HasValue && point.Value.HasValue).ToList();
            if (availablePoints.Count == 0)
            {
                metrics.Add(new WeatherAnalysisMetric
                {
                    City = series.City,
                    MetricType = "extremes",
                    Element = element,
                    Summary = $"{series.City} has no valid values for extremes analysis."
                });
                continue;
            }

            var maxPoint = availablePoints.MaxBy(static point => point.Value!.Value)!;
            var minPoint = availablePoints.MinBy(static point => point.Value!.Value)!;

            metrics.Add(new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "extremes",
                Element = element,
                MaxValue = Math.Round(maxPoint.Value!.Value, 2),
                MaxTime = maxPoint.Time,
                MinValue = Math.Round(minPoint.Value!.Value, 2),
                MinTime = minPoint.Time,
                Summary = $"{series.City} max {maxPoint.Value:0.##} at {maxPoint.Time:MM-dd HH:mm}, min {minPoint.Value:0.##} at {minPoint.Time:MM-dd HH:mm}."
            });
        }

        comparison.Metrics = metrics;
        comparison.Summary = $"Calculated extremes for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildInterpolation(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.interpolation";
        comparison.AnalysisType = "interpolation";

        var metrics = new List<WeatherAnalysisMetric>();
        foreach (var series in comparison.Series)
        {
            var originalValidCount = series.Points.Count(static point => point.HasValue && point.Value.HasValue);
            if (originalValidCount == 0)
            {
                metrics.Add(new WeatherAnalysisMetric
                {
                    City = series.City,
                    MetricType = "interpolation",
                    Element = element,
                    OriginalPointCount = 0,
                    InterpolatedPointCount = 0,
                    CoverageRate = 0,
                    Summary = $"{series.City} has no valid values for interpolation."
                });
                continue;
            }

            InterpolateSeries(series);

            var interpolatedCount = series.Points.Count(static point => point.IsInterpolated);
            var filledCount = series.Points.Count(static point => point.HasValue);
            var coverageRate = series.Points.Count == 0 ? 0 : (double)filledCount / series.Points.Count * 100d;

            metrics.Add(new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "interpolation",
                Element = element,
                OriginalPointCount = originalValidCount,
                InterpolatedPointCount = interpolatedCount,
                CoverageRate = Math.Round(coverageRate, 2),
                Summary = $"{series.City} interpolated {interpolatedCount} hourly points and now covers {filledCount}/{series.Points.Count} points."
            });
        }

        comparison.Coverage = BuildCoverage(comparison.Series);
        comparison.Metrics = metrics;
        comparison.Summary = $"Interpolated missing hourly values for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildMovingAverage(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.moving_average";
        comparison.AnalysisType = "moving_average";

        foreach (var series in comparison.Series)
        {
            ApplyMovingAverage(series, 3);
        }

        comparison.Metrics = comparison.Series.Select(series =>
        {
            var availableValues = series.Points.Where(static point => point.HasValue && point.Value.HasValue).Select(static point => point.Value!.Value).ToList();
            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "moving_average",
                Element = element,
                WindowSize = 3,
                AverageValue = availableValues.Count > 0 ? Math.Round(availableValues.Average(), 2) : null,
                Summary = $"{series.City} moving average calculated with a 3-point hourly window."
            };
        }).ToList();

        comparison.Summary = $"Calculated 3-point moving averages for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildStandardDeviation(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.standard_deviation";
        comparison.AnalysisType = "standard_deviation";

        comparison.Metrics = comparison.Series.Select(series =>
        {
            var values = series.Points.Where(static point => point.HasValue && point.Value.HasValue).Select(static point => point.Value!.Value).ToList();
            if (values.Count == 0)
            {
                return new WeatherAnalysisMetric
                {
                    City = series.City,
                    MetricType = "standard_deviation",
                    Element = element,
                    Summary = $"{series.City} has no valid values for standard deviation analysis."
                };
            }

            var mean = values.Average();
            var variance = values.Select(value => Math.Pow(value - mean, 2)).Average();
            var standardDeviation = Math.Sqrt(variance);

            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "standard_deviation",
                Element = element,
                AverageValue = Math.Round(mean, 2),
                StandardDeviation = Math.Round(standardDeviation, 2),
                Variance = Math.Round(variance, 2),
                Summary = $"{series.City} average {mean:0.##}, standard deviation {standardDeviation:0.##}."
            };
        }).ToList();

        comparison.Summary = $"Calculated standard deviation for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildThresholdCount(IReadOnlyList<WeatherQueryResult> weatherResults, string element, double thresholdValue)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.threshold_count";
        comparison.AnalysisType = "threshold_count";

        comparison.Metrics = comparison.Series.Select(series =>
        {
            var values = series.Points.Where(static point => point.HasValue && point.Value.HasValue).Select(static point => point.Value!.Value).ToList();
            var thresholdCount = values.Count(value => value >= thresholdValue);
            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "threshold_count",
                Element = element,
                ThresholdValue = thresholdValue,
                ThresholdCount = thresholdCount,
                OriginalPointCount = values.Count,
                Summary = $"{series.City} has {thresholdCount} hourly points at or above {thresholdValue:0.##} {element}."
            };
        }).ToList();

        comparison.Summary = $"Counted hourly values above {thresholdValue:0.##} for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildThresholdDuration(IReadOnlyList<WeatherQueryResult> weatherResults, string element, double thresholdValue)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.threshold_duration";
        comparison.AnalysisType = "threshold_duration";

        comparison.Metrics = comparison.Series.Select(series =>
        {
            var values = series.Points
                .Where(static point => point.HasValue && point.Value.HasValue)
                .Select(static point => point.Value!.Value)
                .ToList();

            var totalDuration = 0;
            var currentStreak = 0;
            var longestStreak = 0;
            foreach (var value in values)
            {
                if (value >= thresholdValue)
                {
                    totalDuration++;
                    currentStreak++;
                    longestStreak = Math.Max(longestStreak, currentStreak);
                }
                else
                {
                    currentStreak = 0;
                }
            }

            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "threshold_duration",
                Element = element,
                ThresholdValue = thresholdValue,
                ThresholdDurationHours = totalDuration,
                LongestThresholdDurationHours = longestStreak,
                OriginalPointCount = values.Count,
                Summary = $"{series.City} stayed at or above {thresholdValue:0.##} for {totalDuration} hour(s), longest continuous run {longestStreak} hour(s)."
            };
        }).ToList();

        comparison.Summary = $"Calculated threshold duration above {thresholdValue:0.##} for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildTrend(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.trend";
        comparison.AnalysisType = "trend";

        comparison.Metrics = comparison.Series.Select(series =>
        {
            var values = series.Points
                .Where(static point => point.HasValue && point.Value.HasValue)
                .Select(static point => point.Value!.Value)
                .ToList();
            if (values.Count < 2)
            {
                return new WeatherAnalysisMetric
                {
                    City = series.City,
                    MetricType = "trend",
                    Element = element,
                    Summary = $"{series.City} has insufficient data for trend analysis."
                };
            }

            var slope = CalculateSlope(values);
            var changeRate = (values[^1] - values[0]) / (values.Count - 1);

            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "trend",
                Element = element,
                BaseValue = Math.Round(values[0], 2),
                CurrentValue = Math.Round(values[^1], 2),
                TrendSlope = Math.Round(slope, 4),
                ChangeRate = Math.Round(changeRate, 4),
                Summary = $"{series.City} trend slope {slope:0.####} per hour, average change rate {changeRate:0.####}."
            };
        }).ToList();

        comparison.Summary = $"Calculated trends for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildCorrelation(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.correlation";
        comparison.AnalysisType = "correlation";

        var metrics = new List<WeatherAnalysisMetric>();
        for (var leftIndex = 0; leftIndex < comparison.Series.Count - 1; leftIndex++)
        {
            for (var rightIndex = leftIndex + 1; rightIndex < comparison.Series.Count; rightIndex++)
            {
                var leftSeries = comparison.Series[leftIndex];
                var rightSeries = comparison.Series[rightIndex];
                var pairs = leftSeries.Points.Zip(rightSeries.Points)
                    .Where(static pair => pair.First.HasValue && pair.First.Value.HasValue && pair.Second.HasValue && pair.Second.Value.HasValue)
                    .Select(static pair => (Left: pair.First.Value!.Value, Right: pair.Second.Value!.Value))
                    .ToList();

                if (pairs.Count < 2)
                {
                    metrics.Add(new WeatherAnalysisMetric
                    {
                        City = leftSeries.City,
                        ComparedWith = rightSeries.City,
                        MetricType = "correlation",
                        Element = element,
                        Summary = $"{leftSeries.City} and {rightSeries.City} have insufficient overlapping data for correlation."
                    });
                    continue;
                }

                var coefficient = CalculateCorrelationCoefficient(pairs.Select(static pair => pair.Left).ToList(), pairs.Select(static pair => pair.Right).ToList());
                metrics.Add(new WeatherAnalysisMetric
                {
                    City = leftSeries.City,
                    ComparedWith = rightSeries.City,
                    MetricType = "correlation",
                    Element = element,
                    CorrelationCoefficient = Math.Round(coefficient, 4),
                    OriginalPointCount = pairs.Count,
                    Summary = $"{leftSeries.City} and {rightSeries.City} correlation coefficient is {coefficient:0.####} across {pairs.Count} aligned points."
                });
            }
        }

        comparison.Metrics = metrics;
        var maxAlignedPoints = metrics.Max(static metric => metric.OriginalPointCount ?? 0);
        comparison.Summary = maxAlignedPoints > 0
            ? $"Calculated pairwise correlations for {weatherResults.Count} cities using {element} across up to {maxAlignedPoints} aligned hourly points."
            : $"Calculated pairwise correlations for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildPercentile(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.percentile";
        comparison.AnalysisType = "percentile";

        comparison.Metrics = comparison.Series.Select(series =>
        {
            var values = series.Points.Where(static point => point.HasValue && point.Value.HasValue)
                .Select(static point => point.Value!.Value)
                .OrderBy(static value => value)
                .ToList();
            if (values.Count == 0)
            {
                return new WeatherAnalysisMetric
                {
                    City = series.City,
                    MetricType = "percentile",
                    Element = element,
                    Summary = $"{series.City} has no valid values for percentile analysis."
                };
            }

            var p25 = CalculatePercentile(values, 0.25);
            var p50 = CalculatePercentile(values, 0.50);
            var p75 = CalculatePercentile(values, 0.75);
            var p90 = CalculatePercentile(values, 0.90);
            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "percentile",
                Element = element,
                Percentile25 = Math.Round(p25, 2),
                Percentile50 = Math.Round(p50, 2),
                Percentile75 = Math.Round(p75, 2),
                Percentile90 = Math.Round(p90, 2),
                Summary = $"{series.City} percentiles: p25 {p25:0.##}, p50 {p50:0.##}, p75 {p75:0.##}, p90 {p90:0.##}."
            };
        }).ToList();

        comparison.Summary = $"Calculated percentiles for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildAnomaly(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.anomaly";
        comparison.AnalysisType = "anomaly";

        comparison.Metrics = comparison.Series.Select(series =>
        {
            var values = series.Points.Where(static point => point.HasValue && point.Value.HasValue)
                .Select(static point => point.Value!.Value)
                .ToList();
            if (values.Count == 0)
            {
                return new WeatherAnalysisMetric
                {
                    City = series.City,
                    MetricType = "anomaly",
                    Element = element,
                    Summary = $"{series.City} has no valid values for anomaly analysis."
                };
            }

            var average = values.Average();
            var latest = values.Last();
            var anomaly = latest - average;
            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "anomaly",
                Element = element,
                AverageValue = Math.Round(average, 2),
                CurrentValue = Math.Round(latest, 2),
                AnomalyValue = Math.Round(anomaly, 2),
                Summary = $"{series.City} latest {latest:0.##} vs mean {average:0.##}, anomaly {anomaly:0.##}."
            };
        }).ToList();

        comparison.Summary = $"Calculated anomalies for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static WeatherComparisonResult BuildAccumulatedPrecipitation(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var comparison = BuildComparison(weatherResults, element);
        comparison.ResultType = "weather.compare.accumulated_precipitation";
        comparison.AnalysisType = "accumulated_precipitation";

        comparison.Metrics = comparison.Series.Select(series =>
        {
            var values = series.Points.Where(static point => point.HasValue && point.Value.HasValue)
                .Select(static point => point.Value!.Value)
                .ToList();
            var total = values.Sum();
            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "accumulated_precipitation",
                Element = element,
                AccumulatedValue = Math.Round(total, 2),
                OriginalPointCount = values.Count,
                Summary = $"{series.City} accumulated {total:0.##} {element} across {values.Count} points."
            };
        }).ToList();

        comparison.Summary = $"Calculated accumulated values for {weatherResults.Count} cities using {element}.";
        return comparison;
    }

    private static List<WeatherComparisonSeries> BuildSeries(
        IReadOnlyList<WeatherQueryResult> weatherResults,
        IReadOnlyList<DateTime> allTimes,
        string element)
    {
        var series = new List<WeatherComparisonSeries>();
        foreach (var result in weatherResults)
        {
            var points = allTimes
                .Select(time =>
                {
                    var match = result.HourlyData.FirstOrDefault(item => item.Time == time);
                    var value = GetElementValue(match, element);
                    return new WeatherComparisonPoint
                    {
                        Time = time,
                        Value = value,
                        HasValue = value.HasValue,
                        IsInterpolated = false
                    };
                })
                .ToList();

            series.Add(new WeatherComparisonSeries
            {
                City = result.City,
                LocationName = result.LocationName,
                SourceName = result.SourceName,
                Points = points
            });
        }

        return series;
    }

    private static Dictionary<string, int> BuildCoverage(IEnumerable<WeatherComparisonSeries> series) =>
        series.ToDictionary(
            static item => item.City,
            item => item.Points.Count(static point => point.HasValue),
            StringComparer.OrdinalIgnoreCase);

    private static void InterpolateSeries(WeatherComparisonSeries series)
    {
        var points = series.Points;
        if (points.Count == 0)
        {
            return;
        }

        var validIndexes = points
            .Select((point, index) => new { point, index })
            .Where(static item => item.point.HasValue && item.point.Value.HasValue)
            .Select(static item => item.index)
            .ToList();

        if (validIndexes.Count == 0)
        {
            return;
        }

        var firstValid = validIndexes.First();
        for (var index = 0; index < firstValid; index++)
        {
            points[index].Value = points[firstValid].Value;
            points[index].HasValue = true;
            points[index].IsInterpolated = true;
        }

        for (var index = 0; index < validIndexes.Count - 1; index++)
        {
            var startIndex = validIndexes[index];
            var endIndex = validIndexes[index + 1];
            var startValue = points[startIndex].Value;
            var endValue = points[endIndex].Value;

            if (!startValue.HasValue || !endValue.HasValue || endIndex - startIndex <= 1)
            {
                continue;
            }

            var gap = endIndex - startIndex;
            for (var currentIndex = startIndex + 1; currentIndex < endIndex; currentIndex++)
            {
                var ratio = (double)(currentIndex - startIndex) / gap;
                points[currentIndex].Value = Math.Round(startValue.Value + (endValue.Value - startValue.Value) * ratio, 2);
                points[currentIndex].HasValue = true;
                points[currentIndex].IsInterpolated = true;
            }
        }

        var lastValid = validIndexes.Last();
        for (var index = lastValid + 1; index < points.Count; index++)
        {
            points[index].Value = points[lastValid].Value;
            points[index].HasValue = true;
            points[index].IsInterpolated = true;
        }
    }

    private static void ApplyMovingAverage(WeatherComparisonSeries series, int windowSize)
    {
        if (series.Points.Count == 0)
        {
            return;
        }

        var updatedValues = new double?[series.Points.Count];
        for (var index = 0; index < series.Points.Count; index++)
        {
            var windowStart = Math.Max(0, index - windowSize + 1);
            var windowValues = series.Points
                .Skip(windowStart)
                .Take(index - windowStart + 1)
                .Where(static point => point.HasValue && point.Value.HasValue)
                .Select(static point => point.Value!.Value)
                .ToList();

            updatedValues[index] = windowValues.Count > 0 ? Math.Round(windowValues.Average(), 2) : null;
        }

        for (var index = 0; index < series.Points.Count; index++)
        {
            series.Points[index].Value = updatedValues[index];
            series.Points[index].HasValue = updatedValues[index].HasValue;
        }
    }

    private static string ResolveAnalysisType(PluginContext context)
    {
        if (context.Parameters.TryGetValue("analysisType", out var analysisType)
            && !string.IsNullOrWhiteSpace(analysisType?.ToString()))
        {
            return analysisType!.ToString()!.ToLowerInvariant();
        }

        return "comparison";
    }

    private static double ResolveThresholdValue(PluginContext context, string element)
    {
        if (context.Parameters.TryGetValue("thresholdValue", out var threshold)
            && double.TryParse(threshold?.ToString(), out var parsed))
        {
            return parsed;
        }

        return element.ToLowerInvariant() switch
        {
            "temperature" => 30d,
            "humidity" => 80d,
            "wind_speed" => 10d,
            "precipitation" => 1d,
            _ => 0d
        };
    }

    private static string ResolveComparisonElement(PluginContext context, IReadOnlyList<WeatherQueryResult> weatherResults)
    {
        if (context.Parameters.TryGetValue("comparisonElements", out var comparisonElements))
        {
            if (comparisonElements is string text && !string.IsNullOrWhiteSpace(text))
            {
                return text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()
                    ?? ResolvePreferredComparisonElement(weatherResults);
            }

            if (comparisonElements is IEnumerable<string> texts)
            {
                return texts.FirstOrDefault() ?? ResolvePreferredComparisonElement(weatherResults);
            }

            if (comparisonElements is Array array)
            {
                return array.Cast<object?>().Select(static item => item?.ToString()).FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item))
                    ?? ResolvePreferredComparisonElement(weatherResults);
            }
        }

        return ResolvePreferredComparisonElement(weatherResults);
    }

    private static string ResolvePreferredComparisonElement(IReadOnlyList<WeatherQueryResult> weatherResults)
    {
        foreach (var result in weatherResults)
        {
            var preferred = result.RequestedTask?.Elements.FirstOrDefault(static element => !string.IsNullOrWhiteSpace(element))
                ?? result.RequestedElements.FirstOrDefault(static element => !string.IsNullOrWhiteSpace(element))
                ?? result.ReturnedElements.FirstOrDefault(static element => !string.IsNullOrWhiteSpace(element));

            if (!string.IsNullOrWhiteSpace(preferred))
            {
                return preferred!;
            }
        }

        return "temperature";
    }

    private static double? GetElementValue(HourlyWeatherData? match, string element)
    {
        if (match == null)
        {
            return null;
        }

        return element.ToLowerInvariant() switch
        {
            "temperature" => match.Temperature,
            "humidity" => match.Humidity,
            "wind_speed" => match.WindSpeed,
            "precipitation" => match.Precipitation,
            _ => null
        };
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

        return results;
    }

    private static double CalculatePercentile(IReadOnlyList<double> values, double percentile)
    {
        if (values.Count == 1)
        {
            return values[0];
        }

        var position = (values.Count - 1) * percentile;
        var lowerIndex = (int)Math.Floor(position);
        var upperIndex = (int)Math.Ceiling(position);
        if (lowerIndex == upperIndex)
        {
            return values[lowerIndex];
        }

        var weight = position - lowerIndex;
        return values[lowerIndex] + (values[upperIndex] - values[lowerIndex]) * weight;
    }

    private static double CalculateSlope(IReadOnlyList<double> values)
    {
        var count = values.Count;
        if (count < 2)
        {
            return 0d;
        }

        var xMean = (count - 1) / 2d;
        var yMean = values.Average();
        var numerator = 0d;
        var denominator = 0d;
        for (var index = 0; index < count; index++)
        {
            var xDiff = index - xMean;
            numerator += xDiff * (values[index] - yMean);
            denominator += xDiff * xDiff;
        }

        return Math.Abs(denominator) < 0.000001 ? 0d : numerator / denominator;
    }

    private static double CalculateCorrelationCoefficient(IReadOnlyList<double> leftValues, IReadOnlyList<double> rightValues)
    {
        if (leftValues.Count != rightValues.Count || leftValues.Count < 2)
        {
            return 0d;
        }

        var leftMean = leftValues.Average();
        var rightMean = rightValues.Average();
        var numerator = 0d;
        var leftDenominator = 0d;
        var rightDenominator = 0d;

        for (var index = 0; index < leftValues.Count; index++)
        {
            var leftDiff = leftValues[index] - leftMean;
            var rightDiff = rightValues[index] - rightMean;
            numerator += leftDiff * rightDiff;
            leftDenominator += leftDiff * leftDiff;
            rightDenominator += rightDiff * rightDiff;
        }

        var denominator = Math.Sqrt(leftDenominator * rightDenominator);
        return denominator < 0.000001 ? 0d : numerator / denominator;
    }
}

public class WeatherComparisonResult
{
    public string ResultType { get; set; } = string.Empty;
    public string AnalysisType { get; set; } = "comparison";
    public string Element { get; set; } = "temperature";
    public string Granularity { get; set; } = "hourly";
    public List<string> ComparedCities { get; set; } = [];
    public WeatherRangeMetadata TimeRange { get; set; } = new();
    public Dictionary<string, int> Coverage { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<WeatherComparisonSeries> Series { get; set; } = [];
    public List<WeatherAnalysisMetric> Metrics { get; set; } = [];
    public string Summary { get; set; } = string.Empty;
}

public class WeatherComparisonSeries
{
    public string City { get; set; } = string.Empty;
    public string LocationName { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public List<WeatherComparisonPoint> Points { get; set; } = [];
}

public class WeatherComparisonPoint
{
    public DateTime Time { get; set; }
    public double? Value { get; set; }
    public bool HasValue { get; set; }
    public bool IsInterpolated { get; set; }
}

public class WeatherAnalysisMetric
{
    public string City { get; set; } = string.Empty;
    public string? ComparedWith { get; set; }
    public string MetricType { get; set; } = string.Empty;
    public string Element { get; set; } = "temperature";
    public double? BaseValue { get; set; }
    public double? CurrentValue { get; set; }
    public double? Delta { get; set; }
    public double? PercentChange { get; set; }
    public double? MaxValue { get; set; }
    public DateTime? MaxTime { get; set; }
    public double? MinValue { get; set; }
    public DateTime? MinTime { get; set; }
    public int? OriginalPointCount { get; set; }
    public int? InterpolatedPointCount { get; set; }
    public double? CoverageRate { get; set; }
    public double? AverageValue { get; set; }
    public double? StandardDeviation { get; set; }
    public double? Variance { get; set; }
    public int? WindowSize { get; set; }
    public double? ThresholdValue { get; set; }
    public int? ThresholdCount { get; set; }
    public int? ThresholdDurationHours { get; set; }
    public int? LongestThresholdDurationHours { get; set; }
    public double? Percentile25 { get; set; }
    public double? Percentile50 { get; set; }
    public double? Percentile75 { get; set; }
    public double? Percentile90 { get; set; }
    public double? AnomalyValue { get; set; }
    public double? AccumulatedValue { get; set; }
    public double? TrendSlope { get; set; }
    public double? ChangeRate { get; set; }
    public double? CorrelationCoefficient { get; set; }
    public string Summary { get; set; } = string.Empty;
}
