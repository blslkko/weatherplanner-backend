using System.Globalization;
using System.Text.RegularExpressions;

namespace WeatherPlanner.Core.Models;

public class RegionalWeatherTaskRequest
{
    public RegionSelector Region { get; set; } = new();
    public WeatherTaskTimeRange TimeRange { get; set; } = new();
    public string QueryMode { get; set; } = "forecast";
    public string Granularity { get; set; } = "hourly";
    public string DeliveryMode { get; set; } = "regional_summary";
    public List<string> Elements { get; set; } = [];
    public RegionalWeatherProcessingOptions Processing { get; set; } = new();
    public WeatherTaskOutputOptions Output { get; set; } = new();
    public WeatherTaskExecutionPolicy ExecutionPolicy { get; set; } = new();
    public WeatherTaskUnitPreferences UnitPreferences { get; set; } = new();
    public int Days { get; set; } = 1;
}

public class RegionalWeatherProcessingOptions
{
    public string Mode { get; set; } = "regional_summary";
    public string? Aggregate { get; set; }
    public string? SnapshotTime { get; set; }
    public bool IncludeSubregions { get; set; }
    public int? RankingTopN { get; set; }
    public string? FocusedMemberName { get; set; }
    public string? FocusedMemberCode { get; set; }
}

public static class RegionalWeatherTaskRequestFactory
{
    public static RegionalWeatherTaskRequest FromParameters(
        IDictionary<string, object>? parameters,
        IDictionary<string, object>? standardParameters = null,
        string? userQuery = null)
    {
        var merged = Merge(parameters, standardParameters);
        var weatherTask = WeatherTaskRequestFactory.FromParameters(parameters, standardParameters, userQuery);
        var region = BuildRegionSelector(merged, userQuery);

        var deliveryMode = GetString(merged, "regionalViewMode")
            ?? GetString(merged, "deliveryMode")
            ?? InferDeliveryMode(userQuery);
        var processingMode = GetString(merged, "regionalProcessingMode")
            ?? GetString(merged, "processingMode")
            ?? deliveryMode;

        return new RegionalWeatherTaskRequest
        {
            Region = region,
            TimeRange = weatherTask.TimeRange,
            QueryMode = string.IsNullOrWhiteSpace(weatherTask.QueryMode) ? "forecast" : weatherTask.QueryMode,
            Granularity = string.IsNullOrWhiteSpace(weatherTask.Granularity) ? "hourly" : weatherTask.Granularity,
            DeliveryMode = deliveryMode,
            Elements = weatherTask.Elements.Count > 0 ? weatherTask.Elements : ["temperature"],
            Processing = new RegionalWeatherProcessingOptions
            {
                Mode = processingMode,
                Aggregate = GetString(merged, "regionalAggregate") ?? GetString(merged, "requestedAggregation"),
                SnapshotTime = GetString(merged, "snapshotTime") ?? GetString(merged, "fixedTimeSlice"),
                IncludeSubregions = GetBool(merged, "includeSubregions") ?? processingMode.Contains("ranking", StringComparison.OrdinalIgnoreCase),
                RankingTopN = GetInt(merged, "topN"),
                FocusedMemberName = GetString(merged, "focusedMemberName"),
                FocusedMemberCode = GetString(merged, "focusedMemberCode")
            },
            Output = weatherTask.Output,
            ExecutionPolicy = weatherTask.ExecutionPolicy,
            UnitPreferences = weatherTask.UnitPreferences,
            Days = weatherTask.Days
        };
    }

