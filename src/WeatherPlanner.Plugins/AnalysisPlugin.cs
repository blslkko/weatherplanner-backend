using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Plugins;

public class AnalysisPlugin : BasePlugin
{
    public AnalysisPlugin(ILogger<AnalysisPlugin>? logger = null) : base(logger)
    {
    }

    public override string Name => "AnalysisPlugin";
    public override string Description => "Weather analysis plugin - computes single-dataset statistical analyses";
    public override PluginCapabilityDescriptor Capability => new()
    {
        PluginName = Name,
        DisplayName = "统计分析",
        Category = PluginCategory.Analysis,
        Summary = "对单个天气数据集做统计分析和指标计算。",
        UserFacingCapabilities =
        [
            "支持极值、滑动平均、标准差、趋势和分位数分析",
            "支持阈值次数、阈值持续时长和异常检测",
            "支持累计降水等统计汇总"
        ]
    };

    public override Task<PluginResult> ExecuteAsync(PluginContext context)
    {
        try
        {
            var weatherResults = ExtractWeatherResults(context);
            if (weatherResults.Count == 0)
            {
                return Task.FromResult(Failure("At least one weather result is required for analysis."));
            }

            var analysisType = ResolveAnalysisType(context);
            var element = ResolveElement(context);
            var thresholdValue = ResolveThresholdValue(context, element);

            var result = analysisType switch
            {
                "period_over_period" => BuildPeriodOverPeriod(weatherResults, element),
                "extremes" => BuildExtremes(weatherResults, element),
                "interpolation" => BuildInterpolation(weatherResults, element),
                "moving_average" => BuildMovingAverage(weatherResults, element),
                "standard_deviation" => BuildStandardDeviation(weatherResults, element),
                "threshold_count" => BuildThresholdCount(weatherResults, element, thresholdValue),
                "threshold_duration" => BuildThresholdDuration(weatherResults, element, thresholdValue),
                "trend" => BuildTrend(weatherResults, element),
                "percentile" => BuildPercentile(weatherResults, element),
                "anomaly" => BuildAnomaly(weatherResults, element),
                "accumulated_precipitation" => BuildAccumulatedPrecipitation(weatherResults, element),
                _ => BuildExtremes(weatherResults, element)
            };

            return Task.FromResult(Success(result, result.Summary));
        }
        catch (Exception ex)
        {
            Logger?.LogError(ex, "Weather analysis failed");
            return Task.FromResult(Failure($"Weather analysis failed: {ex.Message}"));
        }
    }

