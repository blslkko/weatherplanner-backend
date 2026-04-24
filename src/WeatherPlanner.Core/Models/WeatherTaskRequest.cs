using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WeatherPlanner.Core.Models;

public class WeatherTaskRequest
{
    public WeatherTaskTarget Target { get; set; } = new();
    public WeatherTaskTimeRange TimeRange { get; set; } = new();
    public string QueryMode { get; set; } = "realtime";
    public string Granularity { get; set; } = "hourly";
    public List<string> Elements { get; set; } = [];
    public WeatherTaskProcessingOptions Processing { get; set; } = new();
    public WeatherTaskComparisonOptions Comparison { get; set; } = new();
    public WeatherTaskOutputOptions Output { get; set; } = new();
    public WeatherTaskExecutionPolicy ExecutionPolicy { get; set; } = new();
    public WeatherTaskUnitPreferences UnitPreferences { get; set; } = new();
    public int Days { get; set; } = 1;
}

public class WeatherTaskTarget
{
    public string? City { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? LocationName { get; set; }
}

public class WeatherTaskTimeRange
{
    public DateTime? StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public string TimeZone { get; set; } = "Asia/Shanghai";
    public string Mode { get; set; } = "explicit_range";
    public string? RelativePreset { get; set; }
}

public class WeatherTaskComparisonOptions
{
    public bool Enabled { get; set; }
    public string Dimension { get; set; } = "city";
    public string Granularity { get; set; } = "hourly";
    public List<string> Elements { get; set; } = [];
}

public class WeatherTaskOutputOptions
{
    public bool IncludeSummary { get; set; } = true;
    public bool IncludeHourly { get; set; } = true;
    public bool IncludeDaily { get; set; } = true;
    public bool IncludeMetadata { get; set; } = true;
    public List<string> Artifacts { get; set; } = ["summary", "json", "csv"];
}

public class WeatherTaskExecutionPolicy
{
    public bool AllowFallback { get; set; } = true;
    public bool RequireCompleteCoverage { get; set; }
}

public class WeatherTaskUnitPreferences
{
    public Dictionary<string, string> PreferredUnitByElement { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool ApplyToArtifacts { get; set; } = true;
    public bool ApplyToVisualizations { get; set; } = true;
    public bool ApplyToSummaries { get; set; } = true;
}

public class WeatherTaskProcessingOptions
{
    public string Mode { get; set; } = "raw";
    public string? FixedTimeSlice { get; set; }
    public string? RequestedAggregation { get; set; }
}

public static class WeatherTaskRequestFactory
{
    public static WeatherTaskRequest FromParameters(
        IDictionary<string, object>? parameters,
        IDictionary<string, object>? standardParameters = null,
        string? userQuery = null)
    {
        var merged = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (standardParameters != null)
        {
            foreach (var pair in standardParameters)
            {
                merged[pair.Key] = pair.Value;
            }
        }

        if (parameters != null)
        {
            foreach (var pair in parameters)
            {
                merged[pair.Key] = pair.Value;
            }
        }

        var queryMode = GetString(merged, "timeType") ?? InferQueryMode(userQuery, merged);
        var days = GetInt(merged, "days") ?? (string.Equals(queryMode, "realtime", StringComparison.OrdinalIgnoreCase) ? 1 : 7);
        var (startTime, endTime, timeRangeMode, relativePreset) = ResolveTimeRange(queryMode, merged, userQuery, days);
        var city = GetString(merged, "city");
        var locationName = GetString(merged, "locationName") ?? city;
        var latitude = GetDouble(merged, "latitude");
        var longitude = GetDouble(merged, "longitude");

        if ((latitude == null || longitude == null) && TryExtractCoordinates(city, out var parsedLatitude, out var parsedLongitude))
        {
            latitude = parsedLatitude;
            longitude = parsedLongitude;
            locationName ??= $"{parsedLatitude:F4},{parsedLongitude:F4}";
        }

        if ((latitude == null || longitude == null) && !string.IsNullOrWhiteSpace(userQuery) && TryExtractCoordinates(userQuery, out parsedLatitude, out parsedLongitude))
        {
            latitude = parsedLatitude;
            longitude = parsedLongitude;
            locationName ??= $"{parsedLatitude:F4},{parsedLongitude:F4}";
            city ??= $"{parsedLatitude.ToString("0.####", CultureInfo.InvariantCulture)},{parsedLongitude.ToString("0.####", CultureInfo.InvariantCulture)}";
        }

        var elements = GetStringList(merged, "requiredParameters");
        if (elements.Count == 0)
        {
            elements = InferElements(userQuery);
        }

        var unitPreferences = BuildUnitPreferences(merged, userQuery, elements);

        var artifacts = GetStringList(merged, "artifacts");
        if (artifacts.Count == 0)
        {
            var lowerQuery = userQuery?.ToLowerInvariant() ?? string.Empty;
            var defaultArtifacts = new List<string> { "summary", "json", "csv" };
            if (lowerQuery.Contains("图") || lowerQuery.Contains("图表") || lowerQuery.Contains("趋势图") || lowerQuery.Contains("chart"))
            {
                defaultArtifacts.Add("chart_png");
            }

            artifacts = defaultArtifacts;
        }

        var processing = BuildProcessingOptions(merged, userQuery);
        var resolvedGranularity = GetString(merged, "granularity")
            ?? ResolveGranularity(processing, queryMode);

        return new WeatherTaskRequest
        {
            Target = new WeatherTaskTarget
            {
                City = city,
                Latitude = latitude,
                Longitude = longitude,
                LocationName = locationName
            },
            TimeRange = new WeatherTaskTimeRange
            {
                StartTime = startTime,
                EndTime = endTime,
                TimeZone = GetString(merged, "timeZone") ?? "Asia/Shanghai",
                Mode = timeRangeMode,
                RelativePreset = relativePreset
            },
            QueryMode = queryMode,
            Granularity = resolvedGranularity,
            Elements = elements.ToList(),
            Processing = processing,
            Comparison = new WeatherTaskComparisonOptions
            {
                Enabled = GetBool(merged, "comparisonEnabled") ?? ShouldEnableComparison(userQuery),
                Dimension = GetString(merged, "comparisonDimension") ?? "city",
                Granularity = GetString(merged, "comparisonGranularity") ?? "hourly",
                Elements = (GetStringList(merged, "comparisonElements").Count > 0
                    ? GetStringList(merged, "comparisonElements")
                    : ["temperature"]).ToList()
            },
            Output = new WeatherTaskOutputOptions
            {
                IncludeSummary = GetBool(merged, "includeSummary") ?? true,
                IncludeHourly = GetBool(merged, "includeHourly") ?? true,
                IncludeDaily = GetBool(merged, "includeDaily") ?? true,
                IncludeMetadata = GetBool(merged, "includeMetadata") ?? true,
                Artifacts = artifacts.ToList()
            },
            ExecutionPolicy = new WeatherTaskExecutionPolicy
            {
                AllowFallback = GetBool(merged, "allowFallback") ?? true,
                RequireCompleteCoverage = GetBool(merged, "requireCompleteCoverage") ?? false
            },
            UnitPreferences = unitPreferences,
            Days = days
        };
    }

