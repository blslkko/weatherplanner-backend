using System.Text;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public sealed class SystemCapabilityService : ISystemCapabilityService
{
    private static readonly string[] SupportedCharts =
    [
        "line_chart",
        "pie_chart",
        "gauge_card",
        "histogram_chart",
        "grid_snapshot_card"
    ];

    private static readonly string[] UnsupportedChartsWithFallback =
    [
        "scatter",
        "heatmap",
        "boxplot",
        "radar",
        "bubble",
        "map"
    ];

    private static readonly string[] DefaultWeatherElements =
    [
        "temperature",
        "humidity",
        "wind_speed",
        "precipitation"
    ];

    private readonly IPluginRegistry _pluginRegistry;
    private readonly IWeatherCapabilityProvider _weatherCapabilityProvider;
    private readonly ILogger<SystemCapabilityService> _logger;

    public SystemCapabilityService(
        IPluginRegistry pluginRegistry,
        WeatherDataSourcesConfiguration weatherDataSourcesConfiguration,
        ILogger<SystemCapabilityService> logger,
        IWeatherCapabilityProvider? weatherCapabilityProvider = null)
    {
        _pluginRegistry = pluginRegistry;
        _weatherCapabilityProvider = weatherCapabilityProvider ?? new WeatherCapabilityProvider(weatherDataSourcesConfiguration);
        _logger = logger;
    }

    public SystemCapabilitySnapshot GetSnapshot()
    {
        var plugins = _pluginRegistry.GetAllPlugins()
            .Select(plugin => plugin.Capability)
            .OrderBy(capability => capability.Category)
            .ThenBy(capability => capability.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var dataSources = _weatherCapabilityProvider.GetDataSourceCapabilities().ToList();
        var weatherElements = _weatherCapabilityProvider.GetWeatherElementMatrix();
        var regionalForecast = _weatherCapabilityProvider.GetRegionalForecastCapability();

        return new SystemCapabilitySnapshot
        {
            Plugins = plugins,
            Charts = new ChartCapabilitySnapshot
            {
                Supported = [.. SupportedCharts],
                UnsupportedWithFallback = [.. UnsupportedChartsWithFallback]
            },
            DataSources = dataSources,
            WeatherElements = weatherElements,
            RegionalForecast = regionalForecast,
            DeliveryCapabilities =
            [
                "支持 visualizations、delivery、execution、artifacts 和 artifactBundle 交付结构。",
                "支持导出 CSV、JSON、PNG 等结果文件。",
                "支持天气结果报告、分析报告和结果包详情查看。"
            ],
            SchedulingCapabilities =
            [
                "支持创建调度任务。",
                "支持 run-now、执行记录和最近执行摘要。",
                "支持任务详情、执行详情和结果包详情联动查看。"
            ],
            GlobalLimitations =
            [
                "未来预报最多按 14 天处理。",
                "找不到地点时会失败或追问，不会默认北京。",
                "scatter、heatmap、boxplot、radar、bubble、map 当前不直接支持，但会明确提示并给出替代建议。"
            ]
        };
    }

    public bool TryCreateAnswer(string userQuery, out SystemCapabilityAnswer answer)
    {
        var questionType = TryClassifyQuestion(userQuery);
        if (questionType == null)
        {
            answer = default!;
            return false;
        }

        answer = BuildAnswer(questionType.Value);
        _logger.LogInformation(
            "Built system capability answer for query '{Query}' as {QuestionType}",
            userQuery,
            questionType.Value);
        return true;
    }

    public bool TryCreateAnswer(string userQuery, CapabilityIntentTopic preferredTopic, out SystemCapabilityAnswer answer)
    {
        var questionType = MapTopic(preferredTopic) ?? TryClassifyQuestion(userQuery) ?? SystemCapabilityQuestionType.General;
        answer = BuildAnswer(questionType);
        _logger.LogInformation(
            "Built system capability answer for query '{Query}' with preferred topic {Topic}",
            userQuery,
            preferredTopic);
        return true;
    }

    private SystemCapabilityAnswer BuildAnswer(SystemCapabilityQuestionType questionType)
    {
        var snapshot = GetSnapshot();
        return new SystemCapabilityAnswer
        {
            QuestionType = questionType,
            Snapshot = snapshot,
            Message = questionType switch
            {
                SystemCapabilityQuestionType.Charts => BuildChartAnswer(snapshot),
                SystemCapabilityQuestionType.DataSources => BuildDataSourceAnswer(snapshot),
                SystemCapabilityQuestionType.ReportsAndExports => BuildReportsAndExportsAnswer(snapshot),
                SystemCapabilityQuestionType.WeatherElements => BuildWeatherElementsAnswer(snapshot),
                _ => BuildGeneralAnswer(snapshot)
            }
        };
    }

    private static SystemCapabilityQuestionType? TryClassifyQuestion(string userQuery)
    {
        var query = userQuery.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        if (IsWeatherElementsCapabilityQuery(query))
        {
            return SystemCapabilityQuestionType.WeatherElements;
        }

        if (IsChartCapabilityQuery(query))
        {
            return SystemCapabilityQuestionType.Charts;
        }

        if (IsDataSourceCapabilityQuery(query))
        {
            return SystemCapabilityQuestionType.DataSources;
        }

        if (IsReportsAndExportsCapabilityQuery(query))
        {
            return SystemCapabilityQuestionType.ReportsAndExports;
        }

        if (IsGeneralCapabilityQuery(query))
        {
            return SystemCapabilityQuestionType.General;
        }

        return null;
    }

    private static bool IsWeatherElementsCapabilityQuery(string query)
    {
        return ContainsAny(query, "气象要素", "天气要素", "天气指标", "天气参数", "气象参数")
            || (ContainsAny(query, "能查", "还能查", "还可以查", "支持", "可以查")
                && ContainsAny(query, "要素", "指标", "参数", "数据项", "字段"));
    }

    private static bool IsChartCapabilityQuery(string query)
    {
        return ContainsAny(query,
            "支持哪些图表",
            "支持什么图表",
            "支持哪些图型",
            "支持什么图型",
            "图表类型",
            "你能做哪些图",
            "你能做什么图",
            "你会哪些图",
            "你会画哪些图",
            "能画什么图",
            "有哪些图表",
            "chart",
            "charts");
    }

    private static bool IsDataSourceCapabilityQuery(string query)
    {
        return ContainsAny(query,
            "支持哪些数据源",
            "支持什么数据源",
            "有哪些数据源",
            "数据源",
            "weatherapi",
            "open-meteo");
    }

    private static bool IsReportsAndExportsCapabilityQuery(string query)
    {
        return ContainsAny(query,
            "可以生成什么报告",
            "可以导出什么结果",
            "支持哪些报告",
            "支持哪些导出",
            "导出能力",
            "报告能力",
            "报告和导出",
            "导出什么");
    }

    private static bool IsGeneralCapabilityQuery(string query)
    {
        return ContainsAny(query,
            "你有什么功能",
            "你能做什么",
            "你有什么能力",
            "系统能力",
            "系统功能",
            "你会什么",
            "help",
            "capability");
    }

    private static SystemCapabilityQuestionType? MapTopic(CapabilityIntentTopic topic)
    {
        return topic switch
        {
            CapabilityIntentTopic.General => SystemCapabilityQuestionType.General,
            CapabilityIntentTopic.Charts => SystemCapabilityQuestionType.Charts,
            CapabilityIntentTopic.DataSources => SystemCapabilityQuestionType.DataSources,
            CapabilityIntentTopic.ReportsAndExports => SystemCapabilityQuestionType.ReportsAndExports,
            CapabilityIntentTopic.WeatherElements => SystemCapabilityQuestionType.WeatherElements,
            _ => null
        };
    }

    private static bool ContainsAny(string value, params string[] tokens)
    {
        return tokens.Any(token => value.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildGeneralAnswer(SystemCapabilitySnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("可以。我现在主要支持这些能力：");
        builder.AppendLine();
        AppendPluginGroup(builder, "天气查询", snapshot, PluginCategory.WeatherQuery);
        AppendPluginGroup(builder, "分析能力", snapshot, PluginCategory.Analysis);
        AppendPluginGroup(builder, "图表能力", snapshot, PluginCategory.Chart);
        AppendPluginGroup(builder, "报告与导出", snapshot, PluginCategory.Report, PluginCategory.Export);
        AppendPluginGroup(builder, "提醒与告警", snapshot, PluginCategory.Alert);
        AppendRegionalForecastSection(builder, snapshot);
        AppendDataSourceSection(builder, snapshot);
        AppendLimitationSection(builder, snapshot);
        return builder.ToString().Trim();
    }

    private static string BuildChartAnswer(SystemCapabilitySnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("当前直接支持的图表类型有：");
        builder.AppendLine($"- {string.Join("、", snapshot.Charts.Supported)}");
        builder.AppendLine();
        builder.AppendLine("当前不直接支持，但会明确提示并给出替代建议的图表类型有：");
        builder.AppendLine($"- {string.Join("、", snapshot.Charts.UnsupportedWithFallback)}");
        builder.AppendLine();
        builder.AppendLine("图表结果会同时进入 visualizations 语义层，必要时也会产出 PNG 等文件。");
        return builder.ToString().Trim();
    }

    private static string BuildDataSourceAnswer(SystemCapabilitySnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("当前已启用的数据源有：");
        builder.AppendLine();

        foreach (var source in snapshot.DataSources)
        {
            var label = string.IsNullOrWhiteSpace(source.PlanTier)
                ? source.Name
                : $"{source.Name} ({source.PlanTier})";
            builder.AppendLine($"- {label}");
            builder.AppendLine($"  - 支持时间类型：{string.Join("、", source.SupportedTimeTypes)}");
            if (source.SupportedRegionTypes.Count > 0)
            {
                builder.AppendLine($"  - 支持区域类型：{string.Join("、", source.SupportedRegionTypes)}");
            }
            if (source.SupportedElementsByTimeType.Count > 0)
            {
                foreach (var timeType in source.SupportedElementsByTimeType.OrderBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var preview = string.Join("、", timeType.Value.Take(8));
                    var suffix = timeType.Value.Count > 8 ? " 等" : string.Empty;
                    builder.AppendLine($"  - {timeType.Key} 代表性要素：{preview}{suffix}");
                }
            }
        }

        return builder.ToString().Trim();
    }

    private static string BuildReportsAndExportsAnswer(SystemCapabilitySnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("当前和报告、导出相关的能力有：");
        builder.AppendLine();
        foreach (var item in snapshot.DeliveryCapabilities)
        {
            builder.AppendLine($"- {item}");
        }

        builder.AppendLine();
        builder.AppendLine("调度与交付联动能力包括：");
        foreach (var item in snapshot.SchedulingCapabilities)
        {
            builder.AppendLine($"- {item}");
        }

        return builder.ToString().Trim();
    }

    private static string BuildWeatherElementsAnswer(SystemCapabilitySnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("当前系统可以查询的气象要素包括：");
        builder.AppendLine($"- 默认天气查询：{string.Join("、", DefaultWeatherElements)}");
        builder.AppendLine();

        AppendTimeTypeElementSection(builder, "Forecast", "预报", snapshot);
        AppendTimeTypeElementSection(builder, "Historical", "历史", snapshot);
        AppendTimeTypeElementSection(builder, "RealTime", "实时", snapshot);

        builder.AppendLine();
        builder.AppendLine("历史查询说明：");
        builder.AppendLine("- 历史主源当前以 Open-Meteo 为主，因此历史支持要素与预报/实时并不完全相同。");
        builder.AppendLine("- 历史范围较大时，系统会优先给摘要；如果你明确要求做图，会按日级或周级聚合后再作图。");

        builder.AppendLine("来源说明：");
        foreach (var source in snapshot.DataSources)
        {
            var label = string.IsNullOrWhiteSpace(source.PlanTier)
                ? source.Name
                : $"{source.Name} ({source.PlanTier})";
            builder.AppendLine($"- {label}：{string.Join("、", source.SupportedTimeTypes)}");
        }

        builder.AppendLine();
        builder.AppendLine("如果你需要，我还可以继续按具体要素帮你查询，比如湿度、风速、降水、气压、体感温度、能见度、紫外线、空气质量、花粉或蒸散量。");
        return builder.ToString().Trim();
    }

    private static void AppendRegionalForecastSection(StringBuilder builder, SystemCapabilitySnapshot snapshot)
    {
        if (!snapshot.RegionalForecast.Enabled)
        {
            return;
        }

        builder.AppendLine("区域预报：");
        builder.AppendLine($"- 支持区域类型：{string.Join("、", snapshot.RegionalForecast.SupportedRegionTypes)}");
        builder.AppendLine($"- 支持交付模式：{string.Join("、", snapshot.RegionalForecast.SupportedDeliveryModes)}");

        if (snapshot.RegionalForecast.SupportedElementsByTimeType.TryGetValue("Forecast", out var forecastElements)
            && forecastElements.Count > 0)
        {
            var preview = string.Join("、", forecastElements.Take(8));
            var suffix = forecastElements.Count > 8 ? " 等" : string.Empty;
            builder.AppendLine($"- 预报代表性要素：{preview}{suffix}");
        }

        if (snapshot.RegionalForecast.SupportedSources.Count > 0)
        {
            builder.AppendLine($"- 当前来源：{string.Join("、", snapshot.RegionalForecast.SupportedSources)}");
        }

        builder.AppendLine();
    }

    private static void AppendPluginGroup(StringBuilder builder, string title, SystemCapabilitySnapshot snapshot, params PluginCategory[] categories)
    {
        var plugins = snapshot.Plugins
            .Where(plugin => categories.Contains(plugin.Category))
            .ToList();

        var displayNames = plugins
            .Select(plugin => plugin.DisplayName)
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var capabilities = plugins
            .Where(plugin => categories.Contains(plugin.Category))
            .SelectMany(plugin => plugin.UserFacingCapabilities)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (displayNames.Count == 0 && capabilities.Count == 0)
        {
            return;
        }

        builder.AppendLine($"{title}：");
        foreach (var displayName in displayNames)
        {
            builder.AppendLine($"- {displayName}");
        }
        foreach (var capability in capabilities)
        {
            builder.AppendLine($"- {capability}");
        }
        builder.AppendLine();
    }

    private static void AppendDataSourceSection(StringBuilder builder, SystemCapabilitySnapshot snapshot)
    {
        builder.AppendLine("数据源：");
        foreach (var source in snapshot.DataSources)
        {
            var label = string.IsNullOrWhiteSpace(source.PlanTier)
                ? source.Name
                : $"{source.Name} ({source.PlanTier})";
            builder.AppendLine($"- {label}：{string.Join("、", source.SupportedTimeTypes)}");
        }
        builder.AppendLine();
    }

    private static void AppendTimeTypeElementSection(StringBuilder builder, string timeType, string displayName, SystemCapabilitySnapshot snapshot)
    {
        var elements = snapshot.WeatherElements.Elements
            .Where(element => element.PubliclyDeclared)
            .Where(element => element.SupportedSources.Any(source => source.SupportedTimeTypes.Contains(timeType, StringComparer.OrdinalIgnoreCase)))
            .Select(element => element.DisplayName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static item => item, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (elements.Count == 0)
        {
            return;
        }

        builder.AppendLine($"{displayName}支持要素：");
        builder.AppendLine($"- {string.Join("、", elements)}");
        builder.AppendLine();
    }

    private static void AppendLimitationSection(StringBuilder builder, SystemCapabilitySnapshot snapshot)
    {
        builder.AppendLine("当前限制：");
        foreach (var limitation in snapshot.GlobalLimitations)
        {
            builder.AppendLine($"- {limitation}");
        }
    }
}