    private static WeatherComparisonResult BuildPeriodOverPeriod(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.period_over_period", "period_over_period");
        result.Metrics = result.Series.Select(series =>
        {
            var values = series.Points.Where(static point => point.HasValue && point.Value.HasValue).Select(static point => point.Value!.Value).ToList();
            if (values.Count < 2)
            {
                return new WeatherAnalysisMetric
                {
                    City = series.City,
                    MetricType = "period_change",
                    Element = element,
                    Summary = $"{series.City} has insufficient data for period-over-period analysis."
                };
            }

            var baseline = values.First();
            var latest = values.Last();
            var delta = latest - baseline;
            var percent = Math.Abs(baseline) < 0.001 ? (double?)null : delta / baseline * 100d;

            return new WeatherAnalysisMetric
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
            };
        }).ToList();
        result.Summary = $"Calculated period-over-period change for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildExtremes(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.extremes", "extremes");
        result.Metrics = result.Series.Select(series =>
        {
            var availablePoints = series.Points.Where(static point => point.HasValue && point.Value.HasValue).ToList();
            if (availablePoints.Count == 0)
            {
                return new WeatherAnalysisMetric
                {
                    City = series.City,
                    MetricType = "extremes",
                    Element = element,
                    Summary = $"{series.City} has no valid values for extremes analysis."
                };
            }

            var maxPoint = availablePoints.MaxBy(static point => point.Value!.Value)!;
            var minPoint = availablePoints.MinBy(static point => point.Value!.Value)!;
            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "extremes",
                Element = element,
                MaxValue = Math.Round(maxPoint.Value!.Value, 2),
                MaxTime = maxPoint.Time,
                MinValue = Math.Round(minPoint.Value!.Value, 2),
                MinTime = minPoint.Time,
                Summary = $"{series.City} max {maxPoint.Value:0.##} at {maxPoint.Time:MM-dd HH:mm}, min {minPoint.Value:0.##} at {minPoint.Time:MM-dd HH:mm}."
            };
        }).ToList();
        result.Summary = $"Calculated extremes for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildInterpolation(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.interpolation", "interpolation");
        foreach (var series in result.Series)
        {
            var originalValidCount = series.Points.Count(static point => point.HasValue && point.Value.HasValue);
            if (originalValidCount == 0)
            {
                continue;
            }

            InterpolateSeries(series);
        }

        result.Coverage = BuildCoverage(result.Series);
        result.Metrics = result.Series.Select(series =>
        {
            var originalPointCount = series.Points.Count(static point => point.HasValue && !point.IsInterpolated);
            var interpolatedPointCount = series.Points.Count(static point => point.IsInterpolated);
            var filledCount = series.Points.Count(static point => point.HasValue);
            var coverageRate = series.Points.Count == 0 ? 0 : (double)filledCount / series.Points.Count * 100d;

            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "interpolation",
                Element = element,
                OriginalPointCount = originalPointCount,
                InterpolatedPointCount = interpolatedPointCount,
                CoverageRate = Math.Round(coverageRate, 2),
                Summary = $"{series.City} interpolated {interpolatedPointCount} hourly points and now covers {filledCount}/{series.Points.Count} points."
            };
        }).ToList();
        result.Summary = $"Interpolated missing hourly values for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildMovingAverage(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.moving_average", "moving_average");
        foreach (var series in result.Series)
        {
            ApplyMovingAverage(series, 3);
        }

        result.Metrics = result.Series.Select(series =>
        {
            var values = series.Points.Where(static point => point.HasValue && point.Value.HasValue).Select(static point => point.Value!.Value).ToList();
            return new WeatherAnalysisMetric
            {
                City = series.City,
                MetricType = "moving_average",
                Element = element,
                WindowSize = 3,
                AverageValue = values.Count > 0 ? Math.Round(values.Average(), 2) : null,
                Summary = $"{series.City} moving average calculated with a 3-point hourly window."
            };
        }).ToList();
        result.Summary = $"Calculated 3-point moving averages for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildStandardDeviation(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.standard_deviation", "standard_deviation");
        result.Metrics = result.Series.Select(series =>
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
                Variance = Math.Round(variance, 2),
                StandardDeviation = Math.Round(standardDeviation, 2),
                Summary = $"{series.City} average {mean:0.##}, standard deviation {standardDeviation:0.##}."
            };
        }).ToList();
        result.Summary = $"Calculated standard deviation for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildThresholdCount(IReadOnlyList<WeatherQueryResult> weatherResults, string element, double thresholdValue)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.threshold_count", "threshold_count");
        result.Metrics = result.Series.Select(series =>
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
        result.Summary = $"Counted hourly values above {thresholdValue:0.##} for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildThresholdDuration(IReadOnlyList<WeatherQueryResult> weatherResults, string element, double thresholdValue)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.threshold_duration", "threshold_duration");
        result.Metrics = result.Series.Select(series =>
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
        result.Summary = $"Calculated threshold duration above {thresholdValue:0.##} for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildTrend(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.trend", "trend");
        result.Metrics = result.Series.Select(series =>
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
        result.Summary = $"Calculated trends for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildPercentile(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.percentile", "percentile");
        result.Metrics = result.Series.Select(series =>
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
        result.Summary = $"Calculated percentiles for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildAnomaly(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.anomaly", "anomaly");
        result.Metrics = result.Series.Select(series =>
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
        result.Summary = $"Calculated anomalies for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildAccumulatedPrecipitation(IReadOnlyList<WeatherQueryResult> weatherResults, string element)
    {
        var result = BuildBaseResult(weatherResults, element, "weather.analysis.accumulated_precipitation", "accumulated_precipitation");
        result.Metrics = result.Series.Select(series =>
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
        result.Summary = $"Calculated accumulated values for {weatherResults.Count} result set(s) using {element}.";
        return result;
    }

    private static WeatherComparisonResult BuildBaseResult(IReadOnlyList<WeatherQueryResult> weatherResults, string element, string resultType, string analysisType)
    {
        var allTimes = weatherResults
            .SelectMany(static result => result.HourlyData.Select(item => item.Time))
            .Distinct()
            .OrderBy(static time => time)
            .ToList();

        var series = weatherResults.Select(result => new WeatherComparisonSeries
        {
            City = result.City,
            LocationName = result.LocationName,
            SourceName = result.SourceName,
            Points = allTimes.Select(time =>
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
            }).ToList()
        }).ToList();

        return new WeatherComparisonResult
        {
            ResultType = resultType,
            AnalysisType = analysisType,
            Element = element,
            Granularity = "hourly",
            ComparedCities = weatherResults.Select(static item => item.City).ToList(),
            TimeRange = new WeatherRangeMetadata
            {
                StartTime = allTimes.FirstOrDefault(),
                EndTime = allTimes.LastOrDefault()
            },
            Coverage = BuildCoverage(series),
            Series = series
        };
    }

    private static void ApplyMovingAverage(WeatherComparisonSeries series, int windowSize)
    {
        var updatedValues = new double?[series.Points.Count];
        for (var index = 0; index < series.Points.Count; index++)
        {
            var windowStart = Math.Max(0, index - windowSize + 1);
            var values = series.Points.Skip(windowStart).Take(index - windowStart + 1)
                .Where(static point => point.HasValue && point.Value.HasValue)
                .Select(static point => point.Value!.Value)
                .ToList();
            updatedValues[index] = values.Count > 0 ? Math.Round(values.Average(), 2) : null;
        }

        for (var index = 0; index < series.Points.Count; index++)
        {
            series.Points[index].Value = updatedValues[index];
            series.Points[index].HasValue = updatedValues[index].HasValue;
        }
    }

    private static void InterpolateSeries(WeatherComparisonSeries series)
    {
        var validIndexes = series.Points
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
            series.Points[index].Value = series.Points[firstValid].Value;
            series.Points[index].HasValue = true;
            series.Points[index].IsInterpolated = true;
        }

        for (var gapIndex = 0; gapIndex < validIndexes.Count - 1; gapIndex++)
        {
            var startIndex = validIndexes[gapIndex];
            var endIndex = validIndexes[gapIndex + 1];
            var startValue = series.Points[startIndex].Value;
            var endValue = series.Points[endIndex].Value;
            if (!startValue.HasValue || !endValue.HasValue || endIndex - startIndex <= 1)
            {
                continue;
            }

            var gap = endIndex - startIndex;
            for (var currentIndex = startIndex + 1; currentIndex < endIndex; currentIndex++)
            {
                var ratio = (double)(currentIndex - startIndex) / gap;
                series.Points[currentIndex].Value = Math.Round(startValue.Value + (endValue.Value - startValue.Value) * ratio, 2);
                series.Points[currentIndex].HasValue = true;
                series.Points[currentIndex].IsInterpolated = true;
            }
        }

        var lastValid = validIndexes.Last();
        for (var index = lastValid + 1; index < series.Points.Count; index++)
        {
            series.Points[index].Value = series.Points[lastValid].Value;
            series.Points[index].HasValue = true;
            series.Points[index].IsInterpolated = true;
        }
    }

    private static Dictionary<string, int> BuildCoverage(IEnumerable<WeatherComparisonSeries> series) =>
        series.ToDictionary(
            static item => item.City,
            item => item.Points.Count(static point => point.HasValue),
            StringComparer.OrdinalIgnoreCase);

    private static string ResolveAnalysisType(PluginContext context)
    {
        if (context.Parameters.TryGetValue("analysisType", out var analysisType)
            && !string.IsNullOrWhiteSpace(analysisType?.ToString()))
        {
            return analysisType!.ToString()!.ToLowerInvariant();
        }

        return "extremes";
    }

    private static string ResolveElement(PluginContext context)
    {
        if (context.Parameters.TryGetValue("comparisonElements", out var comparisonElements))
        {
            if (comparisonElements is string text && !string.IsNullOrWhiteSpace(text))
            {
                return text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "temperature";
            }

            if (comparisonElements is IEnumerable<string> texts)
            {
                return texts.FirstOrDefault() ?? "temperature";
            }

            if (comparisonElements is Array array)
            {
                return array.Cast<object?>().Select(static item => item?.ToString()).FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item)) ?? "temperature";
            }
        }

        return "temperature";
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
            _ => match.Temperature
        };
    }

    private static List<WeatherQueryResult> ExtractWeatherResults(PluginContext context)
    {
        var results = new List<WeatherQueryResult>();

        if (context.Parameters.TryGetValue("allData", out var allData) && allData is Array dataArray)
        {
            foreach (var item in dataArray)
            {
                var value = item?.GetType().GetProperty("Data")?.GetValue(item);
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
}