    public static Dictionary<string, object> ToParameterDictionary(WeatherTaskRequest task)
    {
        var parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["timeType"] = task.QueryMode,
            ["granularity"] = task.Granularity,
            ["days"] = task.Days,
            ["timeZone"] = task.TimeRange.TimeZone,
            ["timeRangeMode"] = task.TimeRange.Mode,
            ["includeSummary"] = task.Output.IncludeSummary,
            ["includeHourly"] = task.Output.IncludeHourly,
            ["includeDaily"] = task.Output.IncludeDaily,
            ["includeMetadata"] = task.Output.IncludeMetadata,
            ["comparisonEnabled"] = task.Comparison.Enabled,
            ["comparisonDimension"] = task.Comparison.Dimension,
            ["comparisonGranularity"] = task.Comparison.Granularity,
            ["allowFallback"] = task.ExecutionPolicy.AllowFallback,
            ["requireCompleteCoverage"] = task.ExecutionPolicy.RequireCompleteCoverage
        };

        if (!string.IsNullOrWhiteSpace(task.Target.City))
        {
            parameters["city"] = task.Target.City!;
        }

        if (!string.IsNullOrWhiteSpace(task.Target.LocationName))
        {
            parameters["locationName"] = task.Target.LocationName!;
        }

        if (task.Target.Latitude.HasValue)
        {
            parameters["latitude"] = task.Target.Latitude.Value;
        }

        if (task.Target.Longitude.HasValue)
        {
            parameters["longitude"] = task.Target.Longitude.Value;
        }

        if (task.TimeRange.StartTime.HasValue)
        {
            parameters["startTime"] = task.TimeRange.StartTime.Value.ToString("O");
        }

        if (task.TimeRange.EndTime.HasValue)
        {
            parameters["endTime"] = task.TimeRange.EndTime.Value.ToString("O");
        }

        if (task.Elements.Count > 0)
        {
            parameters["requiredParameters"] = task.Elements.ToArray();
        }

        if (!string.IsNullOrWhiteSpace(task.Processing.Mode) &&
            !string.Equals(task.Processing.Mode, "raw", StringComparison.OrdinalIgnoreCase))
        {
            parameters["processingMode"] = task.Processing.Mode;
        }

        if (!string.IsNullOrWhiteSpace(task.Processing.FixedTimeSlice))
        {
            parameters["fixedTimeSlice"] = task.Processing.FixedTimeSlice!;
        }

        if (!string.IsNullOrWhiteSpace(task.Processing.RequestedAggregation))
        {
            parameters["requestedAggregation"] = task.Processing.RequestedAggregation!;
        }

        if (task.TimeRange.RelativePreset is not null)
        {
            parameters["relativePreset"] = task.TimeRange.RelativePreset;
        }

        if (task.UnitPreferences.PreferredUnitByElement.Count > 0)
        {
            parameters["preferredUnits"] = new Dictionary<string, string>(task.UnitPreferences.PreferredUnitByElement, StringComparer.OrdinalIgnoreCase);
            parameters["applyUnitsToArtifacts"] = task.UnitPreferences.ApplyToArtifacts;
            parameters["applyUnitsToVisualizations"] = task.UnitPreferences.ApplyToVisualizations;
            parameters["applyUnitsToSummaries"] = task.UnitPreferences.ApplyToSummaries;
        }

        if (task.Comparison.Elements.Count > 0)
        {
            parameters["comparisonElements"] = task.Comparison.Elements.ToArray();
        }

        if (task.Output.Artifacts.Count > 0)
        {
            parameters["artifacts"] = task.Output.Artifacts.ToArray();
        }

        return parameters;
    }

    public static WeatherTaskProcessingOptions InferProcessingOptions(string? userQuery)
    {
        return BuildProcessingOptions(null, userQuery);
    }

    public static WeatherTaskUnitPreferences InferUnitPreferences(
        string? userQuery,
        IReadOnlyCollection<string>? elements = null,
        WeatherTaskUnitPreferences? currentPreferences = null)
    {
        return BuildUnitPreferences(null, userQuery, elements, currentPreferences);
    }

    public static bool TryExtractFixedTimeSlice(string? userQuery, out string value)
    {
        value = string.Empty;
        if (string.IsNullOrWhiteSpace(userQuery))
        {
            return false;
        }

        var match = Regex.Match(
            userQuery,
            @"(?:每天|每日).{0,6}?(?<hour>\d{1,2})(?:[:：时点](?<minute>\d{1,2}))?\s*(?:点|时)?",
            RegexOptions.IgnoreCase);

        if (match.Success)
        {
            var minute = match.Groups["minute"].Success ? match.Groups["minute"].Value.PadLeft(2, '0') : "00";
            value = $"{match.Groups["hour"].Value.PadLeft(2, '0')}:{minute}";
            return true;
        }

        match = Regex.Match(
            userQuery,
            @"(?:each day|every day|daily).{0,16}?(?:at\s+)?(?<hour>\d{1,2})(?::(?<minute>\d{1,2}))?",
            RegexOptions.IgnoreCase);

        if (match.Success)
        {
            var englishMinute = match.Groups["minute"].Success ? match.Groups["minute"].Value.PadLeft(2, '0') : "00";
            value = $"{match.Groups["hour"].Value.PadLeft(2, '0')}:{englishMinute}";
            return true;
        }

        match = Regex.Match(
            userQuery,
            @"(?:at\s+)?(?<hour>\d{1,2})(?::(?<minute>\d{1,2}))?.{0,16}?(?:each day|every day|daily)",
            RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            return false;
        }

        var trailingMinute = match.Groups["minute"].Success ? match.Groups["minute"].Value.PadLeft(2, '0') : "00";
        value = $"{match.Groups["hour"].Value.PadLeft(2, '0')}:{trailingMinute}";
        return true;
    }

    private static string InferQueryMode(string? userQuery, IDictionary<string, object> merged)
    {
        var lowerQuery = userQuery?.ToLowerInvariant() ?? string.Empty;
        if (lowerQuery.Contains("昨天") || lowerQuery.Contains("昨日"))
        {
            return "historical";
        }

        if (lowerQuery.Contains("历史") || lowerQuery.Contains("过去") || lowerQuery.Contains("上周") || lowerQuery.Contains("去年")
            || lowerQuery.Contains("historical") || lowerQuery.Contains("past") || lowerQuery.Contains("last week") || lowerQuery.Contains("last month") || lowerQuery.Contains("last year"))
        {
            return "historical";
        }

        if (lowerQuery.Contains("明天") || lowerQuery.Contains("明日") || lowerQuery.Contains("后天") || lowerQuery.Contains("预报") || lowerQuery.Contains("未来") || lowerQuery.Contains("下周")
            || lowerQuery.Contains("forecast") || lowerQuery.Contains("future") || lowerQuery.Contains("next week") || lowerQuery.Contains("next month"))
        {
            return "forecast";
        }

        if (!string.IsNullOrWhiteSpace(userQuery) && TryExtractSingleDateTime(userQuery, DateTime.Now.Date, out var explicitDate))
        {
            return explicitDate.Date < DateTime.Now.Date ? "historical"
                : explicitDate.Date > DateTime.Now.Date ? "forecast"
                : "realtime";
        }

        if (!string.IsNullOrWhiteSpace(userQuery) && TryExtractRelativeHourOffsetTimePoint(userQuery, out var relativeHourTime))
        {
            return relativeHourTime < DateTime.Now ? "historical" : "forecast";
        }

        return GetString(merged, "timeType") ?? "realtime";
    }

