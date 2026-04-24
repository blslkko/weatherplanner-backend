namespace WeatherPlanner.Core.Models;

public class VisualizationResult
{
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Role { get; set; } = "primary";
    public VisualizationSpec Spec { get; set; } = new();
}

public class VisualizationSpec
{
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public VisualizationDataset Dataset { get; set; } = new();
    public VisualizationEncoding Encoding { get; set; } = new();
    public VisualizationOptions Options { get; set; } = new();
    public VisualizationMeta Meta { get; set; } = new();
}

public class VisualizationDataset
{
    public List<string> Fields { get; set; } = [];
    public List<Dictionary<string, object?>> Rows { get; set; } = [];
}

public class VisualizationEncoding
{
    public string? X { get; set; }
    public string? Y { get; set; }
    public string? Series { get; set; }
}

public class VisualizationOptions
{
    public bool Legend { get; set; } = true;
    public bool Tooltip { get; set; } = true;
    public bool HoverHighlight { get; set; } = true;
}

public class VisualizationMeta
{
    public DeliveryTimeRange? TimeRange { get; set; }
    public string? Unit { get; set; }
    public RegionalFocusVisualizationMeta? RegionalFocus { get; set; }
    public RegionalRankingVisualizationMeta? RegionalRanking { get; set; }
    public RegionalSnapshotVisualizationMeta? RegionalSnapshot { get; set; }
    public RegionalDisplayVisualizationMeta? RegionalDisplay { get; set; }
}

public class RegionalDisplayVisualizationMeta
{
    public Dictionary<string, string> MemberNamesZhByCode { get; set; } = [];
    public string? RegionLabelZh { get; set; }
}

public class RegionalFocusVisualizationMeta
{
    public string? RequestedMemberName { get; set; }
    public string? MatchedMemberName { get; set; }
    public bool Applied { get; set; }
    public int? MatchedCellCount { get; set; }
    public int? Rank { get; set; }
    public bool RankingContextRetained { get; set; }
}

public class RegionalRankingVisualizationMeta
{
    public string? SortBy { get; set; }
    public string? SortDirection { get; set; }
    public List<string> AvailableSorts { get; set; } = [];
    public int TotalSubregionCount { get; set; }
    public int VisibleSubregionCount { get; set; }
}

public class RegionalSnapshotVisualizationMeta
{
    public string? SubregionSummarySortBy { get; set; }
    public string? SubregionSummarySortDirection { get; set; }
    public List<string> AvailableSubregionSorts { get; set; } = [];
    public int TotalSubregionCount { get; set; }
    public int VisibleSubregionCount { get; set; }
    public int SampledCellCount { get; set; }
    public int TotalCellCount { get; set; }
}

public class WeatherVisualizationRequest
{
    public string ChartType { get; set; } = string.Empty;
    public string OutputMode { get; set; } = "interactive";
    public string Metric { get; set; } = string.Empty;
    public string? GroupBy { get; set; }
    public string? SeriesBy { get; set; }
    public DeliveryTimeRange? TimeRange { get; set; }
    public string Granularity { get; set; } = "hourly";
    public string? Aggregation { get; set; }
}