    public static Dictionary<string, object> ToParameterDictionary(RegionalWeatherTaskRequest task)
    {
        var parameters = WeatherTaskRequestFactory.ToParameterDictionary(new WeatherTaskRequest
        {
            TimeRange = task.TimeRange,
            QueryMode = task.QueryMode,
            Granularity = task.Granularity,
            Elements = task.Elements,
            Output = task.Output,
            ExecutionPolicy = task.ExecutionPolicy,
            UnitPreferences = task.UnitPreferences,
            Days = task.Days
        });

        parameters["regionType"] = task.Region.RegionType;
        parameters["deliveryMode"] = task.DeliveryMode;
        parameters["regionalProcessingMode"] = task.Processing.Mode;
        parameters["includeSubregions"] = task.Processing.IncludeSubregions;

        if (!string.IsNullOrWhiteSpace(task.Region.Name))
        {
            parameters["regionName"] = task.Region.Name!;
        }

        if (!string.IsNullOrWhiteSpace(task.Region.AdminCode))
        {
            parameters["adminCode"] = task.Region.AdminCode!;
        }

        if (!string.IsNullOrWhiteSpace(task.Region.RegionPackCode))
        {
            parameters["regionPackCode"] = task.Region.RegionPackCode!;
        }

        if (task.Region.BoundingBox is not null)
        {
            parameters["bbox"] = FormattableString.Invariant(
                $"{task.Region.BoundingBox.MinLongitude},{task.Region.BoundingBox.MinLatitude},{task.Region.BoundingBox.MaxLongitude},{task.Region.BoundingBox.MaxLatitude}");
        }

        if (!string.IsNullOrWhiteSpace(task.Processing.Aggregate))
        {
            parameters["regionalAggregate"] = task.Processing.Aggregate!;
        }

        if (!string.IsNullOrWhiteSpace(task.Processing.SnapshotTime))
        {
            parameters["snapshotTime"] = task.Processing.SnapshotTime!;
        }

        if (task.Processing.RankingTopN.HasValue)
        {
            parameters["topN"] = task.Processing.RankingTopN.Value;
        }

        if (!string.IsNullOrWhiteSpace(task.Processing.FocusedMemberName))
        {
            parameters["focusedMemberName"] = task.Processing.FocusedMemberName!;
        }

        if (!string.IsNullOrWhiteSpace(task.Processing.FocusedMemberCode))
        {
            parameters["focusedMemberCode"] = task.Processing.FocusedMemberCode!;
        }

        return parameters;
    }

    private static Dictionary<string, object> Merge(
        IDictionary<string, object>? parameters,
        IDictionary<string, object>? standardParameters)
    {
        var merged = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        if (standardParameters is not null)
        {
            foreach (var pair in standardParameters)
            {
                merged[pair.Key] = pair.Value;
            }
        }

        if (parameters is not null)
        {
            foreach (var pair in parameters)
            {
                merged[pair.Key] = pair.Value;
            }
        }

        return merged;
    }

    private static RegionSelector BuildRegionSelector(
        IReadOnlyDictionary<string, object> parameters,
        string? userQuery)
    {
        var regionType = GetString(parameters, "regionType") ?? InferRegionType(parameters, userQuery);
        var selector = new RegionSelector
        {
            RegionType = regionType
        };

        selector.Name = GetString(parameters, "regionName")
            ?? GetString(parameters, "name")
            ?? InferRegionName(userQuery, regionType);
        selector.AdminCode = GetString(parameters, "adminCode");
        selector.RegionPackCode = GetString(parameters, "regionPackCode");
        selector.Geometry = GetString(parameters, "geometry");

        var focusedMemberName = GetString(parameters, "focusedMemberName");
        var focusedMemberCode = GetString(parameters, "focusedMemberCode");
        if (!string.IsNullOrWhiteSpace(focusedMemberName))
        {
            selector.Metadata["focusedMemberName"] = focusedMemberName!;
        }

        if (!string.IsNullOrWhiteSpace(focusedMemberCode))
        {
            selector.Metadata["focusedMemberCode"] = focusedMemberCode!;
        }

        if (TryParseBoundingBox(parameters, out var bbox))
        {
            selector.BoundingBox = bbox;
        }

        if (string.Equals(regionType, RegionTypes.Administrative, StringComparison.OrdinalIgnoreCase))
        {
            var administrativeRegion = AdministrativeRegionCatalog.GetByCode(selector.AdminCode)
                ?? AdministrativeRegionCatalog.GetByCode(selector.Name)
                ?? (AdministrativeRegionCatalog.TryResolve(userQuery, out var resolvedAdministrative) ? resolvedAdministrative : null);
            if (administrativeRegion is not null)
            {
                selector.AdminCode = administrativeRegion.Code;
                selector.Name = string.IsNullOrWhiteSpace(selector.Name) ? administrativeRegion.DisplayName : selector.Name;
                if (selector.Members.Count == 0)
                {
                    selector.Members = AdministrativeRegionCatalog.BuildMembers(administrativeRegion).ToList();
                }
            }
        }

        if (string.Equals(regionType, RegionTypes.RegionPack, StringComparison.OrdinalIgnoreCase))
        {
            var regionPack = RegionPackCatalog.GetByCode(selector.RegionPackCode)
                ?? RegionPackCatalog.GetByCode(selector.Name)
                ?? (RegionPackCatalog.TryResolve(userQuery, out var resolvedPack) ? resolvedPack : null);
            if (regionPack is not null)
            {
                selector.RegionPackCode = regionPack.Code;
                selector.Name = string.IsNullOrWhiteSpace(selector.Name) ? regionPack.DisplayName : selector.Name;
                if (selector.Members.Count == 0)
                {
                    selector.Members = RegionPackCatalog.BuildMembers(regionPack).ToList();
                }
            }
        }

        return selector;
    }

