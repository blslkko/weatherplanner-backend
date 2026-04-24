using System.Text.RegularExpressions;

namespace WeatherPlanner.Core.Models;

public class WeatherWorkflowDefinition
{
    public string WorkflowType { get; set; } = "weather.multi-step";
    public List<WeatherWorkflowTarget> Targets { get; set; } = new();
    public bool IncludeExport { get; set; }
    public string ExportFormat { get; set; } = "csv";
    public bool IncludeReport { get; set; }
    public string ReportFocus { get; set; } = "temperature";
    public string Notes { get; set; } = string.Empty;
}

public class WeatherWorkflowTarget
{
    public string City { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string RelativeDayText { get; set; } = string.Empty;
    public string TimeRangeText { get; set; } = string.Empty;
    public string LocationName { get; set; } = string.Empty;
}

public class WeatherWorkflowTemplateParameter
{
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string DefaultValue { get; set; } = string.Empty;
    public bool IsRequired { get; set; } = true;
}

public class RenderedWeatherWorkflow
{
    public WeatherWorkflowDefinition Definition { get; set; } = new();
    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> MissingParameters { get; set; } = new();
    public bool IsValid => MissingParameters.Count == 0;
    public string Query { get; set; } = string.Empty;
}

public static class WeatherWorkflowTemplateRenderer
{
    private static readonly Regex PlaceholderPattern = new(@"\{\{(?<key>[A-Za-z0-9_\-]+)\}\}", RegexOptions.Compiled);

    public static IReadOnlyList<string> DiscoverParameterKeys(WeatherWorkflowDefinition definition)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        AddKeys(keys, definition.WorkflowType);
        AddKeys(keys, definition.ExportFormat);
        AddKeys(keys, definition.ReportFocus);
        AddKeys(keys, definition.Notes);

        foreach (var target in definition.Targets)
        {
            AddKeys(keys, target.City);
            AddKeys(keys, target.RelativeDayText);
            AddKeys(keys, target.TimeRangeText);
            AddKeys(keys, target.LocationName);
        }

        return keys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static RenderedWeatherWorkflow Render(
        WeatherWorkflowDefinition definition,
        IEnumerable<WeatherWorkflowTemplateParameter>? templateParameters = null,
        IReadOnlyDictionary<string, string>? parameters = null)
    {
        var normalizedParameters = BuildParameterDictionary(templateParameters, parameters);

        var rendered = new WeatherWorkflowDefinition
        {
            WorkflowType = Replace(definition.WorkflowType, normalizedParameters),
            IncludeExport = definition.IncludeExport,
            ExportFormat = Replace(definition.ExportFormat, normalizedParameters),
            IncludeReport = definition.IncludeReport,
            ReportFocus = Replace(definition.ReportFocus, normalizedParameters),
            Notes = Replace(definition.Notes, normalizedParameters),
            Targets = definition.Targets.Select(target => new WeatherWorkflowTarget
            {
                City = Replace(target.City, normalizedParameters),
                LocationName = Replace(target.LocationName, normalizedParameters),
                RelativeDayText = Replace(target.RelativeDayText, normalizedParameters),
                TimeRangeText = Replace(target.TimeRangeText, normalizedParameters),
                Latitude = target.Latitude,
                Longitude = target.Longitude
            }).ToList()
        };

        var missingParameters = DetermineMissingParameters(rendered, templateParameters, normalizedParameters);

        return new RenderedWeatherWorkflow
        {
            Definition = rendered,
            Parameters = normalizedParameters,
            MissingParameters = missingParameters,
            Query = WeatherWorkflowQueryBuilder.BuildQuery(rendered)
        };
    }

    private static Dictionary<string, string> BuildParameterDictionary(
        IEnumerable<WeatherWorkflowTemplateParameter>? templateParameters,
        IReadOnlyDictionary<string, string>? parameters)
    {
        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (templateParameters != null)
        {
            foreach (var parameter in templateParameters)
            {
                if (!string.IsNullOrWhiteSpace(parameter.Key) && !string.IsNullOrWhiteSpace(parameter.DefaultValue))
                {
                    normalized[parameter.Key] = parameter.DefaultValue;
                }
            }
        }

        if (parameters != null)
        {
            foreach (var pair in parameters)
            {
                normalized[pair.Key] = pair.Value;
            }
        }

        return normalized;
    }

    private static List<string> DetermineMissingParameters(
        WeatherWorkflowDefinition definition,
        IEnumerable<WeatherWorkflowTemplateParameter>? templateParameters,
        IReadOnlyDictionary<string, string> parameters)
    {
        var discoveredKeys = DiscoverParameterKeys(definition);
        var missingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var key in discoveredKeys)
        {
            if (!parameters.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            {
                missingKeys.Add(key);
            }
        }

        if (templateParameters != null)
        {
            foreach (var parameter in templateParameters.Where(item => item.IsRequired))
            {
                if (!parameters.TryGetValue(parameter.Key, out var value) || string.IsNullOrWhiteSpace(value))
                {
                    missingKeys.Add(parameter.Key);
                }
            }
        }

        return missingKeys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void AddKeys(HashSet<string> keys, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (Match match in PlaceholderPattern.Matches(value))
        {
            keys.Add(match.Groups["key"].Value);
        }
    }

    private static string Replace(string value, IReadOnlyDictionary<string, string> parameters)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        return PlaceholderPattern.Replace(value, match =>
        {
            var key = match.Groups["key"].Value;
            return parameters.TryGetValue(key, out var replacement) ? replacement : match.Value;
        });
    }
}

public static class WeatherWorkflowQueryBuilder
{
    public static string BuildQuery(WeatherWorkflowDefinition definition)
    {
        if (definition.Targets.Count == 0)
        {
            return string.Empty;
        }

        var queryParts = new List<string>();

        foreach (var target in definition.Targets)
        {
            var locationText = BuildLocationText(target);
            var timeText = !string.IsNullOrWhiteSpace(target.TimeRangeText)
                ? target.TimeRangeText
                : string.IsNullOrWhiteSpace(target.RelativeDayText) ? "今天" : target.RelativeDayText;

            queryParts.Add($"查询{locationText}{timeText}的天气");
        }

        if (definition.IncludeExport)
        {
            queryParts.Add($"把这些数据导出为{definition.ExportFormat}文件");
        }

        if (definition.IncludeReport)
        {
            var reportFocus = string.IsNullOrWhiteSpace(definition.ReportFocus) ? "温度" : definition.ReportFocus;
            queryParts.Add($"对比这些地点的{reportFocus}变化并形成报告");
        }

        if (!string.IsNullOrWhiteSpace(definition.Notes))
        {
            queryParts.Add(definition.Notes.Trim());
        }

        return string.Join("，再", queryParts);
    }

    private static string BuildLocationText(WeatherWorkflowTarget target)
    {
        if (!string.IsNullOrWhiteSpace(target.City))
        {
            return target.City.Trim();
        }

        if (!string.IsNullOrWhiteSpace(target.LocationName))
        {
            return target.LocationName.Trim();
        }

        if (target.Longitude.HasValue && target.Latitude.HasValue)
        {
            return FormattableString.Invariant($"经度{target.Longitude:0.##}°E,纬度{target.Latitude:0.##}°N地点");
        }

        return "目标地点";
    }
}
