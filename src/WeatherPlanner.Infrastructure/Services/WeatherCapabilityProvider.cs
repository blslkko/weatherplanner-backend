using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public sealed class WeatherCapabilityProvider : IWeatherCapabilityProvider
{
    private static readonly HashSet<string> NaturalLanguageQueryableElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "temperature",
        "humidity",
        "wind_speed",
        "precipitation",
        "pressure",
        "apparent_temperature",
        "dew_point",
        "heat_index",
        "wind_chill",
        "air_quality",
        "pollen",
        "evapotranspiration",
        "visibility",
        "cloud_cover",
        "uv_index",
        "wind_direction",
        "wind_gust",
        "weather_condition"
    };

    private static readonly HashSet<string> ExportableElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "temperature",
        "temperature_max",
        "temperature_min",
        "temperature_avg",
        "apparent_temperature",
        "dew_point",
        "heat_index",
        "wind_chill",
        "humidity",
        "wind_speed",
        "wind_direction",
        "wind_gust",
        "pressure",
        "precipitation",
        "precipitation_probability",
        "chance_of_snow",
        "cloud_cover",
        "visibility",
        "uv_index",
        "weather_condition",
        "air_quality",
        "pollen",
        "evapotranspiration"
    };

    private static readonly Dictionary<string, (bool SupportsVisualization, bool SupportsFocusedSummary, bool PreferSummaryCardWhenSinglePoint, string Unit, string SummaryKey)> DeliveryMetadata =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["temperature"] = (true, true, false, "C", "temperature"),
            ["precipitation"] = (true, true, false, "mm", "precipitation"),
            ["humidity"] = (true, true, false, "%", "humidity"),
            ["wind_speed"] = (true, true, true, "m/s", "wind_speed"),
            ["pressure"] = (true, true, true, "hPa", "pressure"),
            ["apparent_temperature"] = (true, true, true, "C", "apparent_temperature"),
            ["visibility"] = (true, true, true, "m", "visibility"),
            ["uv_index"] = (true, true, true, "index", "uv_index"),
            ["cloud_cover"] = (true, true, true, "%", "cloud_cover")
        };

    private static readonly Dictionary<string, string> DisplayNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["temperature"] = "温度",
        ["temperature_max"] = "最高温",
        ["temperature_min"] = "最低温",
        ["temperature_avg"] = "平均温度",
        ["apparent_temperature"] = "体感温度",
        ["dew_point"] = "露点",
        ["heat_index"] = "热指数",
        ["wind_chill"] = "风寒",
        ["humidity"] = "湿度",
        ["wind_speed"] = "风速",
        ["wind_direction"] = "风向",
        ["wind_gust"] = "阵风",
        ["pressure"] = "气压",
        ["precipitation"] = "降水",
        ["precipitation_probability"] = "降水概率",
        ["chance_of_snow"] = "降雪概率",
        ["cloud_cover"] = "云量",
        ["visibility"] = "能见度",
        ["uv_index"] = "紫外线指数",
        ["weather_condition"] = "天气现象",
        ["air_quality"] = "空气质量",
        ["pollen"] = "花粉",
        ["evapotranspiration"] = "蒸散量"
    };

    private readonly IReadOnlyList<DataSourceCapabilityDescriptor> _dataSources;
    private readonly WeatherElementCapabilityMatrix _matrix;
    private readonly RegionalForecastCapabilitySnapshot _regionalForecast;

    public WeatherCapabilityProvider(WeatherDataSourcesConfiguration configuration)
    {
        _dataSources = BuildDataSourceCapabilities(configuration);
        _matrix = BuildMatrix(_dataSources);
        _regionalForecast = BuildRegionalForecastCapability(_dataSources);
    }

    public IReadOnlyList<DataSourceCapabilityDescriptor> GetDataSourceCapabilities() => _dataSources;

    public WeatherElementCapabilityMatrix GetWeatherElementMatrix() => _matrix;

    public RegionalForecastCapabilitySnapshot GetRegionalForecastCapability() => _regionalForecast;

    public WeatherElementCapabilityDescriptor? GetElementCapability(string element)
    {
        return _matrix.Elements.FirstOrDefault(item => item.Name.Equals(element, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<string> GetSupportedElementsForTimeType(string timeType)
    {
        return _matrix.Elements
            .Where(element => element.PubliclyDeclared && element.SupportedSources.Any(source => source.SupportedTimeTypes.Contains(timeType, StringComparer.OrdinalIgnoreCase)))
            .Select(element => element.Name)
            .OrderBy(static item => item, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<string> GetSupportedRegionalElementsForTimeType(string timeType)
    {
        return _regionalForecast.SupportedElementsByTimeType.TryGetValue(timeType, out var elements)
            ? elements
            : [];
    }

    private static IReadOnlyList<DataSourceCapabilityDescriptor> BuildDataSourceCapabilities(WeatherDataSourcesConfiguration configuration)
    {
        return configuration.Sources
            .Where(static source => source.Enabled)
            .Select(source => new DataSourceCapabilityDescriptor
            {
                Name = source.Name,
                Enabled = source.Enabled,
                PlanTier = source.PlanTier,
                SupportedTimeTypes = [.. source.SupportedTimeTypes],
                SupportedDataTypes = source.SupportedDataTypes.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value.ToList(),
                    StringComparer.OrdinalIgnoreCase),
                SupportedElements = source.SupportedElements
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(static item => item, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                SupportedElementsByTimeType = BuildSupportedElementsByTimeType(source),
                SupportedRegionTypes = source.SupportedRegionTypes
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(static item => item, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                EnabledQueryFeatures = BuildEnabledQueryFeatures(source)
            })
            .OrderBy(source => source.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static Dictionary<string, List<string>> BuildSupportedElementsByTimeType(WeatherDataSourceConfig source)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var timeType in source.SupportedTimeTypes.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var configured = source.SupportedElementsByTimeType.TryGetValue(timeType, out var elements) && elements.Count > 0
                ? elements
                : source.SupportedElements;

            result[timeType] = configured
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static item => item, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return result;
    }

    private static Dictionary<string, string> BuildEnabledQueryFeatures(WeatherDataSourceConfig source)
    {
        var enabledFeatures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pair in source.CurrentQueryParameters)
        {
            enabledFeatures[$"current.{pair.Key}"] = pair.Value;
        }

        foreach (var pair in source.ForecastQueryParameters)
        {
            enabledFeatures[$"forecast.{pair.Key}"] = pair.Value;
        }

        foreach (var pair in source.HistoryQueryParameters)
        {
            enabledFeatures[$"history.{pair.Key}"] = pair.Value;
        }

        return enabledFeatures;
    }

    private static WeatherElementCapabilityMatrix BuildMatrix(IReadOnlyList<DataSourceCapabilityDescriptor> dataSources)
    {
        var elements = dataSources
            .SelectMany(source => source.SupportedElementsByTimeType.SelectMany(pair => pair.Value.Select(element => new { Element = element, TimeType = pair.Key, Source = source.Name })))
            .GroupBy(item => item.Element, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                DeliveryMetadata.TryGetValue(group.Key, out var deliveryMetadata);

                return new WeatherElementCapabilityDescriptor
                {
                    Name = group.Key,
                    DisplayName = DisplayNames.TryGetValue(group.Key, out var displayName) ? displayName : group.Key,
                    SupportsNaturalLanguageQuery = NaturalLanguageQueryableElements.Contains(group.Key),
                    SupportsExport = ExportableElements.Contains(group.Key),
                    SupportsRecommendedVisualization = deliveryMetadata.SupportsVisualization,
                    SupportsFocusedSummary = deliveryMetadata.SupportsFocusedSummary,
                    PreferSummaryCardWhenSinglePoint = deliveryMetadata.PreferSummaryCardWhenSinglePoint,
                    VisualizationUnit = deliveryMetadata.Unit,
                    SummaryTemplateKey = deliveryMetadata.SummaryKey,
                    PubliclyDeclared = !group.Key.Equals("chance_of_rain", StringComparison.OrdinalIgnoreCase),
                    SupportedSources = group
                        .GroupBy(item => item.Source, StringComparer.OrdinalIgnoreCase)
                        .Select(sourceGroup => new WeatherElementSupportBySource
                        {
                            SourceName = sourceGroup.Key,
                            SupportedTimeTypes = sourceGroup
                                .Select(item => item.TimeType)
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .OrderBy(static item => item, StringComparer.OrdinalIgnoreCase)
                                .ToList()
                        })
                        .OrderBy(source => source.SourceName, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                };
            })
            .OrderBy(static item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new WeatherElementCapabilityMatrix
        {
            Elements = elements
        };
    }

    private static RegionalForecastCapabilitySnapshot BuildRegionalForecastCapability(IReadOnlyList<DataSourceCapabilityDescriptor> dataSources)
    {
        var regionalSources = dataSources
            .Where(static source => source.SupportedRegionTypes.Count > 0
                && source.SupportedTimeTypes.Contains("Forecast", StringComparer.OrdinalIgnoreCase))
            .ToList();

        var supportedElementsByTimeType = regionalSources
            .SelectMany(source => source.SupportedElementsByTimeType.Select(pair => new
            {
                pair.Key,
                Elements = pair.Value
            }))
            .GroupBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group
                    .SelectMany(static pair => pair.Elements)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(static item => item, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        return new RegionalForecastCapabilitySnapshot
        {
            Enabled = regionalSources.Count > 0,
            SupportedSources = regionalSources
                .Select(static source => source.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static item => item, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            SupportedRegionTypes = regionalSources
                .SelectMany(static source => source.SupportedRegionTypes)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static item => item, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            SupportedElementsByTimeType = supportedElementsByTimeType,
            SupportedDeliveryModes =
            [
                "regional_summary",
                "regional_ranking",
                "regional_timeseries",
                "regional_snapshot"
            ],
            Limitations =
            [
                "Phase 1 currently supports forecast-only regional workflows.",
                "Precise polygon clipping is not enabled yet; region geometry may be reduced to a bbox analysis window.",
                "Area-ratio thematic statistics are not enabled in Phase 1."
            ]
        };
    }
}
