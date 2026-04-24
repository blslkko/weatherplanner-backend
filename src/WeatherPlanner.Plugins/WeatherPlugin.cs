using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Plugins;

public class WeatherPlugin : BasePlugin
{
    private readonly IWeatherQueryService _weatherQueryService;
    private readonly IWeatherSeriesProcessingService _weatherSeriesProcessingService;
    private readonly IWeatherUnitConversionService _weatherUnitConversionService;

    public WeatherPlugin(
        IWeatherQueryService weatherQueryService,
        IWeatherSeriesProcessingService weatherSeriesProcessingService,
        ILogger<WeatherPlugin>? logger = null)
        : this(weatherQueryService, weatherSeriesProcessingService, new WeatherUnitConversionService(), logger)
    {
    }

    public WeatherPlugin(
        IWeatherQueryService weatherQueryService,
        IWeatherSeriesProcessingService weatherSeriesProcessingService,
        IWeatherUnitConversionService weatherUnitConversionService,
        ILogger<WeatherPlugin>? logger = null) : base(logger)
    {
        _weatherQueryService = weatherQueryService;
        _weatherSeriesProcessingService = weatherSeriesProcessingService;
        _weatherUnitConversionService = weatherUnitConversionService;
    }

    public override string Name => "WeatherPlugin";
    public override string Description => "Weather data query plugin - supports real-time, forecast, and historical data";
    public override PluginCapabilityDescriptor Capability => new()
    {
        PluginName = Name,
        DisplayName = "天气查询",
        Category = PluginCategory.WeatherQuery,
        Summary = "查询实时天气、未来预报和历史天气数据。",
        UserFacingCapabilities =
        [
            "支持自然语言天气查询、历史天气查询和坐标天气查询",
            "支持多城市对比前的基础天气数据拉取",
            "支持实时、预报、历史三类天气结果"
        ],
        Limitations =
        [
            "未来预报最多按 14 天处理"
        ]
    };

    public override async Task<PluginResult> ExecuteAsync(PluginContext context)
    {
        try
        {
            var weatherTask = context.WeatherTask
                ?? _weatherQueryService.BuildTaskRequest(context.Parameters, context.StandardParameters, context.UserQuery);
            var result = await _weatherQueryService.QueryAsync(weatherTask);
            if (!result.Success)
            {
                return Failure(result.ErrorMessage ?? "Weather query failed.");
            }

            var effectiveGranularity = ResolveEffectiveGranularity(weatherTask, result);
            var processed = _weatherSeriesProcessingService.Process(result, context.UserQuery, effectiveGranularity);
            var displayResult = _weatherUnitConversionService.ConvertToDisplay(processed.WeatherResult);

            Logger?.LogInformation(
                "Weather query succeeded via {Source} for {Location} with granularity {Granularity}",
                displayResult.SourceName,
                displayResult.LocationName,
                effectiveGranularity);

            return Success(
                displayResult,
                displayResult.Summary ?? $"{displayResult.LocationName} weather query succeeded via {displayResult.SourceName}");
        }
        catch (Exception ex)
        {
            Logger?.LogError(ex, "Weather query failed");
            return Failure($"Weather query failed: {ex.Message}");
        }
    }

    private static string ResolveEffectiveGranularity(WeatherTaskRequest weatherTask, WeatherQueryResult result)
    {
        if (weatherTask.Processing is not null)
        {
            return weatherTask.Processing.Mode switch
            {
                "aggregate_daily" => "daily",
                "aggregate_weekly" => "weekly",
                "fixed_time_slice" => "fixed_time_slice",
                _ => weatherTask.Granularity
            };
        }

        return weatherTask.Granularity ?? result.RequestedInterval;
    }
}
