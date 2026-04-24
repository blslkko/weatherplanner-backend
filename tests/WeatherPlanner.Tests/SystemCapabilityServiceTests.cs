using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.Infrastructure.Services;
using WeatherPlanner.Plugins;

namespace WeatherPlanner.Tests;

public class SystemCapabilityServiceTests
{
    [Fact]
    public void GetSnapshotShouldAggregateCurrentPluginsChartsDataSourcesAndLimitations()
    {
        var service = new SystemCapabilityService(
            CreatePluginRegistry(),
            CreateWeatherDataSourcesConfiguration(),
            NullLogger<SystemCapabilityService>.Instance);

        var snapshot = service.GetSnapshot();

        Assert.Equal(7, snapshot.Plugins.Count);
        Assert.Contains(snapshot.Plugins, plugin => plugin.PluginName == "WeatherPlugin");
        Assert.Contains(snapshot.Plugins, plugin => plugin.PluginName == "ChartPlugin");
        Assert.Contains("line_chart", snapshot.Charts.Supported);
        Assert.Contains("gauge_card", snapshot.Charts.Supported);
        Assert.Contains("grid_snapshot_card", snapshot.Charts.Supported);
        Assert.Contains("scatter", snapshot.Charts.UnsupportedWithFallback);
        Assert.Contains(snapshot.GlobalLimitations, limitation => limitation.Contains("14", StringComparison.Ordinal));
        Assert.Equal(2, snapshot.DataSources.Count);
        Assert.NotEmpty(snapshot.WeatherElements.Elements);

        var weatherApi = Assert.Single(snapshot.DataSources.Where(source => source.Name == "WeatherAPI"));
        Assert.Equal("Business", weatherApi.PlanTier);
        Assert.Contains("air_quality", weatherApi.SupportedElements);
        Assert.Contains("pollen", weatherApi.SupportedElements);
        Assert.Contains("evapotranspiration", weatherApi.SupportedElements);
        Assert.Contains("Forecast", weatherApi.SupportedElementsByTimeType.Keys);
        Assert.Contains("Historical", weatherApi.SupportedElementsByTimeType.Keys);
        Assert.Contains("pressure", weatherApi.SupportedElementsByTimeType["Forecast"]);

        Assert.DoesNotContain(snapshot.DataSources, source => string.Equals(source.Name, "GRIB2", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TryCreateAnswerShouldIncludeDynamicallyRegisteredPluginCapability()
    {
        var registry = CreatePluginRegistry();
        registry.RegisterPlugin(new DynamicCapabilityPlugin());
        var service = new SystemCapabilityService(
            registry,
            CreateWeatherDataSourcesConfiguration(),
            NullLogger<SystemCapabilityService>.Instance);

        var recognized = service.TryCreateAnswer("你有什么功能", out var answer);

        Assert.True(recognized);
        Assert.Contains("扩展测试能力", answer.Message, StringComparison.Ordinal);
        Assert.Contains(answer.Snapshot.Plugins, plugin => plugin.PluginName == "DynamicCapabilityPlugin");
    }

    [Fact]
    public void TryCreateAnswerShouldReturnChartFocusedAnswer()
    {
        var service = new SystemCapabilityService(
            CreatePluginRegistry(),
            CreateWeatherDataSourcesConfiguration(),
            NullLogger<SystemCapabilityService>.Instance);

        var recognized = service.TryCreateAnswer("支持哪些图表", out var answer);

        Assert.True(recognized);
        Assert.Equal(SystemCapabilityQuestionType.Charts, answer.QuestionType);
        Assert.Contains("line_chart", answer.Message, StringComparison.Ordinal);
        Assert.Contains("histogram_chart", answer.Message, StringComparison.Ordinal);
        Assert.Contains("grid_snapshot_card", answer.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryCreateAnswerShouldReturnEnabledDataSourcesOnly()
    {
        var service = new SystemCapabilityService(
            CreatePluginRegistry(),
            CreateWeatherDataSourcesConfiguration(),
            NullLogger<SystemCapabilityService>.Instance);

        var recognized = service.TryCreateAnswer("支持哪些数据源", out var answer);

        Assert.True(recognized);
        Assert.Equal(SystemCapabilityQuestionType.DataSources, answer.QuestionType);
        Assert.Contains("WeatherAPI", answer.Message, StringComparison.Ordinal);
        Assert.Contains("Open-Meteo", answer.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("GRIB2", answer.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryCreateAnswerShouldReturnWeatherElementsAnswer()
    {
        var service = new SystemCapabilityService(
            CreatePluginRegistry(),
            CreateWeatherDataSourcesConfiguration(),
            NullLogger<SystemCapabilityService>.Instance);

        var recognized = service.TryCreateAnswer("你还可以查询哪些气象要素", out var answer);

        Assert.True(recognized);
        Assert.Equal(SystemCapabilityQuestionType.WeatherElements, answer.QuestionType);
        Assert.Contains("预报支持要素", answer.Message, StringComparison.Ordinal);
        Assert.Contains("温度", answer.Message, StringComparison.Ordinal);
        Assert.Contains("湿度", answer.Message, StringComparison.Ordinal);
        Assert.Contains("空气质量", answer.Message, StringComparison.Ordinal);
        Assert.Contains("花粉", answer.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryCreateAnswerShouldNotTreatConcreteExportFollowUpAsCapabilityQuestion()
    {
        var service = new SystemCapabilityService(
            CreatePluginRegistry(),
            CreateWeatherDataSourcesConfiguration(),
            NullLogger<SystemCapabilityService>.Instance);

        var recognized = service.TryCreateAnswer("请把刚才这份“上海市温度结果”结果当前的日级结果导出成 CSV。", out _);

        Assert.False(recognized);
    }

    [Fact]
    public void GetSnapshotShouldIncludeRegionalForecastCapabilityWhenRegionalSourceIsEnabled()
    {
        var service = new SystemCapabilityService(
            CreatePluginRegistry(),
            CreateRegionalWeatherDataSourcesConfiguration(),
            NullLogger<SystemCapabilityService>.Instance);

        var snapshot = service.GetSnapshot();

        Assert.True(snapshot.RegionalForecast.Enabled);
        Assert.Contains("GRIB2", snapshot.RegionalForecast.SupportedSources);
        Assert.Contains(RegionTypes.Administrative, snapshot.RegionalForecast.SupportedRegionTypes);
        Assert.Contains("regional_timeseries", snapshot.RegionalForecast.SupportedDeliveryModes);
        Assert.Contains("temperature", snapshot.RegionalForecast.SupportedElementsByTimeType["Forecast"]);
    }

    [Fact]
    public void TryCreateAnswerShouldMentionRegionalForecastCapabilityInGeneralAnswer()
    {
        var service = new SystemCapabilityService(
            CreatePluginRegistry(),
            CreateRegionalWeatherDataSourcesConfiguration(),
            NullLogger<SystemCapabilityService>.Instance);

        var recognized = service.TryCreateAnswer("你有什么功能", out var answer);

        Assert.True(recognized);
        Assert.Contains("区域预报", answer.Message, StringComparison.Ordinal);
        Assert.Contains("administrative", answer.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("regional_summary", answer.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GRIB2", answer.Message, StringComparison.Ordinal);
    }

    private static TestPluginRegistry CreatePluginRegistry()
    {
        var registry = new TestPluginRegistry();
        registry.RegisterPlugin(new WeatherPlugin(new StubWeatherQueryService(), new WeatherSeriesProcessingService(), NullLogger<WeatherPlugin>.Instance));
        registry.RegisterPlugin(new AnalysisPlugin(NullLogger<AnalysisPlugin>.Instance));
        registry.RegisterPlugin(new ComparePlugin(NullLogger<ComparePlugin>.Instance));
        registry.RegisterPlugin(new ChartPlugin(NullLogger<ChartPlugin>.Instance));
        registry.RegisterPlugin(new ExportPlugin(NullLogger<ExportPlugin>.Instance));
        registry.RegisterPlugin(new ReportPlugin(NullLogger<ReportPlugin>.Instance));
        registry.RegisterPlugin(new AlertPlugin(NullLogger<AlertPlugin>.Instance));
        return registry;
    }

    private static WeatherDataSourcesConfiguration CreateWeatherDataSourcesConfiguration()
    {
        return new WeatherDataSourcesConfiguration
        {
            Sources =
            [
                new WeatherDataSourceConfig
                {
                    Name = "WeatherAPI",
                    Enabled = true,
                    PlanTier = "Business",
                    SupportedTimeTypes = ["Forecast", "Historical", "RealTime"],
                    SupportedElements = ["temperature", "humidity", "wind_speed", "precipitation", "air_quality", "pollen", "evapotranspiration"],
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["temperature", "humidity", "wind_speed", "precipitation", "air_quality", "pollen", "evapotranspiration", "pressure"],
                        ["Historical"] = ["temperature", "humidity", "wind_speed", "precipitation", "air_quality", "pollen"],
                        ["RealTime"] = ["temperature", "humidity", "wind_speed", "precipitation", "air_quality"]
                    },
                    SupportedDataTypes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["Grid"],
                        ["Historical"] = ["Grid"],
                        ["RealTime"] = ["Grid"]
                    },
                    ForecastQueryParameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["aqi"] = "yes",
                        ["pollen"] = "yes",
                        ["et0"] = "yes"
                    }
                },
                new WeatherDataSourceConfig
                {
                    Name = "Open-Meteo",
                    Enabled = true,
                    SupportedTimeTypes = ["Forecast", "Historical", "RealTime"],
                    SupportedElements = ["temperature", "humidity", "wind_speed", "precipitation", "cloud_cover", "visibility", "uv_index", "weather_condition"],
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["temperature", "humidity", "wind_speed", "precipitation", "cloud_cover", "visibility", "uv_index", "weather_condition"],
                        ["Historical"] = ["temperature", "humidity", "wind_speed", "precipitation", "cloud_cover", "visibility", "uv_index", "weather_condition"],
                        ["RealTime"] = ["temperature", "humidity", "wind_speed", "precipitation", "cloud_cover", "visibility", "uv_index", "weather_condition"]
                    },
                    SupportedDataTypes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["Grid"],
                        ["Historical"] = ["Grid"],
                        ["RealTime"] = ["Grid"]
                    }
                },
                new WeatherDataSourceConfig
                {
                    Name = "GRIB2",
                    Enabled = false,
                    SupportedTimeTypes = ["Forecast", "Historical"],
                    SupportedDataTypes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["Grid"],
                        ["Historical"] = ["Grid"]
                    }
                }
            ]
        };
    }

    private static WeatherDataSourcesConfiguration CreateRegionalWeatherDataSourcesConfiguration()
    {
        return new WeatherDataSourcesConfiguration
        {
            Sources =
            [
                new WeatherDataSourceConfig
                {
                    Name = "GRIB2",
                    Enabled = true,
                    PlanTier = "Offline",
                    SupportedTimeTypes = ["Forecast", "Historical"],
                    SupportedDataTypes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["Grid"],
                        ["Historical"] = ["Grid"]
                    },
                    SupportedRegionTypes = [RegionTypes.Administrative, RegionTypes.RegionPack, RegionTypes.BoundingBox],
                    SupportedElements = ["temperature", "wind_speed", "precipitation", "pressure"],
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["temperature", "wind_speed", "precipitation", "pressure"],
                        ["Historical"] = ["temperature"]
                    }
                }
            ]
        };
    }

    private sealed class TestPluginRegistry : IPluginRegistry
    {
        private readonly Dictionary<string, IPlugin> _plugins = new(StringComparer.OrdinalIgnoreCase);

        public IPlugin? GetPlugin(string name) => _plugins.TryGetValue(name, out var plugin) ? plugin : null;

        public IEnumerable<IPlugin> GetAllPlugins() => _plugins.Values;

        public void RegisterPlugin(IPlugin plugin) => _plugins[plugin.Name] = plugin;
    }

    private sealed class StubWeatherQueryService : IWeatherQueryService
    {
        public WeatherTaskRequest BuildTaskRequest(
            IDictionary<string, object> parameters,
            IDictionary<string, object>? standardParameters = null,
            string? userQuery = null)
        {
            throw new NotSupportedException();
        }

        public Task<WeatherQueryResult> QueryAsync(
            IDictionary<string, object> parameters,
            IDictionary<string, object>? standardParameters = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<WeatherQueryResult> QueryAsync(WeatherTaskRequest taskRequest, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class DynamicCapabilityPlugin : IPlugin
    {
        public string Name => "DynamicCapabilityPlugin";
        public string Description => "Dynamic capability test plugin";
        public PluginCapabilityDescriptor Capability => new()
        {
            PluginName = Name,
            DisplayName = "扩展测试能力",
            Category = PluginCategory.Report,
            Summary = "用于验证新增插件会自动进入能力回答。",
            UserFacingCapabilities = ["支持动态注册后的能力自动出现在系统回答中。"]
        };

        public Task<PluginResult> ExecuteAsync(PluginContext context)
        {
            throw new NotSupportedException();
        }
    }
}
