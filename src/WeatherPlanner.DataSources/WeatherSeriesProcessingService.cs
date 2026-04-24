using System.Globalization;
using System.Text.RegularExpressions;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public interface IWeatherSeriesProcessingService
{
    WeatherSeriesProcessingResult Process(WeatherQueryResult source, string? originalQuery, string effectiveGranularity);
}

public sealed class WeatherSeriesProcessingResult
{
    public required WeatherQueryResult WeatherResult { get; init; }
    public string EffectiveGranularity { get; init; } = "hourly";
    public List<string> AppliedTransformations { get; init; } = [];
}

public sealed class WeatherSeriesProcessingService : IWeatherSeriesProcessingService
{
    public WeatherSeriesProcessingResult Process(WeatherQueryResult source, string? originalQuery, string effectiveGranularity)
    {
        var transformations = new List<string>();
        var processed = Clone(source);
        var aggregation = ResolveRequestedAggregation(processed, originalQuery);

        if (TryResolveFixedTimeSlice(processed, originalQuery, out var targetHour, out var targetMinute))
        {
            processed.HourlyData = processed.HourlyData
                .Where(hour => hour.Time.Hour == targetHour && hour.Time.Minute == targetMinute)
                .OrderBy(hour => hour.Time)
                .ToList();
            processed.DailyData.Clear();
            processed.UpdateCoverageMetadata();
            UpdateBucketedCoverageMetadata(processed, "fixed_time_slice");
            processed.Summary = BuildProcessedSummary(processed, "fixed_time_slice");
            transformations.Add($"fixed_time_slice:{targetHour:D2}:{targetMinute:D2}");
            return new WeatherSeriesProcessingResult
            {
                WeatherResult = processed,
                EffectiveGranularity = "fixed_time_slice",
                AppliedTransformations = transformations
            };
        }

        if (effectiveGranularity.Equals("daily", StringComparison.OrdinalIgnoreCase) && processed.HourlyData.Count > 0)
        {
            var sourceHourly = processed.HourlyData.ToList();
            processed.HourlyData = AggregateHourly(
                sourceHourly,
                bucketSelector: static hour => hour.Time.Date,
                aggregation);
            processed.DailyData = AggregateHourlyToDaily(
                sourceHourly,
                bucketSelector: static hour => hour.Time.Date,
                aggregation);
            processed.UpdateCoverageMetadata();
            UpdateBucketedCoverageMetadata(processed, "daily");
            processed.Summary = BuildProcessedSummary(processed, "daily");
            transformations.Add($"resample_daily:{aggregation}");
        }
        else if (effectiveGranularity.Equals("weekly", StringComparison.OrdinalIgnoreCase) && processed.HourlyData.Count > 0)
        {
            var sourceHourly = processed.HourlyData.ToList();
            processed.HourlyData = AggregateHourly(
                sourceHourly,
                bucketSelector: static hour => StartOfWeek(hour.Time),
                aggregation);
            processed.DailyData = AggregateHourlyToDaily(
                sourceHourly,
                bucketSelector: static hour => StartOfWeek(hour.Time),
                aggregation);
            processed.UpdateCoverageMetadata();
            UpdateBucketedCoverageMetadata(processed, "weekly");
            processed.Summary = BuildProcessedSummary(processed, "weekly");
            transformations.Add($"resample_weekly:{aggregation}");
        }
        else if (effectiveGranularity.Equals("weekly", StringComparison.OrdinalIgnoreCase) && processed.DailyData.Count > 0)
        {
            processed.DailyData = AggregateDailyToWeekly(processed.DailyData, aggregation);
            processed.UpdateCoverageMetadata();
            UpdateBucketedCoverageMetadata(processed, "weekly");
            processed.Summary = BuildProcessedSummary(processed, "weekly");
            transformations.Add($"aggregate_weekly:{aggregation}");
        }

        return new WeatherSeriesProcessingResult
        {
            WeatherResult = processed,
            EffectiveGranularity = effectiveGranularity,
            AppliedTransformations = transformations
        };
    }

    private static bool TryResolveFixedTimeSlice(WeatherQueryResult source, string? originalQuery, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;

        var requestedSlice = source.RequestedTask?.Processing?.FixedTimeSlice;
        if (!string.IsNullOrWhiteSpace(requestedSlice))
        {
            var parts = requestedSlice.Split(':', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2
                && int.TryParse(parts[0], CultureInfo.InvariantCulture, out hour)
                && int.TryParse(parts[1], CultureInfo.InvariantCulture, out minute)
                && hour is >= 0 and <= 23
                && minute is >= 0 and <= 59)
            {
                return true;
            }
        }

        return TryExtractFixedTimeSlice(originalQuery, out hour, out minute);
    }

