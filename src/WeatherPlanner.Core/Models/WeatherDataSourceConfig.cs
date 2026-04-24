namespace WeatherPlanner.Core.Models;

public class WeatherDataSourcesConfiguration
{
    public List<WeatherDataSourceConfig> Sources { get; set; } = new();
}

public class WeatherDataSourceConfig
{
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public string? PlanTier { get; set; }
    public List<string> SupportedTimeTypes { get; set; } = new();
    public Dictionary<string, List<string>> SupportedDataTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> SupportedElements { get; set; } = new();
    public Dictionary<string, List<string>> SupportedElementsByTimeType { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? ApiKey { get; set; }
    public string? Endpoint { get; set; }
    public int Priority { get; set; } = 100;
    public Dictionary<string, string> ParameterMapping { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> CurrentParameters { get; set; } = new();
    public List<string> HourlyParameters { get; set; } = new();
    public List<string> DailyParameters { get; set; } = new();
    public Dictionary<string, string> CurrentQueryParameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ForecastQueryParameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> HistoryQueryParameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> SupportedRegionTypes { get; set; } = new();
    public List<int> SupportedLeadHours { get; set; } = new();
    public List<string> RunCycles { get; set; } = new();
    public string? GridResolution { get; set; }
    public string? RootPath { get; set; }
    public string? FilePattern { get; set; }
    public string? InventoryPattern { get; set; }
    public Dictionary<string, string> VariableMapping { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? ExtractorRuntimePath { get; set; }
    public string? ExtractorScriptPath { get; set; }
    public int ExtractionTimeoutSeconds { get; set; } = 120;
    public int MaxGridCellsPerSlice { get; set; } = 4096;

    public string? ResolveApiKey()
    {
        return ResolveValue(ApiKey);
    }

    public string? ResolveRootPath()
    {
        return ResolveValue(RootPath);
    }

    public string? ResolveExtractorRuntimePath()
    {
        return ResolveValue(ExtractorRuntimePath);
    }

    public string? ResolveExtractorScriptPath()
    {
        return ResolveValue(ExtractorScriptPath);
    }

    public static string? ResolveValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        if (value.StartsWith("${", StringComparison.Ordinal) && value.EndsWith('}'))
        {
            var envVar = value[2..^1];
            return Environment.GetEnvironmentVariable(envVar) ?? string.Empty;
        }

        return value;
    }
}
