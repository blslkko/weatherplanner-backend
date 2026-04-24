namespace WeatherPlanner.Core.Models;

public enum PluginCategory
{
    WeatherQuery,
    Analysis,
    Chart,
    Export,
    Report,
    Alert
}

public enum SystemCapabilityQuestionType
{
    General,
    Charts,
    DataSources,
    ReportsAndExports,
    WeatherElements
}

public enum CapabilityIntentKind
{
    NotCapabilityQuery,
    CapabilityQuery
}

public enum CapabilityIntentTopic
{
    Unknown,
    General,
    Charts,
    DataSources,
    ReportsAndExports,
    WeatherElements
}

public sealed class PluginCapabilityDescriptor
{
    public string PluginName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public PluginCategory Category { get; set; }
    public string Summary { get; set; } = string.Empty;
    public List<string> UserFacingCapabilities { get; set; } = [];
    public List<string> Limitations { get; set; } = [];
}

public sealed class DataSourceCapabilityDescriptor
{
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public string? PlanTier { get; set; }
    public List<string> SupportedTimeTypes { get; set; } = [];
    public Dictionary<string, List<string>> SupportedDataTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> SupportedElements { get; set; } = [];
    public Dictionary<string, List<string>> SupportedElementsByTimeType { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> SupportedRegionTypes { get; set; } = [];
    public Dictionary<string, string> EnabledQueryFeatures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class RegionalForecastCapabilitySnapshot
{
    public bool Enabled { get; set; }
    public List<string> SupportedSources { get; set; } = [];
    public List<string> SupportedRegionTypes { get; set; } = [];
    public Dictionary<string, List<string>> SupportedElementsByTimeType { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> SupportedDeliveryModes { get; set; } = [];
    public List<string> Limitations { get; set; } = [];
}

public sealed class WeatherElementSupportBySource
{
    public string SourceName { get; set; } = string.Empty;
    public List<string> SupportedTimeTypes { get; set; } = [];
}

public sealed class WeatherElementCapabilityDescriptor
{
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool SupportsNaturalLanguageQuery { get; set; }
    public bool SupportsExport { get; set; }
    public bool SupportsRecommendedVisualization { get; set; }
    public bool SupportsFocusedSummary { get; set; }
    public bool PreferSummaryCardWhenSinglePoint { get; set; }
    public bool PubliclyDeclared { get; set; } = true;
    public string? VisualizationUnit { get; set; }
    public string? SummaryTemplateKey { get; set; }
    public List<WeatherElementSupportBySource> SupportedSources { get; set; } = [];
}

public sealed class WeatherElementCapabilityMatrix
{
    public List<WeatherElementCapabilityDescriptor> Elements { get; set; } = [];
}

public sealed class ChartCapabilitySnapshot
{
    public List<string> Supported { get; set; } = [];
    public List<string> UnsupportedWithFallback { get; set; } = [];
}

public sealed class SystemCapabilitySnapshot
{
    public List<PluginCapabilityDescriptor> Plugins { get; set; } = [];
    public ChartCapabilitySnapshot Charts { get; set; } = new();
    public List<DataSourceCapabilityDescriptor> DataSources { get; set; } = [];
    public WeatherElementCapabilityMatrix WeatherElements { get; set; } = new();
    public RegionalForecastCapabilitySnapshot RegionalForecast { get; set; } = new();
    public List<string> DeliveryCapabilities { get; set; } = [];
    public List<string> SchedulingCapabilities { get; set; } = [];
    public List<string> GlobalLimitations { get; set; } = [];
}

public sealed class SystemCapabilityAnswer
{
    public SystemCapabilityQuestionType QuestionType { get; set; }
    public string Message { get; set; } = string.Empty;
    public SystemCapabilitySnapshot Snapshot { get; set; } = new();
}

public sealed class CapabilityResponsePayload
{
    public string QuestionType { get; set; } = string.Empty;
    public SystemCapabilitySnapshot Snapshot { get; set; } = new();
}

public sealed class CapabilityIntentClassificationResult
{
    public CapabilityIntentKind Intent { get; set; } = CapabilityIntentKind.NotCapabilityQuery;
    public CapabilityIntentTopic Topic { get; set; } = CapabilityIntentTopic.Unknown;
    public bool IsFollowUpToPreviousTurn { get; set; }
    public double Confidence { get; set; }
    public string? Reason { get; set; }
}
