using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Plugins;

public class RegionalWeatherPlugin : BasePlugin
{
    private readonly IRegionalWeatherQueryService _regionalWeatherQueryService;

    public RegionalWeatherPlugin(
        IRegionalWeatherQueryService regionalWeatherQueryService,
        ILogger<RegionalWeatherPlugin>? logger = null) : base(logger)
    {
        _regionalWeatherQueryService = regionalWeatherQueryService;
    }

    public override string Name => "RegionalWeatherPlugin";

    public override string Description => "Regional forecast plugin - supports administrative, region pack, and bbox based regional forecast workflows";

    public override PluginCapabilityDescriptor Capability => new()
    {
        PluginName = Name,
        DisplayName = "区域天气预报",
        Category = PluginCategory.WeatherQuery,
        Summary = "面向区域范围的天气预报查询插件，输出结构化区域预报结果。",
        UserFacingCapabilities =
        [
            "支持行政区、区域包、bbox 的区域预报请求",
            "支持区域概况、行政区排行、区域时间序列和网格快照",
            "返回可继续进入 deliveryDecision 主链的结构化结果"
        ],
        Limitations =
        [
            "当前阶段仅支持区域预报，不支持区域历史观测"
        ]
    };

    public override async Task<PluginResult> ExecuteAsync(PluginContext context)
    {
        try
        {
            var task = context.RegionalWeatherTask
                ?? _regionalWeatherQueryService.BuildTaskRequest(context.Parameters, context.StandardParameters, context.UserQuery);
            var result = await _regionalWeatherQueryService.QueryAsync(task);

            if (!result.Success)
            {
                return Failure(result.ErrorMessage ?? "Regional weather query failed.");
            }

            Logger?.LogInformation(
                "Regional weather query succeeded via {Source} for {RegionType}:{RegionName}",
                result.SourceName,
                result.Region.RegionType,
                result.Region.Name);

            return Success(
                result,
                result.Summary ?? $"{result.Region.Name ?? result.Region.RegionType} regional weather query succeeded via {result.SourceName}");
        }
        catch (Exception ex)
        {
            Logger?.LogError(ex, "Regional weather query failed");
            return Failure($"Regional weather query failed: {ex.Message}");
        }
    }
}