    private static string InferRegionType(IReadOnlyDictionary<string, object> parameters, string? userQuery)
    {
        if (parameters.ContainsKey("bbox"))
        {
            return RegionTypes.BoundingBox;
        }

        if (parameters.ContainsKey("regionPackCode") ||
            (userQuery?.Contains("region_pack", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (userQuery?.Contains("区域包", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return RegionTypes.RegionPack;
        }

        if ((userQuery?.Contains("polygon", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (userQuery?.Contains("多边形", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return RegionTypes.Polygon;
        }

        return RegionTypes.Administrative;
    }

    private static string InferDeliveryMode(string? userQuery)
    {
        if (string.IsNullOrWhiteSpace(userQuery))
        {
            return "regional_summary";
        }

        if (userQuery.Contains("排行", StringComparison.OrdinalIgnoreCase) || userQuery.Contains("排名", StringComparison.OrdinalIgnoreCase))
        {
            return "regional_ranking";
        }

        if (userQuery.Contains("时间序列", StringComparison.OrdinalIgnoreCase) || userQuery.Contains("趋势", StringComparison.OrdinalIgnoreCase))
        {
            return "regional_timeseries";
        }

        if (userQuery.Contains("快照", StringComparison.OrdinalIgnoreCase)
            || userQuery.Contains("网格", StringComparison.OrdinalIgnoreCase)
            || userQuery.Contains("格点", StringComparison.OrdinalIgnoreCase)
            || userQuery.Contains("分布", StringComparison.OrdinalIgnoreCase))
        {
            return "regional_snapshot";
        }

        return "regional_summary";
    }

    private static string? InferRegionName(string? userQuery, string regionType)
    {
        if (string.IsNullOrWhiteSpace(userQuery))
        {
            return null;
        }

        if (regionType == RegionTypes.RegionPack)
        {
            if (RegionPackCatalog.TryResolve(userQuery, out var regionPack))
            {
                return regionPack?.DisplayName ?? userQuery;
            }

            return userQuery;
        }

        var match = Regex.Match(userQuery, @"([\p{IsCJKUnifiedIdeographs}]{2,20}(?:省|市|区(?!域)|县|州|盟))");
        return match.Success ? TrimRegionCandidate(match.Groups[1].Value) : userQuery;
    }

    private static bool TryParseBoundingBox(IReadOnlyDictionary<string, object> parameters, out RegionalBoundingBox bbox)
    {
        bbox = new RegionalBoundingBox();
        if (!parameters.TryGetValue("bbox", out var raw) || raw is null)
        {
            return false;
        }

        var text = raw.ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text
            .Split([',', ';', '|', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? (double?)value : null)
            .ToArray();

        if (parts.Length < 4 || parts.Any(static item => item is null))
        {
            return false;
        }

        bbox = new RegionalBoundingBox
        {
            MinLongitude = parts[0]!.Value,
            MinLatitude = parts[1]!.Value,
            MaxLongitude = parts[2]!.Value,
            MaxLatitude = parts[3]!.Value
        };

        return true;
    }

    private static string? GetString(IReadOnlyDictionary<string, object> parameters, string key)
    {
        return parameters.TryGetValue(key, out var value) ? value?.ToString() : null;
    }

    private static string TrimRegionCandidate(string value)
    {
        var trimmed = value.Trim();
        foreach (var prefix in new[] { "查询", "查看", "请查", "请查询", "帮我查", "帮我查询", "给我查", "给我查询" })
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed[prefix.Length..];
                break;
            }
        }

        return trimmed;
    }

    private static bool? GetBool(IReadOnlyDictionary<string, object> parameters, string key)
    {
        if (!parameters.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            bool boolValue => boolValue,
            string text when bool.TryParse(text, out var parsed) => parsed,
            _ => null
        };
    }

    private static int? GetInt(IReadOnlyDictionary<string, object> parameters, string key)
    {
        if (!parameters.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            int intValue => intValue,
            long longValue => (int)longValue,
            double doubleValue => (int)doubleValue,
            string text when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }
}