    private static bool TryExtractFixedTimeSlice(string? originalQuery, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        if (WeatherTaskRequestFactory.TryExtractFixedTimeSlice(originalQuery, out var slice))
        {
            var parts = slice.Split(':', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2
                && int.TryParse(parts[0], CultureInfo.InvariantCulture, out hour)
                && int.TryParse(parts[1], CultureInfo.InvariantCulture, out minute))
            {
                return hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
            }
        }

        if (string.IsNullOrWhiteSpace(originalQuery))
        {
            return false;
        }

        var chineseMatch = Regex.Match(
            originalQuery,
            @"(?:每天|每日).{0,6}?(?<hour>\d{1,2})(?:[:：时点](?<minute>\d{1,2}))?\s*(?:点|时)?",
            RegexOptions.IgnoreCase);

        if (chineseMatch.Success
            && int.TryParse(chineseMatch.Groups["hour"].Value, CultureInfo.InvariantCulture, out hour))
        {
            minute = chineseMatch.Groups["minute"].Success
                && int.TryParse(chineseMatch.Groups["minute"].Value, CultureInfo.InvariantCulture, out var parsedChineseMinute)
                ? parsedChineseMinute
                : 0;

            return hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
        }

        var englishMatch = Regex.Match(
            originalQuery,
            @"(?:each day|every day|daily).{0,16}?(?:at\s+)?(?<hour>\d{1,2})(?::(?<minute>\d{1,2}))?",
            RegexOptions.IgnoreCase);

        if (!englishMatch.Success || !int.TryParse(englishMatch.Groups["hour"].Value, CultureInfo.InvariantCulture, out hour))
        {
            return false;
        }

        minute = englishMatch.Groups["minute"].Success
            && int.TryParse(englishMatch.Groups["minute"].Value, CultureInfo.InvariantCulture, out var parsedEnglishMinute)
            ? parsedEnglishMinute
            : 0;

        return hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
    }

