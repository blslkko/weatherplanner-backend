namespace WeatherPlanner.Core.Models;

public class RegionalWeatherQueryRequest
{
    public RegionSelector Region { get; set; } = new();
    public WeatherTimeType TimeType { get; set; } = WeatherTimeType.Forecast;
    public DateTime StartTime { get; set; } = DateTime.UtcNow;
    public DateTime EndTime { get; set; } = DateTime.UtcNow;
    public string TimeZone { get; set; } = "Asia/Shanghai";
    public string RequestedInterval { get; set; } = "hourly";
    public IReadOnlyList<string> RequiredParameters { get; set; } = Array.Empty<string>();
    public RegionalWeatherTaskRequest? RequestedTask { get; set; }
}

public class RegionalGridDataRequest
{
    public RegionSelector Region { get; set; } = new();
    public WeatherTimeType TimeType { get; set; } = WeatherTimeType.Forecast;
    public DateTime StartTime { get; set; } = DateTime.UtcNow;
    public DateTime EndTime { get; set; } = DateTime.UtcNow;
    public string TimeZone { get; set; } = "Asia/Shanghai";
    public string RequestedInterval { get; set; } = "hourly";
    public IReadOnlyList<string> RequiredParameters { get; set; } = Array.Empty<string>();
    public RegionalWeatherTaskRequest? RequestedTask { get; set; }
}

public class RegionalGridDataBundle
{
    public bool Success { get; set; }
    public string SourceName { get; set; } = string.Empty;
    public RegionSelector Region { get; set; } = new();
    public WeatherTimeType TimeType { get; set; } = WeatherTimeType.Forecast;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public string TimeZone { get; set; } = "Asia/Shanghai";
    public string RequestedInterval { get; set; } = "hourly";
    public IReadOnlyList<string> RequestedElements { get; set; } = Array.Empty<string>();
    public string? ErrorMessage { get; set; }
    public Dictionary<string, object?> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RegionalGridSlice> GridSlices { get; set; } = [];

    public static RegionalGridDataBundle Failure(string sourceName, string errorMessage)
    {
        return new RegionalGridDataBundle
        {
            Success = false,
            SourceName = sourceName,
            ErrorMessage = errorMessage
        };
    }
}

public class RegionalWeatherQueryResult
{
    public bool Success { get; set; }
    public string ResultType { get; set; } = "weather.regional.query";
    public string SourceName { get; set; } = string.Empty;
    public RegionSelector Region { get; set; } = new();
    public WeatherTimeType TimeType { get; set; } = WeatherTimeType.Forecast;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public string TimeZone { get; set; } = "Asia/Shanghai";
    public string RequestedInterval { get; set; } = "hourly";
    public int RequestedPointCount { get; set; }
    public int ReturnedPointCount { get; set; }
    public RegionalWeatherTaskRequest? RequestedTask { get; set; }
    public IReadOnlyList<string> RequestedElements { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> ReturnedElements { get; set; } = Array.Empty<string>();
    public string? ErrorMessage { get; set; }
    public string? Summary { get; set; }
    public List<RegionalGridSlice> GridSlices { get; set; } = [];
    public List<RegionalSeriesPoint> TimeSeries { get; set; } = [];
    public List<RegionalAggregationValue> Aggregations { get; set; } = [];
    public List<RegionalSubregionRankingItem> SubregionRankings { get; set; } = [];
    public Dictionary<string, object?> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static RegionalWeatherQueryResult Failure(string sourceName, string errorMessage)
    {
        return new RegionalWeatherQueryResult
        {
            Success = false,
            SourceName = sourceName,
            ErrorMessage = errorMessage
        };
    }
}

public class RegionalResultPayload
{
    public string Mode { get; set; } = "regional_summary";
    public string RegionLabel { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public string? Summary { get; set; }
    public DeliveryTimeRange? TimeRange { get; set; }
    public IReadOnlyList<string> RequestedElements { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> ReturnedElements { get; set; } = Array.Empty<string>();
    public List<RegionalAggregationValue> Aggregations { get; set; } = [];
    public List<RegionalSubregionRankingItem> Rankings { get; set; } = [];
    public List<RegionalSeriesPoint> TimeSeriesPreview { get; set; } = [];
    public RegionalSnapshotPreview? SnapshotPreview { get; set; }
    public Dictionary<string, object?> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class RegionalGridSlice
{
    public DateTime ValidTime { get; set; }
    public string Element { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public RegionalBoundingBox? BoundingBox { get; set; }
    public double? LatitudeResolution { get; set; }
    public double? LongitudeResolution { get; set; }
    public Dictionary<string, object?> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RegionalGridCell> Cells { get; set; } = [];
}

public class RegionalGridCell
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? Value { get; set; }
    public string? SubregionName { get; set; }
    public string? SubregionCode { get; set; }
    public Dictionary<string, object?> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class RegionalSeriesPoint
{
    public DateTime Time { get; set; }
    public Dictionary<string, double?> Values { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class RegionalAggregationValue
{
    public string Element { get; set; } = string.Empty;
    public string Statistic { get; set; } = string.Empty;
    public double? Value { get; set; }
    public string? Unit { get; set; }
}

public class RegionalSubregionRankingItem
{
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string Element { get; set; } = string.Empty;
    public string Statistic { get; set; } = string.Empty;
    public double? Value { get; set; }
    public int Rank { get; set; }
}

public class RegionalSnapshotPreview
{
    public DateTime ValidTime { get; set; }
    public string Element { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public int CellCount { get; set; }
    public double? MinimumValue { get; set; }
    public double? MaximumValue { get; set; }
    public double? AverageValue { get; set; }
    public RegionalBoundingBox? BoundingBox { get; set; }
    public List<RegionalSnapshotSubregionPreview> Subregions { get; set; } = [];
}

public class RegionalSnapshotSubregionPreview
{
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Type { get; set; }
    public string? AssignmentMethod { get; set; }
    public int CellCount { get; set; }
    public double? CoverageRatio { get; set; }
    public double? AverageValue { get; set; }
    public double? MinimumValue { get; set; }
    public double? MaximumValue { get; set; }
}