    private static WeatherTaskProcessingOptions BuildProcessingOptions(IDictionary<string, object>? merged, string? userQuery)
    {
        var mode = merged == null ? null : GetString(merged, "processingMode");
        var fixedTimeSlice = merged == null ? null : GetString(merged, "fixedTimeSlice");
        var requestedAggregation = merged == null ? null : GetString(merged, "requestedAggregation");

        if (string.IsNullOrWhiteSpace(mode))
        {
            if (TryExtractFixedTimeSlice(userQuery, out var extractedSlice))
            {
                mode = "fixed_time_slice";
                fixedTimeSlice = extractedSlice;
            }
            else if (TryExtractSingleTimePointSlice(userQuery, out var singlePointSlice))
            {
                mode = "fixed_time_slice";
                fixedTimeSlice = singlePointSlice;
            }
            else if (ContainsAny(
                userQuery,
                "按周累计",
                "周累计",
                "每周累计",
                "按周总量",
                "每周总量",
                "weekly total",
                "weekly totals",
                "aggregate weekly totals",
                "weekly accumulation"))
            {
                mode = "aggregate_weekly";
                requestedAggregation = "sum";
            }
            else if (ContainsAny(userQuery, "按周平均", "周平均", "按周汇总", "按周聚合", "每周平均", "weekly average", "weekly averages", "aggregate weekly", "weekly aggregation"))
            {
                mode = "aggregate_weekly";
                requestedAggregation = "mean";
            }
            else if (ContainsAny(
                userQuery,
                "按日累计",
                "日累计",
                "按天累计",
                "每天累计",
                "按日总量",
                "每日总量",
                "daily total",
                "daily totals",
                "aggregate daily totals",
                "daily accumulation"))
            {
                mode = "aggregate_daily";
                requestedAggregation = "sum";
            }
            else if (ContainsAny(userQuery, "按日平均", "日平均", "按天平均", "每天平均", "按日汇总", "按天汇总", "按日聚合", "按天聚合", "daily average", "daily averages", "aggregate daily", "daily aggregation"))
            {
                mode = "aggregate_daily";
                requestedAggregation = "mean";
            }
        }

        return new WeatherTaskProcessingOptions
        {
            Mode = string.IsNullOrWhiteSpace(mode) ? "raw" : mode!,
            FixedTimeSlice = fixedTimeSlice,
            RequestedAggregation = requestedAggregation
        };
    }

    private static string ResolveGranularity(WeatherTaskProcessingOptions processing, string queryMode)
    {
        return processing.Mode switch
        {
            "aggregate_daily" => "daily",
            "aggregate_weekly" => "weekly",
            "fixed_time_slice" => "hourly",
            _ => queryMode.Equals("realtime", StringComparison.OrdinalIgnoreCase) ? "hourly" : "hourly"
        };
    }