    private static List<HourlyWeatherData> AggregateHourly(
        IReadOnlyList<HourlyWeatherData> source,
        Func<HourlyWeatherData, DateTime> bucketSelector,
        string aggregation)
    {
        return source
            .GroupBy(bucketSelector)
            .OrderBy(group => group.Key)
            .Select(group => new HourlyWeatherData
            {
                Time = group.Key,
                Temperature = Average(group.Select(static hour => hour.Temperature)),
                ApparentTemperature = Average(group.Select(static hour => hour.ApparentTemperature)),
                DewPoint = Average(group.Select(static hour => hour.DewPoint)),
                HeatIndex = Average(group.Select(static hour => hour.HeatIndex)),
                WindChill = Average(group.Select(static hour => hour.WindChill)),
                Humidity = Average(group.Select(static hour => hour.Humidity)),
                WindSpeed = Average(group.Select(static hour => hour.WindSpeed)),
                WindDirection = Average(group.Select(static hour => hour.WindDirection)),
                WindGust = Average(group.Select(static hour => hour.WindGust)),
                Pressure = Average(group.Select(static hour => hour.Pressure)),
                Precipitation = ApplyNumericAggregation(group.Select(static hour => hour.Precipitation), aggregation, "sum"),
                ChanceOfRain = Average(group.Select(static hour => hour.ChanceOfRain)),
                ChanceOfSnow = Average(group.Select(static hour => hour.ChanceOfSnow)),
                CloudCover = Average(group.Select(static hour => hour.CloudCover)),
                Visibility = Average(group.Select(static hour => hour.Visibility)),
                UvIndex = Average(group.Select(static hour => hour.UvIndex)),
                Evapotranspiration = ApplyNumericAggregation(group.Select(static hour => hour.Evapotranspiration), aggregation, "sum"),
                AirQuality = null,
                Pollen = null,
                WeatherCondition = group
                    .Select(static hour => hour.WeatherCondition)
                    .Where(static value => !string.IsNullOrWhiteSpace(value))
                    .GroupBy(static value => value!, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(group => group.Count())
                    .Select(group => group.Key)
                    .FirstOrDefault()
            })
            .ToList();
    }

    private static List<DailyWeatherData> AggregateDailyToWeekly(IReadOnlyList<DailyWeatherData> source, string aggregation)
    {
        return source
            .GroupBy(day => StartOfWeek(day.Date))
            .OrderBy(group => group.Key)
            .Select(group => new DailyWeatherData
            {
                Date = group.Key,
                TemperatureMax = Max(group.Select(static day => day.TemperatureMax)),
                TemperatureMin = Min(group.Select(static day => day.TemperatureMin)),
                TemperatureAvg = ApplyNumericAggregation(group.Select(static day => day.TemperatureAvg), aggregation, "mean"),
                WindSpeedMax = Max(group.Select(static day => day.WindSpeedMax)),
                TotalPrecipitation = ApplyNumericAggregation(group.Select(static day => day.TotalPrecipitation), aggregation, "sum"),
                HumidityAvg = ApplyNumericAggregation(group.Select(static day => day.HumidityAvg), aggregation, "mean"),
                UvIndexMax = Max(group.Select(static day => day.UvIndexMax)),
                PrecipitationProbability = ApplyNumericAggregation(group.Select(static day => day.PrecipitationProbability), aggregation, "mean"),
                ChanceOfSnow = ApplyNumericAggregation(group.Select(static day => day.ChanceOfSnow), aggregation, "mean"),
                Evapotranspiration = ApplyNumericAggregation(group.Select(static day => day.Evapotranspiration), aggregation, "sum"),
                AirQuality = null,
                Pollen = null,
                WeatherCondition = group
                    .Select(static day => day.WeatherCondition)
                    .Where(static value => !string.IsNullOrWhiteSpace(value))
                    .GroupBy(static value => value!, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(group => group.Count())
                    .Select(group => group.Key)
                    .FirstOrDefault()
            })
            .ToList();
    }

    private static List<DailyWeatherData> AggregateHourlyToDaily(
        IReadOnlyList<HourlyWeatherData> source,
        Func<HourlyWeatherData, DateTime> bucketSelector,
        string aggregation)
    {
        return source
            .GroupBy(bucketSelector)
            .OrderBy(group => group.Key)
            .Select(group => new DailyWeatherData
            {
                Date = group.Key,
                TemperatureMax = Max(group.Select(static hour => hour.Temperature)),
                TemperatureMin = Min(group.Select(static hour => hour.Temperature)),
                TemperatureAvg = Average(group.Select(static hour => hour.Temperature)),
                WindSpeedMax = Max(group.Select(static hour => hour.WindSpeed)),
                TotalPrecipitation = ApplyNumericAggregation(group.Select(static hour => hour.Precipitation), aggregation, "sum"),
                HumidityAvg = Average(group.Select(static hour => hour.Humidity)),
                UvIndexMax = Max(group.Select(static hour => hour.UvIndex)),
                PrecipitationProbability = Average(group.Select(static hour => hour.ChanceOfRain)),
                ChanceOfSnow = Average(group.Select(static hour => hour.ChanceOfSnow)),
                Evapotranspiration = ApplyNumericAggregation(group.Select(static hour => hour.Evapotranspiration), aggregation, "sum"),
                AirQuality = null,
                Pollen = null,
                WeatherCondition = group
                    .Select(static hour => hour.WeatherCondition)
                    .Where(static value => !string.IsNullOrWhiteSpace(value))
                    .GroupBy(static value => value!, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(group => group.Count())
                    .Select(group => group.Key)
                    .FirstOrDefault()
            })
            .ToList();
    }

    private static WeatherQueryResult Clone(WeatherQueryResult source)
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
            HourlyData = source.HourlyData.Select(hour => new HourlyWeatherData
            {
                Time = hour.Time,
                Temperature = hour.Temperature,
                ApparentTemperature = hour.ApparentTemperature,
                DewPoint = hour.DewPoint,
                HeatIndex = hour.HeatIndex,
                WindChill = hour.WindChill,
                Humidity = hour.Humidity,
                WindSpeed = hour.WindSpeed,
                WindDirection = hour.WindDirection,
                WindGust = hour.WindGust,
                Pressure = hour.Pressure,
                Precipitation = hour.Precipitation,
                ChanceOfRain = hour.ChanceOfRain,
                ChanceOfSnow = hour.ChanceOfSnow,
                CloudCover = hour.CloudCover,
                Visibility = hour.Visibility,
                UvIndex = hour.UvIndex,
                Evapotranspiration = hour.Evapotranspiration,
                AirQuality = hour.AirQuality,
                Pollen = hour.Pollen,
                WeatherCondition = hour.WeatherCondition
            }).ToList(),
            DailyData = source.DailyData.Select(day => new DailyWeatherData
            {
                Date = day.Date,
                TemperatureMax = day.TemperatureMax,
                TemperatureMin = day.TemperatureMin,
                TemperatureAvg = day.TemperatureAvg,
                WindSpeedMax = day.WindSpeedMax,
                TotalPrecipitation = day.TotalPrecipitation,
                HumidityAvg = day.HumidityAvg,
                UvIndexMax = day.UvIndexMax,
                PrecipitationProbability = day.PrecipitationProbability,
                ChanceOfSnow = day.ChanceOfSnow,
                Evapotranspiration = day.Evapotranspiration,
                AirQuality = day.AirQuality,
                Pollen = day.Pollen,
                WeatherCondition = day.WeatherCondition
            }).ToList()
        };
    }

    private static DateTime StartOfWeek(DateTime value)
    {
        var offset = ((int)value.DayOfWeek + 6) % 7;
        return value.Date.AddDays(-offset);
    }

    private static void UpdateBucketedCoverageMetadata(WeatherQueryResult result, string granularity)
    {
        result.RequestedInterval = granularity;
        result.RequestedPointCount = CountExpectedBuckets(result.StartTime, result.EndTime, granularity);
        result.ReturnedPointCount = result.HourlyData.Count > 0 ? result.HourlyData.Count : result.DailyData.Count;
        result.CoverageHours = granularity switch
        {
            "daily" => result.ReturnedPointCount * 24,
            "weekly" => result.ReturnedPointCount * 24 * 7,
            _ => result.ReturnedPointCount
        };
        result.HasCompleteCoverage = result.RequestedPointCount > 0 && result.ReturnedPointCount >= result.RequestedPointCount;
        result.ReturnedRange = result.HourlyData.Count > 0
            ? new WeatherRangeMetadata
            {
                StartTime = result.HourlyData.MinBy(static item => item.Time)?.Time,
                EndTime = result.HourlyData.MaxBy(static item => item.Time)?.Time
            }
            : new WeatherRangeMetadata
            {
                StartTime = result.DailyData.MinBy(static item => item.Date)?.Date,
                EndTime = result.DailyData.MaxBy(static item => item.Date)?.Date
            };
    }

    private static int CountExpectedBuckets(DateTime startTime, DateTime endTime, string granularity)
    {
        return granularity switch
        {
            "daily" or "fixed_time_slice" => Math.Max((endTime.Date - startTime.Date).Days + 1, 1),
            "weekly" => CountWeeklyBuckets(startTime, endTime),
            _ => Math.Max((int)Math.Floor((endTime - startTime).TotalHours) + 1, 1)
        };
    }

    private static int CountWeeklyBuckets(DateTime startTime, DateTime endTime)
    {
        var current = StartOfWeek(startTime);
        var last = StartOfWeek(endTime);
        var count = 0;

        while (current <= last)
        {
            count += 1;
            current = current.AddDays(7);
        }

        return Math.Max(count, 1);
    }

    private static string BuildProcessedSummary(WeatherQueryResult result, string effectiveGranularity)
    {
        if (result.HourlyData.Count > 0)
        {
            var first = result.HourlyData[0];
            if (effectiveGranularity.Equals("fixed_time_slice", StringComparison.OrdinalIgnoreCase) && result.HourlyData.Count == 1)
            {
                return $"{result.LocationName}: {first.Time:yyyy-MM-dd HH:mm}, {BuildPrimarySampleLabel(result.RequestedElements, first)}";
            }

            var scope = effectiveGranularity.Equals("fixed_time_slice", StringComparison.OrdinalIgnoreCase)
                ? "fixed-time slice records"
                : $"{effectiveGranularity} records";
            return $"{result.LocationName}: {result.ReturnedPointCount}/{result.RequestedPointCount} {scope}, {BuildPrimarySampleLabel(result.RequestedElements, first)}";
        }

        if (result.DailyData.Count > 0)
        {
            var first = result.DailyData[0];
            return $"{result.LocationName}: {result.ReturnedPointCount}/{result.RequestedPointCount} {effectiveGranularity} records, {BuildPrimarySampleLabel(result.RequestedElements, first)}";
        }

        return result.Summary ?? $"{result.LocationName} weather query succeeded via {result.SourceName}";
    }

    private static string BuildPrimarySampleLabel(IReadOnlyList<string> requestedElements, HourlyWeatherData hour)
    {
        foreach (var element in requestedElements)
        {
            var formatted = element.ToLowerInvariant() switch
            {
                "temperature" when hour.Temperature.HasValue => $"{hour.Temperature.Value:0.##}C",
                "humidity" when hour.Humidity.HasValue => $"{hour.Humidity.Value:0.##}%",
                "precipitation" when hour.Precipitation.HasValue => $"{hour.Precipitation.Value:0.##} mm",
                "wind_speed" when hour.WindSpeed.HasValue => $"{hour.WindSpeed.Value:0.##} km/h",
                "pressure" when hour.Pressure.HasValue => $"{hour.Pressure.Value:0.##} hPa",
                "visibility" when hour.Visibility.HasValue => $"{hour.Visibility.Value:0.##} m",
                "cloud_cover" when hour.CloudCover.HasValue => $"{hour.CloudCover.Value:0.##}%",
                "uv_index" when hour.UvIndex.HasValue => $"UV {hour.UvIndex.Value:0.##}",
                "evapotranspiration" when hour.Evapotranspiration.HasValue => $"{hour.Evapotranspiration.Value:0.##} mm",
                _ => null
            };

            if (!string.IsNullOrWhiteSpace(formatted))
            {
                return hour.WeatherCondition is { Length: > 0 }
                    ? $"{hour.WeatherCondition}, {formatted}"
                    : formatted;
            }
        }

        return hour.WeatherCondition ?? "weather sample available";
    }

    private static string BuildPrimarySampleLabel(IReadOnlyList<string> requestedElements, DailyWeatherData day)
    {
        foreach (var element in requestedElements)
        {
            var formatted = element.ToLowerInvariant() switch
            {
                "temperature" when day.TemperatureAvg.HasValue || day.TemperatureMax.HasValue || day.TemperatureMin.HasValue
                    => $"avg {day.TemperatureAvg:0.##}C, max {day.TemperatureMax:0.##}C, min {day.TemperatureMin:0.##}C",
                "humidity" when day.HumidityAvg.HasValue => $"avg humidity {day.HumidityAvg.Value:0.##}%",
                "precipitation" when day.TotalPrecipitation.HasValue => $"{day.TotalPrecipitation.Value:0.##} mm",
                "wind_speed" when day.WindSpeedMax.HasValue => $"max wind {day.WindSpeedMax.Value:0.##} km/h",
                "uv_index" when day.UvIndexMax.HasValue => $"UV max {day.UvIndexMax.Value:0.##}",
                "evapotranspiration" when day.Evapotranspiration.HasValue => $"{day.Evapotranspiration.Value:0.##} mm",
                _ => null
            };

            if (!string.IsNullOrWhiteSpace(formatted))
            {
                return day.WeatherCondition is { Length: > 0 }
                    ? $"{day.WeatherCondition}, {formatted}"
                    : formatted;
            }
        }

        return day.WeatherCondition ?? "weather sample available";
    }

    private static double? Average(IEnumerable<double?> values)
    {
        var materialized = values.Where(static value => value.HasValue).Select(static value => value!.Value).ToList();
        return materialized.Count == 0 ? null : materialized.Average();
    }

    private static double? ApplyNumericAggregation(IEnumerable<double?> values, string? requestedAggregation, string fallbackAggregation)
    {
        var aggregation = string.IsNullOrWhiteSpace(requestedAggregation)
            ? fallbackAggregation
            : requestedAggregation.Trim().ToLowerInvariant();

        return aggregation switch
        {
            "sum" => Sum(values),
            "max" => Max(values),
            "min" => Min(values),
            _ => Average(values)
        };
    }

    private static double? Sum(IEnumerable<double?> values)
    {
        var materialized = values.Where(static value => value.HasValue).Select(static value => value!.Value).ToList();
        return materialized.Count == 0 ? null : materialized.Sum();
    }

    private static double? Max(IEnumerable<double?> values)
    {
        var materialized = values.Where(static value => value.HasValue).Select(static value => value!.Value).ToList();
        return materialized.Count == 0 ? null : materialized.Max();
    }

    private static double? Min(IEnumerable<double?> values)
    {
        var materialized = values.Where(static value => value.HasValue).Select(static value => value!.Value).ToList();
        return materialized.Count == 0 ? null : materialized.Min();
    }

    private static string ResolveRequestedAggregation(WeatherQueryResult source, string? originalQuery)
    {
        var requested = source.RequestedTask?.Processing?.RequestedAggregation;
        if (!string.IsNullOrWhiteSpace(requested))
        {
            return requested.Trim().ToLowerInvariant();
        }

        var inferred = WeatherTaskRequestFactory.InferProcessingOptions(originalQuery).RequestedAggregation;
        if (!string.IsNullOrWhiteSpace(inferred))
        {
            return inferred.Trim().ToLowerInvariant();
        }

        return "mean";
    }
}