    private static bool ContainsAny(string? value, params string[] tokens)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return tokens.Any(token => value.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static (DateTime StartTime, DateTime EndTime, string Mode, string? RelativePreset) ResolveTimeRange(string queryMode, IDictionary<string, object> merged, string? userQuery, int days)
    {
        string? relativePreset;
        if (TryGetDateTime(merged, "startTime", out var startTime) && TryGetDateTime(merged, "endTime", out var endTime))
        {
            return (startTime, endTime, "explicit_range", null);
        }

        if (!string.IsNullOrWhiteSpace(userQuery) && TryExtractTimeRange(userQuery, DateTime.Now.Date, out startTime, out endTime))
        {
            return (startTime, endTime, "explicit_range", null);
        }

        if (!string.IsNullOrWhiteSpace(userQuery)
            && TryExtractCalendarMonthRange(userQuery, DateTime.Now.Date, out startTime, out endTime, out relativePreset))
        {
            return (startTime, endTime, "calendar_period", relativePreset);
        }

        if (!string.IsNullOrWhiteSpace(userQuery)
            && TryExtractSingleTimePoint(userQuery, DateTime.Now.Date, out var singlePointTime))
        {
            return (singlePointTime.Date, singlePointTime.Date, "single_time_point", ResolveRelativePresetForSingleTimePoint(userQuery));
        }

        if (!string.IsNullOrWhiteSpace(userQuery)
            && queryMode.Equals("forecast", StringComparison.OrdinalIgnoreCase)
            && TryExtractRelativeWindow(userQuery, DateTime.Now.Date, isForecast: true, out startTime, out endTime, out relativePreset))
        {
            return (startTime, endTime, "relative_period", relativePreset);
        }

        if (!string.IsNullOrWhiteSpace(userQuery)
            && queryMode.Equals("historical", StringComparison.OrdinalIgnoreCase)
            && TryExtractRelativeWindow(userQuery, DateTime.Now.Date, isForecast: false, out startTime, out endTime, out relativePreset))
        {
            return (startTime, endTime, "relative_period", relativePreset);
        }

        if (!string.IsNullOrWhiteSpace(userQuery) && TryExtractSingleDateTime(userQuery, DateTime.Now.Date, out var singleDate))
        {
            return (singleDate.Date, singleDate.Date, "explicit_range", null);
        }

        var today = DateTime.Now.Date;
        if (!string.IsNullOrWhiteSpace(userQuery))
        {
            var lowerQuery = userQuery.ToLowerInvariant();
            if (lowerQuery.Contains("昨天") || lowerQuery.Contains("昨日"))
            {
                var targetDate = today.AddDays(-1);
                return (targetDate, targetDate, "relative_period", "yesterday");
            }

            if (lowerQuery.Contains("上周"))
            {
                var (weekStart, weekEnd) = GetLastFullWeekRange(today);
                return (weekStart, weekEnd, "calendar_period", "last_week");
            }

            if (lowerQuery.Contains("最近7天") || lowerQuery.Contains("最近七天"))
            {
                return (today.AddDays(-6), today, "relative_period", "last_7_days");
            }

            if (lowerQuery.Contains("明日") || lowerQuery.Contains("明天"))
            {
                var targetDate = today.AddDays(1);
                return (targetDate, targetDate, "relative_period", "tomorrow");
            }

            if (lowerQuery.Contains("后天"))
            {
                var targetDate = today.AddDays(2);
                return (targetDate, targetDate, "relative_period", "day_after_tomorrow");
            }

            if (lowerQuery.Contains("今天") || lowerQuery.Contains("今日"))
            {
                return (today, today, "relative_period", "today");
            }
        }

        var now = DateTime.Now;
        return queryMode.ToLowerInvariant() switch
        {
            "historical" => (now.Date.AddDays(-Math.Max(days, 1) + 1), now.Date, "relative_period", "past_window"),
            "forecast" => (now.Date, now.Date.AddDays(Math.Max(days - 1, 0)), "relative_period", "forecast_window"),
            _ => (now, now, "explicit_range", null)
        };
    }

    private static IReadOnlyList<string> InferElements(string? userQuery)
    {
        if (string.IsNullOrWhiteSpace(userQuery))
        {
            return ["temperature", "humidity", "wind_speed", "precipitation"];
        }

        var lowerQuery = userQuery.ToLowerInvariant();
        var elements = new List<string>();
        if (lowerQuery.Contains("湿度") || lowerQuery.Contains("humidity")) elements.Add("humidity");
        if (lowerQuery.Contains("气压") || lowerQuery.Contains("pressure")) elements.Add("pressure");
        if (lowerQuery.Contains("风") || lowerQuery.Contains("wind")) elements.Add("wind_speed");
        if (lowerQuery.Contains("降水") || lowerQuery.Contains("下雨") || lowerQuery.Contains("precipitation")) elements.Add("precipitation");
        if (lowerQuery.Contains("温度") || lowerQuery.Contains("气温") || lowerQuery.Contains("temperature")) elements.Add("temperature");
        if (lowerQuery.Contains("体感") || lowerQuery.Contains("体感温度") || lowerQuery.Contains("apparent temperature")) elements.Add("apparent_temperature");
        if (lowerQuery.Contains("露点")) elements.Add("dew_point");
        if (lowerQuery.Contains("热指数")) elements.Add("heat_index");
        if (lowerQuery.Contains("风寒")) elements.Add("wind_chill");
        if (lowerQuery.Contains("能见度") || lowerQuery.Contains("visibility")) elements.Add("visibility");
        if (lowerQuery.Contains("紫外线") || lowerQuery.Contains("uv")) elements.Add("uv_index");
        if (lowerQuery.Contains("云量") || lowerQuery.Contains("云层") || lowerQuery.Contains("云覆盖") || lowerQuery.Contains("cloud cover") || lowerQuery.Contains("cloud_cover")) elements.Add("cloud_cover");
        if (lowerQuery.Contains("空气质量") || lowerQuery.Contains("aqi")) elements.Add("air_quality");
        if (lowerQuery.Contains("花粉")) elements.Add("pollen");
        if (lowerQuery.Contains("蒸散") || lowerQuery.Contains("蒸散量") || lowerQuery.Contains("et0")) elements.Add("evapotranspiration");

        return elements.Count > 0 ? elements : ["temperature", "humidity", "wind_speed", "precipitation"];
    }

    private static bool ShouldEnableComparison(string? userQuery)
    {
        var lowerQuery = userQuery?.ToLowerInvariant() ?? string.Empty;
        return lowerQuery.Contains("对比") || lowerQuery.Contains("比较") || lowerQuery.Contains("分析");
    }

    private static (DateTime StartTime, DateTime EndTime) GetLastFullWeekRange(DateTime today)
    {
        var daysSinceMonday = ((int)today.DayOfWeek + 6) % 7;
        var currentWeekMonday = today.AddDays(-daysSinceMonday);
        var lastWeekMonday = currentWeekMonday.AddDays(-7);
        var lastWeekSunday = currentWeekMonday.AddDays(-1);
        return (lastWeekMonday, lastWeekSunday);
    }

    private static bool TryExtractTimeRange(string query, DateTime baseDate, out DateTime startTime, out DateTime endTime)
    {
        startTime = default;
        endTime = default;
        foreach (var separator in new[] { "到", "至", "-", "~", "～" })
        {
            var separatorIndex = query.IndexOf(separator, StringComparison.Ordinal);
            if (separatorIndex < 0)
            {
                continue;
            }

            var left = query[..separatorIndex];
            var right = query[(separatorIndex + separator.Length)..];
            if (TryExtractDateTimeFromSegment(left, baseDate, true, out startTime)
                && TryExtractDateTimeFromSegment(right, baseDate, false, out endTime)
                && endTime >= startTime)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryExtractSingleDateTime(string segment, DateTime baseDate, out DateTime value)
    {
        return TryExtractDateTimeFromSegment(segment, baseDate, preferLastMatch: false, out value);
    }

    private static bool TryExtractSingleTimePoint(string? userQuery, DateTime baseDate, out DateTime value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(userQuery) || TryExtractFixedTimeSlice(userQuery, out _))
        {
            return false;
        }

        if (TryExtractRelativeHourOffsetTimePoint(userQuery, out var relativeHourValue))
        {
            value = relativeHourValue;
            return true;
        }

        if (TryExtractDateToken(userQuery, baseDate, out var date)
            && TryExtractClockTime(userQuery, out var hour, out var minute))
        {
            value = date.AddHours(hour).AddMinutes(minute);
            return true;
        }

        if (TryExtractDateToken(userQuery, baseDate, out date)
            && TryExtractApproximateClockTime(userQuery, out hour, out minute))
        {
            value = date.AddHours(hour).AddMinutes(minute);
            return true;
        }

        if (!TryExtractSingleDateTime(userQuery, baseDate, out var candidate) || candidate.TimeOfDay == TimeSpan.Zero)
        {
            return false;
        }

        value = candidate;
        return true;
    }

    private static bool TryExtractSingleTimePointSlice(string? userQuery, out string value)
    {
        value = string.Empty;
        if (!TryExtractSingleTimePoint(userQuery, DateTime.Now.Date, out var candidate))
        {
            return false;
        }

        value = candidate.ToString("HH:mm", CultureInfo.InvariantCulture);
        return true;
    }

    private static string? ResolveRelativePresetForSingleTimePoint(string? userQuery)
    {
        if (string.IsNullOrWhiteSpace(userQuery))
        {
            return null;
        }

        var lowerQuery = userQuery.ToLowerInvariant();
        if (lowerQuery.Contains("昨天") || lowerQuery.Contains("昨日"))
        {
            return "yesterday";
        }

        if (lowerQuery.Contains("明日") || lowerQuery.Contains("明天"))
        {
            return "tomorrow";
        }

        if (lowerQuery.Contains("后天"))
        {
            return "day_after_tomorrow";
        }

        if (lowerQuery.Contains("今天") || lowerQuery.Contains("今日"))
        {
            return "today";
        }

        if (TryExtractRelativeHourOffset(userQuery, out var hoursOffset))
        {
            return hoursOffset >= 0
                ? $"plus_{hoursOffset}_hours"
                : $"minus_{Math.Abs(hoursOffset)}_hours";
        }

        return null;
    }

    private static bool TryExtractRelativeHourOffsetTimePoint(string query, out DateTime value)
    {
        value = default;
        if (!TryExtractRelativeHourOffset(query, out var hoursOffset))
        {
            return false;
        }

        var now = DateTime.Now;
        var snapped = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Kind);
        value = snapped.AddHours(hoursOffset);
        return true;
    }

    private static bool TryExtractRelativeHourOffset(string query, out int hoursOffset)
    {
        hoursOffset = 0;
        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        var match = Regex.Match(
            query,
            @"(?<count>\d+|[一二两三四五六七八九十百]+)\s*个?\s*小时\s*(?<direction>后|之后|前)",
            RegexOptions.IgnoreCase);

        if (!match.Success || !TryParseChineseOrArabicNumber(match.Groups["count"].Value, out var count) || count <= 0)
        {
            return false;
        }

        hoursOffset = match.Groups["direction"].Value switch
        {
            "前" => -count,
            _ => count
        };

        return true;
    }

    private static bool TryExtractDateTimeFromSegment(string segment, DateTime baseDate, bool preferLastMatch, out DateTime value)
    {
        value = default;
        var pattern = @"(?<date>\d{4}年\d{1,2}月\d{1,2}日|\d{1,2}月\d{1,2}日|今天|今日|昨天|昨日|明天|明日|后天|大后天|\d{1,2}日)?\s*(?<period>凌晨|早上|早晨|清晨|上午|中午|下午|傍晚|晚上|夜里|晚间)?\s*(?<hour>\d{1,2})?\s*(?:点|时|:)?\s*(?<minute>\d{1,2})?";
        var matches = Regex.Matches(segment, pattern)
            .Cast<Match>()
            .Where(match => match.Success && IsMeaningfulTemporalMatch(match))
            .ToList();

        if (matches.Count == 0)
        {
            return false;
        }

        var orderedMatches = preferLastMatch ? matches.AsEnumerable().Reverse() : matches;
        foreach (var match in orderedMatches)
        {
            if (TryBuildDateTime(match, baseDate, out value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryExtractDateToken(string segment, DateTime baseDate, out DateTime date)
    {
        date = default;
        var match = Regex.Match(segment, @"(?<date>\d{4}年\d{1,2}月\d{1,2}日|\d{1,2}月\d{1,2}日|今天|今日|昨天|昨日|明天|明日|后天|大后天|\d{1,2}日)");
        if (!match.Success)
        {
            return false;
        }

        date = ResolveDateToken(match.Groups["date"].Value, baseDate);
        return true;
    }

    private static bool TryExtractClockTime(string segment, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        var match = Regex.Match(segment, @"(?<hour>\d{1,2})\s*(?:[:：时点](?<minute>\d{1,2}))?\s*(?:点|时)?");
        if (!match.Success || !int.TryParse(match.Groups["hour"].Value, CultureInfo.InvariantCulture, out hour))
        {
            return false;
        }

        minute = match.Groups["minute"].Success
            && int.TryParse(match.Groups["minute"].Value, CultureInfo.InvariantCulture, out var parsedMinute)
            ? parsedMinute
            : 0;
        return hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
    }

    private static bool TryExtractApproximateClockTime(string segment, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        if (string.IsNullOrWhiteSpace(segment))
        {
            return false;
        }

        if (ContainsAny(segment, "中午", "noon"))
        {
            hour = 12;
            return true;
        }

        if (ContainsAny(segment, "凌晨"))
        {
            hour = 3;
            return true;
        }

        if (ContainsAny(segment, "清晨", "早晨", "早上", "上午", "morning"))
        {
            hour = 9;
            return true;
        }

        if (ContainsAny(segment, "下午", "afternoon"))
        {
            hour = 15;
            return true;
        }

        if (ContainsAny(segment, "傍晚", "evening"))
        {
            hour = 18;
            return true;
        }

        if (ContainsAny(segment, "晚上", "夜里", "晚间", "tonight"))
        {
            hour = 20;
            return true;
        }

        return false;
    }

    private static DateTime ResolveDateToken(string dateToken, DateTime baseDate)
    {
        return dateToken switch
        {
            "今天" or "今日" or "" => baseDate,
            "昨天" or "昨日" => baseDate.AddDays(-1),
            "明天" or "明日" => baseDate.AddDays(1),
            "后天" => baseDate.AddDays(2),
            "大后天" => baseDate.AddDays(3),
            _ => ResolveDayOfMonth(dateToken, baseDate)
        };
    }

    private static bool TryBuildDateTime(Match match, DateTime baseDate, out DateTime value)
    {
        value = default;
        var dateToken = match.Groups["date"].Value;
        var periodToken = match.Groups["period"].Value;
        var hourToken = match.Groups["hour"].Value;
        var minuteToken = match.Groups["minute"].Value;

        if (string.IsNullOrWhiteSpace(dateToken) && string.IsNullOrWhiteSpace(hourToken))
        {
            return false;
        }

        var date = dateToken switch
        {
            "今天" or "今日" or "" => baseDate,
            "昨天" or "昨日" => baseDate.AddDays(-1),
            "明天" or "明日" => baseDate.AddDays(1),
            "后天" => baseDate.AddDays(2),
            "大后天" => baseDate.AddDays(3),
            _ => ResolveDayOfMonth(dateToken, baseDate)
        };

        var hour = 0;
        var minute = 0;
        if (!string.IsNullOrWhiteSpace(hourToken))
        {
            hour = int.Parse(hourToken, CultureInfo.InvariantCulture);
            minute = string.IsNullOrWhiteSpace(minuteToken) ? 0 : int.Parse(minuteToken, CultureInfo.InvariantCulture);
            hour = periodToken switch
            {
                "中午" when hour is >= 1 and < 11 => hour + 12,
                "下午" or "傍晚" or "晚上" or "夜里" or "晚间" when hour < 12 => hour + 12,
                "凌晨" when hour == 12 => 0,
                _ => hour
            };
        }

        value = date.AddHours(hour).AddMinutes(minute);
        return true;
    }

    private static bool IsMeaningfulTemporalMatch(Match match)
    {
        var dateToken = match.Groups["date"].Value;
        if (!string.IsNullOrWhiteSpace(dateToken))
        {
            return true;
        }

        var periodToken = match.Groups["period"].Value;
        if (!string.IsNullOrWhiteSpace(periodToken))
        {
            return true;
        }

        var value = match.Value;
        return value.Contains("点", StringComparison.Ordinal)
            || value.Contains("时", StringComparison.Ordinal)
            || value.Contains(':', StringComparison.Ordinal)
            || value.Contains('：', StringComparison.Ordinal);
    }

    private static DateTime ResolveDayOfMonth(string dateToken, DateTime baseDate)
    {
        var fullDateMatch = Regex.Match(dateToken, @"^(?<year>\d{4})年(?<month>\d{1,2})月(?<day>\d{1,2})日$");
        if (fullDateMatch.Success
            && int.TryParse(fullDateMatch.Groups["year"].Value, out var explicitYear)
            && int.TryParse(fullDateMatch.Groups["month"].Value, out var explicitMonth)
            && int.TryParse(fullDateMatch.Groups["day"].Value, out var explicitDay))
        {
            explicitDay = Math.Min(explicitDay, DateTime.DaysInMonth(explicitYear, explicitMonth));
            return new DateTime(explicitYear, explicitMonth, explicitDay);
        }

        var monthDayMatch = Regex.Match(dateToken, @"^(?<month>\d{1,2})月(?<day>\d{1,2})日$");
        if (monthDayMatch.Success
            && int.TryParse(monthDayMatch.Groups["month"].Value, out var month)
            && int.TryParse(monthDayMatch.Groups["day"].Value, out var monthDay))
        {
            var year = baseDate.Year;
            if (month < baseDate.Month || (month == baseDate.Month && monthDay < baseDate.Day))
            {
                year += 1;
            }

            monthDay = Math.Min(monthDay, DateTime.DaysInMonth(year, month));
            return new DateTime(year, month, monthDay);
        }

        var dayText = dateToken.Replace("日", string.Empty, StringComparison.Ordinal);
        if (!int.TryParse(dayText, out var day))
        {
            return baseDate;
        }

        var currentYear = baseDate.Year;
        var currentMonth = baseDate.Month;
        if (day < baseDate.Day)
        {
            var nextMonth = baseDate.AddMonths(1);
            currentYear = nextMonth.Year;
            currentMonth = nextMonth.Month;
        }

        day = Math.Min(day, DateTime.DaysInMonth(currentYear, currentMonth));
        return new DateTime(currentYear, currentMonth, day);
    }

    private static bool TryExtractRelativeWindow(string query, DateTime baseDate, bool isForecast, out DateTime startTime, out DateTime endTime, out string relativePreset)
    {
        startTime = default;
        endTime = default;
        relativePreset = string.Empty;

        var pattern = isForecast
            ? @"(?<prefix>未来|接下来|之后)\s*(?<count>\d+|[一二两三四五六七八九十百]+)\s*(?<unit>个月|月|周|星期|天)"
            : @"(?<prefix>过去|最近)\s*(?<count>\d+|[一二两三四五六七八九十百]+)\s*(?<unit>个月|月|周|星期|天)";

        var match = Regex.Match(query, pattern);
        if (!match.Success)
        {
            return false;
        }

        if (!TryParseChineseOrArabicNumber(match.Groups["count"].Value, out var count) || count <= 0)
        {
            return false;
        }

        var days = match.Groups["unit"].Value switch
        {
            "个月" or "月" => count * 30,
            "周" or "星期" => count * 7,
            "天" => count,
            _ => 0
        };

        if (days <= 0)
        {
            return false;
        }

        if (isForecast)
        {
            startTime = baseDate;
            endTime = baseDate.AddDays(days - 1);
            relativePreset = $"forecast_{days}_days";
        }
        else
        {
            startTime = baseDate.AddDays(-days + 1);
            endTime = baseDate;
            relativePreset = $"past_{days}_days";
        }

        return true;
    }

    private static bool TryExtractCalendarMonthRange(string query, DateTime baseDate, out DateTime startTime, out DateTime endTime, out string relativePreset)
    {
        startTime = default;
        endTime = default;
        relativePreset = string.Empty;

        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        var match = Regex.Match(
            query,
            @"(?:(?<year>\d{4})年|(?<relative>去年|今年|明年))\s*(?<month>\d{1,2})月(?!\d)",
            RegexOptions.IgnoreCase);

        if (!match.Success || !int.TryParse(match.Groups["month"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var month))
        {
            return false;
        }

        if (month < 1 || month > 12)
        {
            return false;
        }

        int year;
        if (int.TryParse(match.Groups["year"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var explicitYear))
        {
            year = explicitYear;
            relativePreset = $"calendar_month_{year}_{month:00}";
        }
        else
        {
            var relative = match.Groups["relative"].Value;
            year = relative switch
            {
                "去年" => baseDate.Year - 1,
                "明年" => baseDate.Year + 1,
                _ => baseDate.Year
            };
            relativePreset = relative switch
            {
                "去年" => $"last_year_month_{month:00}",
                "明年" => $"next_year_month_{month:00}",
                _ => $"this_year_month_{month:00}"
            };
        }

        startTime = new DateTime(year, month, 1, 0, 0, 0, baseDate.Kind);
        endTime = new DateTime(year, month, DateTime.DaysInMonth(year, month), 23, 0, 0, baseDate.Kind);
        return true;
    }

    private static bool TryParseChineseOrArabicNumber(string token, out int value)
    {
        if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        value = token switch
        {
            "一" => 1,
            "二" => 2,
            "两" => 2,
            "三" => 3,
            "四" => 4,
            "五" => 5,
            "六" => 6,
            "七" => 7,
            "八" => 8,
            "九" => 9,
            "十" => 10,
            "十一" => 11,
            "十二" => 12,
            "十三" => 13,
            "十四" => 14,
            _ => 0
        };

        return value > 0;
    }

    private static bool TryExtractCoordinates(string? text, out double latitude, out double longitude)
    {
        latitude = default;
        longitude = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var directionalPatterns = new[]
        {
            @"(?:东经|西经|经度|longitude)\s*(?<lon>-?\d+(?:\.\d+)?)\s*°?\s*(?<lonDir>[EeWw])?[\s,，、]*(?:北纬|南纬|纬度|latitude)\s*(?<lat>-?\d+(?:\.\d+)?)\s*°?\s*(?<latDir>[NnSs])?",
            @"(?:北纬|南纬|纬度|latitude)\s*(?<lat>-?\d+(?:\.\d+)?)\s*°?\s*(?<latDir>[NnSs])?[\s,，、]*(?:东经|西经|经度|longitude)\s*(?<lon>-?\d+(?:\.\d+)?)\s*°?\s*(?<lonDir>[EeWw])?"
        };

        foreach (var pattern in directionalPatterns)
        {
            var explicitMatch = Regex.Match(text, pattern, RegexOptions.IgnoreCase);
            if (explicitMatch.Success
                && double.TryParse(explicitMatch.Groups["lat"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out latitude)
                && double.TryParse(explicitMatch.Groups["lon"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out longitude))
            {
                latitude = ApplyDirection(latitude, explicitMatch.Groups["latDir"].Value);
                longitude = ApplyDirection(longitude, explicitMatch.Groups["lonDir"].Value);
                return true;
            }
        }

        if ((text.Contains('年') || text.Contains('月') || text.Contains('日')) && !ContainsCoordinateKeyword(text))
        {
            return false;
        }

        var directionalPattern = @"(?:(?:经度|longitude)\s*)?(?<lon>-?\d+(?:\.\d+)?)\s*°?\s*(?<lonDir>[EeWw])?.*?(?:(?:纬度|latitude)\s*)?(?<lat>-?\d+(?:\.\d+)?)\s*°?\s*(?<latDir>[NnSs])?";
        var directionalMatch = Regex.Match(text, directionalPattern, RegexOptions.IgnoreCase);
        if (directionalMatch.Success
            && double.TryParse(directionalMatch.Groups["lat"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out latitude)
            && double.TryParse(directionalMatch.Groups["lon"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out longitude))
        {
            latitude = ApplyDirection(latitude, directionalMatch.Groups["latDir"].Value);
            longitude = ApplyDirection(longitude, directionalMatch.Groups["lonDir"].Value);
            return true;
        }

        var pairPattern = @"(?<first>-?\d+(?:\.\d+)?)\s*[,，、]\s*(?<second>-?\d+(?:\.\d+)?)";
        var pairMatch = Regex.Match(text, pairPattern);
        if (pairMatch.Success
            && double.TryParse(pairMatch.Groups["first"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var first)
            && double.TryParse(pairMatch.Groups["second"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var second))
        {
            latitude = Math.Abs(first) <= 90 ? first : second;
            longitude = Math.Abs(first) <= 90 ? second : first;
            return true;
        }

        return false;
    }

    private static bool ContainsCoordinateKeyword(string text)
    {
        return text.Contains("东经", StringComparison.Ordinal)
            || text.Contains("西经", StringComparison.Ordinal)
            || text.Contains("北纬", StringComparison.Ordinal)
            || text.Contains("南纬", StringComparison.Ordinal)
            || text.Contains("经度", StringComparison.Ordinal)
            || text.Contains("纬度", StringComparison.Ordinal)
            || text.Contains("longitude", StringComparison.OrdinalIgnoreCase)
            || text.Contains("latitude", StringComparison.OrdinalIgnoreCase)
            || text.Contains("坐标", StringComparison.Ordinal);
    }

    private static double ApplyDirection(double value, string direction)
    {
        return direction.ToUpperInvariant() switch
        {
            "S" or "W" => -Math.Abs(value),
            _ => value
        };
    }

    private static WeatherTaskUnitPreferences BuildUnitPreferences(
        IDictionary<string, object>? parameters,
        string? userQuery,
        IReadOnlyCollection<string>? elements,
        WeatherTaskUnitPreferences? currentPreferences = null)
    {
        var preferences = new WeatherTaskUnitPreferences
        {
            ApplyToArtifacts = currentPreferences?.ApplyToArtifacts ?? true,
            ApplyToVisualizations = currentPreferences?.ApplyToVisualizations ?? true,
            ApplyToSummaries = currentPreferences?.ApplyToSummaries ?? true
        };

        if (currentPreferences is not null)
        {
            foreach (var pair in currentPreferences.PreferredUnitByElement)
            {
                preferences.PreferredUnitByElement[pair.Key] = pair.Value;
            }
        }

        if (parameters != null)
        {
            foreach (var pair in GetStringDictionary(parameters, "preferredUnits"))
            {
                preferences.PreferredUnitByElement[pair.Key] = pair.Value;
            }

            preferences.ApplyToArtifacts = GetBool(parameters, "applyUnitsToArtifacts") ?? preferences.ApplyToArtifacts;
            preferences.ApplyToVisualizations = GetBool(parameters, "applyUnitsToVisualizations") ?? preferences.ApplyToVisualizations;
            preferences.ApplyToSummaries = GetBool(parameters, "applyUnitsToSummaries") ?? preferences.ApplyToSummaries;
        }

        foreach (var pair in InferUnitsFromQuery(userQuery, elements, currentPreferences))
        {
            preferences.PreferredUnitByElement[pair.Key] = pair.Value;
        }

        return preferences;
    }

    private static Dictionary<string, string> InferUnitsFromQuery(
        string? userQuery,
        IReadOnlyCollection<string>? elements,
        WeatherTaskUnitPreferences? currentPreferences = null)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(userQuery))
        {
            return result;
        }

        var normalizedElements = (elements ?? Array.Empty<string>())
            .Select(NormalizeElementForUnitInference)
            .Where(static element => !string.IsNullOrWhiteSpace(element))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (TryAssignExplicitUnit(
                userQuery,
                normalizedElements,
                result,
                "wind_speed",
                ("m/s", ["m/s", "米每秒", "米/秒", "meter per second", "meters per second"]),
                ("km/h", ["km/h", "kph", "公里每小时", "千米每小时", "kilometers per hour", "kilometres per hour"]),
                ("mph", ["mph", "英里每小时", "miles per hour"]),
                ("kt", ["kt", "节", "knot", "knots"])))
        {
            return result;
        }

        TryAssignExplicitUnit(
            userQuery,
            normalizedElements,
            result,
            "temperature",
            ("C", ["摄氏", "摄氏度", "℃", "celsius", "centigrade", "c°", "degrees celsius"]),
            ("F", ["华氏", "华氏度", "℉", "fahrenheit", "f°", "degrees fahrenheit"]));

        foreach (var temperatureFamily in new[] { "apparent_temperature", "dew_point", "heat_index", "wind_chill" })
        {
            if (result.TryGetValue("temperature", out var temperatureUnit))
            {
                result[temperatureFamily] = temperatureUnit;
            }
        }

        TryAssignExplicitUnit(
            userQuery,
            normalizedElements,
            result,
            "pressure",
            ("hPa", ["hpa", "百帕", "毫巴", "mb", "单位用hpa", "改成hpa"]),
            ("kPa", ["kpa", "千帕", "单位用kpa", "改成kpa"]),
            ("mmHg", ["mmhg", "毫米汞柱", "单位用mmhg", "改成mmhg"]));

        TryAssignExplicitUnit(
            userQuery,
            normalizedElements,
            result,
            "visibility",
            ("m", ["能见度用米", "visibility in meters", "visibility in meter", "用米表示能见度", "能见度改成米", "能见度用m", "visibility in m", "改成 m"]),
            ("km", ["visibility in km", "visibility in kilometers", "visibility in kilometres", "能见度用公里", "能见度用千米", "能见度改成km", "能见度改成公里", "能见度用km", "改成 km"]),
            ("mi", ["visibility in miles", "visibility in mile", "能见度用英里", "能见度改成英里", "改成 mi"]));

        TryAssignExplicitUnit(
            userQuery,
            normalizedElements,
            result,
            "precipitation",
            ("mm", ["mm", "毫米", "单位用mm", "改成mm"]),
            ("cm", ["cm", "厘米", "单位用cm", "改成cm"]),
            ("in", ["inches", "inch", "英寸", "单位用in", "改成in"]));

        if (result.TryGetValue("precipitation", out var precipitationUnit))
        {
            result["evapotranspiration"] = precipitationUnit;
        }
        else
        {
            TryAssignExplicitUnit(
                userQuery,
                normalizedElements,
                result,
                "evapotranspiration",
                ("mm", ["mm", "毫米"]),
                ("cm", ["cm", "厘米"]),
                ("in", ["inches", "inch", "英寸"]));
        }

        if (result.Count > 0)
        {
            return result;
        }

        if (!ContainsAny(userQuery, "换一种单位", "换个单位", "换算一下", "another unit", "different unit", "convert the unit"))
        {
            return result;
        }

        foreach (var element in normalizedElements)
        {
            var nextUnit = ResolveAlternativeUnit(element, currentPreferences);
            if (!string.IsNullOrWhiteSpace(nextUnit))
            {
                result[element] = nextUnit!;
            }
        }

        return result;
    }

    private static bool TryAssignExplicitUnit(
        string userQuery,
        IReadOnlyCollection<string> elements,
        IDictionary<string, string> result,
        string element,
        params (string Unit, string[] Tokens)[] definitions)
    {
        var shouldApply = elements.Count == 0 || elements.Contains(element, StringComparer.OrdinalIgnoreCase) || element == "temperature";
        if (!shouldApply)
        {
            return false;
        }

        foreach (var definition in definitions)
        {
            if (!MatchesExplicitUnitToken(userQuery, element, definition.Unit, definition.Tokens))
            {
                continue;
            }

            result[element] = definition.Unit;
            return true;
        }

        return false;
    }

    private static bool MatchesExplicitUnitToken(
        string userQuery,
        string element,
        string unit,
        IReadOnlyCollection<string> tokens)
    {
        foreach (var token in tokens)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                continue;
            }

            if (userQuery.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var compactQuery = CompactUnitExpression(userQuery);
        foreach (var token in tokens)
        {
            var compactToken = CompactUnitExpression(token);
            if (compactToken.Length > 0 && compactQuery.Contains(compactToken, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var pattern in BuildUnitExpressionPatterns(element, unit))
        {
            if (Regex.IsMatch(userQuery, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return true;
            }
        }

        return false;
    }

    private static string CompactUnitExpression(string value)
    {
        return Regex.Replace(value ?? string.Empty, "[\\s,，。、“”\"'：:；;（）()]+", string.Empty);
    }

    private static IEnumerable<string> BuildUnitExpressionPatterns(string element, string unit)
    {
        return (NormalizeElementForUnitInference(element), unit.ToLowerInvariant()) switch
        {
            ("wind_speed", "m/s") or ("wind_gust", "m/s") =>
            [
                @"(?:风速|阵风)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*(?:m/s|米每秒|米/秒)(?=$|[^a-zA-Z/])",
                @"wind(?:\s+speed)?\s+(?:in|as)\s*(?:m/s)(?=$|[^a-zA-Z/])"
            ],
            ("wind_speed", "km/h") or ("wind_gust", "km/h") =>
            [
                @"(?:风速|阵风)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*(?:km/h|kph|公里每小时|千米每小时)(?=$|[^a-zA-Z/])",
                @"wind(?:\s+speed)?\s+(?:in|as)\s*(?:km/h|kph)(?=$|[^a-zA-Z/])"
            ],
            ("wind_speed", "mph") or ("wind_gust", "mph") =>
            [
                @"(?:风速|阵风)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*(?:mph|英里每小时)(?=$|[^a-zA-Z])",
                @"wind(?:\s+speed)?\s+(?:in|as)\s*(?:mph)(?=$|[^a-zA-Z])"
            ],
            ("wind_speed", "kt") or ("wind_gust", "kt") =>
            [
                @"(?:风速|阵风)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*(?:kt|节)(?=$|[^a-zA-Z])",
                @"wind(?:\s+speed)?\s+(?:in|as)\s*(?:kt)(?=$|[^a-zA-Z])"
            ],
            ("pressure", "hpa") =>
            [
                @"(?:气压)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*(?:hpa|mb|毫巴|百帕)(?=$|[^a-zA-Z])",
                @"pressure\s+(?:in|as)\s*(?:hpa|mb)(?=$|[^a-zA-Z])"
            ],
            ("pressure", "kpa") =>
            [
                @"(?:气压)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*(?:kpa|千帕)(?=$|[^a-zA-Z])",
                @"pressure\s+(?:in|as)\s*(?:kpa)(?=$|[^a-zA-Z])"
            ],
            ("pressure", "mmhg") =>
            [
                @"(?:气压)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*(?:mmhg|毫米汞柱)(?=$|[^a-zA-Z])",
                @"pressure\s+(?:in|as)\s*(?:mmhg)(?=$|[^a-zA-Z])"
            ],
            ("visibility", "m") =>
            [
                @"(?:能见度)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*m(?=$|[^a-zA-Z])",
                @"visibility\s+(?:in|as)\s+m(?=$|[^a-zA-Z])"
            ],
            ("visibility", "km") =>
            [
                @"(?:能见度)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*km(?=$|[^a-zA-Z])",
                @"visibility\s+(?:in|as)\s*km(?=$|[^a-zA-Z])"
            ],
            ("visibility", "mi") =>
            [
                @"(?:能见度)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*mi(?=$|[^a-zA-Z])",
                @"visibility\s+(?:in|as)\s*mi(?=$|[^a-zA-Z])"
            ],
            ("precipitation", "mm") or ("evapotranspiration", "mm") =>
            [
                @"(?:降水|蒸散|蒸散量)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*(?:mm|毫米)(?=$|[^a-zA-Z])",
                @"(?:precipitation|evapotranspiration)\s+(?:in|as)\s*(?:mm)(?=$|[^a-zA-Z])"
            ],
            ("precipitation", "cm") or ("evapotranspiration", "cm") =>
            [
                @"(?:降水|蒸散|蒸散量)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*(?:cm|厘米)(?=$|[^a-zA-Z])",
                @"(?:precipitation|evapotranspiration)\s+(?:in|as)\s*(?:cm)(?=$|[^a-zA-Z])"
            ],
            ("precipitation", "in") or ("evapotranspiration", "in") =>
            [
                @"(?:降水|蒸散|蒸散量)?(?:单位用|单位改成|改成|改为|用|显示成|显示为)\s*(?:in|inch|inches|英寸)(?=$|[^a-zA-Z])",
                @"(?:precipitation|evapotranspiration)\s+(?:in|as)\s*(?:in|inch|inches)(?=$|[^a-zA-Z])"
            ],
            _ => []
        };
    }

    private static string? ResolveAlternativeUnit(string element, WeatherTaskUnitPreferences? currentPreferences)
    {
        var currentUnit = currentPreferences?.PreferredUnitByElement.TryGetValue(element, out var resolvedCurrent)
            == true
            ? resolvedCurrent
            : GetDefaultUnitForElement(element);

        return element switch
        {
            "wind_speed" or "wind_gust" => currentUnit.ToLowerInvariant() switch
            {
                "m/s" => "km/h",
                "km/h" => "mph",
                "mph" => "kt",
                _ => "m/s"
            },
            "temperature" or "apparent_temperature" or "dew_point" or "heat_index" or "wind_chill"
                => currentUnit.Equals("F", StringComparison.OrdinalIgnoreCase) ? "C" : "F",
            "pressure" => currentUnit.ToLowerInvariant() switch
            {
                "hpa" => "kPa",
                "kpa" => "mmHg",
                _ => "hPa"
            },
            "visibility" => currentUnit.ToLowerInvariant() switch
            {
                "m" => "km",
                "km" => "mi",
                _ => "m"
            },
            "precipitation" or "evapotranspiration" => currentUnit.ToLowerInvariant() switch
            {
                "mm" => "cm",
                "cm" => "in",
                _ => "mm"
            },
            _ => null
        };
    }

    private static string GetDefaultUnitForElement(string element)
    {
        return NormalizeElementForUnitInference(element) switch
        {
            "wind_speed" or "wind_gust" => "m/s",
            "temperature" or "apparent_temperature" or "dew_point" or "heat_index" or "wind_chill" => "C",
            "pressure" => "hPa",
            "visibility" => "m",
            "precipitation" or "evapotranspiration" => "mm",
            "humidity" or "cloud_cover" or "precipitation_probability" or "chance_of_snow" => "%",
            "uv_index" => "index",
            _ => string.Empty
        };
    }

    private static string NormalizeElementForUnitInference(string element)
    {
        return element.ToLowerInvariant() switch
        {
            "uv" => "uv_index",
            _ => element.ToLowerInvariant()
        };
    }

    private static Dictionary<string, string> GetStringDictionary(IDictionary<string, object> parameters, string key)
    {
        if (!parameters.TryGetValue(key, out var raw) || raw == null)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        if (raw is IDictionary<string, string> typed)
        {
            return new Dictionary<string, string>(typed, StringComparer.OrdinalIgnoreCase);
        }

        if (raw is IDictionary<string, object> dictionary)
        {
            return dictionary
                .Where(static pair => !string.IsNullOrWhiteSpace(pair.Key))
                .ToDictionary(
                    static pair => pair.Key,
                    static pair => pair.Value?.ToString() ?? string.Empty,
                    StringComparer.OrdinalIgnoreCase);
        }

        if (raw is JsonElement json && json.ValueKind == JsonValueKind.Object)
        {
            return json.EnumerateObject()
                .Where(static pair => !string.IsNullOrWhiteSpace(pair.Name))
                .ToDictionary(
                    static pair => pair.Name,
                    static pair => pair.Value.GetString() ?? pair.Value.ToString(),
                    StringComparer.OrdinalIgnoreCase);
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    private static string? GetString(IDictionary<string, object> parameters, string key)
    {
        return parameters.TryGetValue(key, out var value) ? value?.ToString() : null;
    }

    private static bool TryGetDateTime(IDictionary<string, object> parameters, string key, out DateTime value)
    {
        if (parameters.TryGetValue(key, out var raw) &&
            DateTime.TryParse(raw?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static double? GetDouble(IDictionary<string, object> parameters, string key)
    {
        if (!parameters.TryGetValue(key, out var raw) || raw == null)
        {
            return null;
        }

        return double.TryParse(raw.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static int? GetInt(IDictionary<string, object> parameters, string key)
    {
        if (!parameters.TryGetValue(key, out var raw) || raw == null)
        {
            return null;
        }

        return int.TryParse(raw.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static bool? GetBool(IDictionary<string, object> parameters, string key)
    {
        if (!parameters.TryGetValue(key, out var raw) || raw == null)
        {
            return null;
        }

        return bool.TryParse(raw.ToString(), out var value) ? value : null;
    }

    private static IReadOnlyList<string> GetStringList(IDictionary<string, object> parameters, string key)
    {
        if (!parameters.TryGetValue(key, out var raw) || raw == null)
        {
            return [];
        }

        if (raw is IEnumerable<string> strings)
        {
            return strings.ToList();
        }

        if (raw is string value)
        {
            return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        if (raw is Array array)
        {
            return array.Cast<object?>()
                .Select(item => item?.ToString())
                .Where(static item => !string.IsNullOrWhiteSpace(item))
                .Cast<string>()
                .ToList();
        }

        return [];
    }
}
