using System.Drawing;
using System.Globalization;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.Plugins;

namespace WeatherPlanner.Infrastructure.Services;

public interface IResultDeliveryService
{
    List<ChatArtifact> EnrichArtifacts(IEnumerable<ChatArtifact> artifacts);
    List<VisualizationResult> CollectVisualizations(IEnumerable<VisualizationResult> visualizations);
    DeliveryDecision BuildDeliveryDecision(PlanningResult? plan, ExecutionResult executionResult, IReadOnlyList<ChatArtifact> artifacts);
    List<VisualizationResult> BuildRecommendedVisualizations(
        PlanningResult? plan,
        ExecutionResult executionResult,
        DeliveryDecision deliveryDecision,
        IReadOnlyList<VisualizationResult>? existingVisualizations = null);
    ArtifactBundle? BuildArtifactBundle(IReadOnlyList<ChatArtifact> artifacts, string? bundleName = null);
    DeliverySummary BuildDeliverySummary(
        PlanningResult? plan,
        ExecutionResult executionResult,
        IReadOnlyList<ChatArtifact> artifacts,
        DeliveryDecision? deliveryDecision = null,
        ScheduledTask? scheduledTask = null);
    RegionalResultPayload? BuildRegionalResultPayload(ExecutionResult executionResult);
    ExecutionOutcome BuildExecutionOutcome(ExecutionResult executionResult, DeliverySummary deliverySummary, DeliveryDecision? deliveryDecision = null);
    ScheduledTaskSummary BuildScheduledTaskSummary(ScheduledTask task, ScheduledExecutionRecord? latestExecutionRecord = null);
    ScheduledExecutionSummary? BuildScheduledExecutionSummary(ScheduledExecutionRecord? record);
    ScheduledExecutionRecord BuildScheduledExecutionRecord(
        ScheduledTask task,
        ExecutionResult executionResult,
        IReadOnlyList<ChatArtifact> artifacts,
        DeliverySummary deliverySummary,
        DeliveryDecision? deliveryDecision,
        ArtifactBundle? artifactBundle,
        IReadOnlyList<VisualizationResult>? visualizations = null);
}

public class ResultDeliveryService : IResultDeliveryService
{
    private static readonly TimeZoneInfo ChinaTimeZone = ResolveChinaTimeZone();
    private readonly IWeatherCapabilityProvider _weatherCapabilityProvider;
    private readonly IWeatherSeriesProcessingService _weatherSeriesProcessingService;
    private readonly IWeatherUnitConversionService _weatherUnitConversionService;

    public ResultDeliveryService(
        IWeatherCapabilityProvider? weatherCapabilityProvider = null,
        IWeatherSeriesProcessingService? weatherSeriesProcessingService = null,
        IWeatherUnitConversionService? weatherUnitConversionService = null)
    {
        _weatherCapabilityProvider = weatherCapabilityProvider ?? new WeatherCapabilityProvider(new WeatherDataSourcesConfiguration());
        _weatherSeriesProcessingService = weatherSeriesProcessingService ?? new WeatherSeriesProcessingService();
        _weatherUnitConversionService = weatherUnitConversionService ?? new WeatherUnitConversionService();
    }

    public List<VisualizationResult> CollectVisualizations(IEnumerable<VisualizationResult> visualizations)
    {
        return visualizations
            .Where(static visualization => visualization.Spec != null)
            .Select(CloneVisualization)
            .Select((visualization, index) =>
            {
                visualization.Role = NormalizeVisualizationRole(visualization.Role, index);
                return visualization;
            })
            .ToList();
    }

    public DeliveryDecision BuildDeliveryDecision(PlanningResult? plan, ExecutionResult executionResult, IReadOnlyList<ChatArtifact> artifacts)
    {
        if (!executionResult.IsSuccess)
        {
            return new DeliveryDecision
            {
                ResultSize = "small",
                EffectiveGranularity = "hourly",
                AutoVisualizationIncluded = false,
                SuggestedNextActions = [],
                PointCount = 0,
                ReasonDetail = string.IsNullOrWhiteSpace(executionResult.Error)
                    ? null
                    : new DeliveryReasonDetail
                    {
                        Kind = "execution_error",
                        Text = executionResult.Error,
                        TextZh = executionResult.Error
                    },
                Reason = executionResult.Error
            };
        }

        var regionalResult = executionResult.StepResults
            .Where(static step => step.IsSuccess)
            .Select(static step => step.Data)
            .OfType<RegionalWeatherQueryResult>()
            .LastOrDefault();
        if (regionalResult != null)
        {
            return BuildRegionalDeliveryDecision(plan, regionalResult);
        }

        var weatherResult = executionResult.StepResults
            .Where(static step => step.IsSuccess)
            .Select(static step => step.Data)
            .OfType<WeatherQueryResult>()
            .LastOrDefault();

        var originalQuery = plan?.OriginalQuery ?? string.Empty;
        var normalizedQuery = originalQuery.ToLowerInvariant();
        var explicitChart = ContainsAny(normalizedQuery, "图", "图表", "趋势图", "画图", "plot", "chart");
        var explicitExport = ContainsAny(normalizedQuery, "导出", "csv", "json", "excel", "下载");
        var explicitSchedule = ContainsAny(normalizedQuery, "定时", "调度", "每周", "每天", "提醒");
        var pointCount = weatherResult?.HourlyData.Count > 0
            ? weatherResult.HourlyData.Count
            : weatherResult?.DailyData.Count ?? 0;

        var resultSize = pointCount switch
        {
            <= 0 => "small",
            <= 240 => "small",
            <= 720 => "medium",
            _ => "large"
        };

        var effectiveGranularity = weatherResult?.RequestedInterval ?? "hourly";
        var transformations = new List<string>();
        var autoVisualizationIncluded = false;
        var singlePointMetricCard = false;

        if (weatherResult != null)
        {
            singlePointMetricCard = IsSinglePointWeatherResult(weatherResult, pointCount);
            var requestedProcessing = weatherResult.RequestedTask?.Processing;
            if (TryResolveProcessingDirective(requestedProcessing, originalQuery, out var resolvedGranularity, out var transformation))
            {
                effectiveGranularity = resolvedGranularity;
                transformations.Add(transformation);
            }
            else if (weatherResult.TimeType == WeatherTimeType.Historical && weatherResult.HourlyData.Count >= 24 * 90 && !explicitExport)
            {
                effectiveGranularity = "daily";
                transformations.Add("resample_daily");
            }

            if (weatherResult.TimeType == WeatherTimeType.Historical &&
                (weatherResult.EndTime.Date - weatherResult.StartTime.Date).TotalDays > 365 &&
                !explicitExport)
            {
                autoVisualizationIncluded = false;
                effectiveGranularity = "weekly";
                transformations.Add("aggregate_weekly");
            }
            else if (explicitChart)
            {
                autoVisualizationIncluded = true;
                if (weatherResult.HourlyData.Count > 240)
                {
                    effectiveGranularity = "daily";
                    if (!transformations.Contains("resample_daily", StringComparer.OrdinalIgnoreCase))
                    {
                        transformations.Add("resample_daily");
                    }
                }
                else if ((weatherResult.DailyData.Count > 180 || weatherResult.HourlyData.Count > 180) &&
                    effectiveGranularity.Equals("daily", StringComparison.OrdinalIgnoreCase))
                {
                    effectiveGranularity = "weekly";
                    if (!transformations.Contains("resample_weekly", StringComparer.OrdinalIgnoreCase))
                    {
                        transformations.Add("resample_weekly");
                    }
                }
            }
            else if (pointCount <= 240 && pointCount > 0 && !IsNearConstantSeries(weatherResult))
            {
                autoVisualizationIncluded = true;
            }

        }

        if (explicitExport)
        {
            autoVisualizationIncluded = false;
        }

        var reasonDetail = BuildDeliveryReasonDetail(
            weatherResult,
            explicitChart,
            explicitExport,
            pointCount,
            effectiveGranularity,
            autoVisualizationIncluded,
            singlePointMetricCard,
            transformations);
        var reason = reasonDetail?.Text;

        var suggestedActions = BuildSuggestedNextActions(
            weatherResult,
            explicitChart,
            explicitExport,
            explicitSchedule,
            effectiveGranularity,
            pointCount,
            autoVisualizationIncluded);
        var suggestedActionDescriptors = BuildSuggestedActionDescriptors(
            weatherResult,
            effectiveGranularity,
            resultSize,
            suggestedActions,
            explicitChart,
            explicitExport,
            explicitSchedule);

        return new DeliveryDecision
        {
            ResultSize = resultSize,
            EffectiveGranularity = effectiveGranularity,
            AutoVisualizationIncluded = autoVisualizationIncluded,
            AppliedTransformations = transformations,
            TransformationDetails = BuildTransformationDetails(transformations),
            SuggestedNextActions = suggestedActions
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            SuggestedActionModes = BuildSuggestedActionModes(suggestedActionDescriptors),
            SuggestedActions = suggestedActionDescriptors,
            Presentation = BuildDeliveryPresentation(
                explicitExport,
                autoVisualizationIncluded,
                singlePointMetricCard,
                suggestedActions.Count > 0),
            PointCount = pointCount,
            ReasonDetail = reasonDetail,
            Reason = reason
        };
    }

    private static DeliveryDecision BuildRegionalDeliveryDecision(PlanningResult? plan, RegionalWeatherQueryResult regionalResult)
    {
        var task = regionalResult.RequestedTask;
        var mode = task?.DeliveryMode ?? "regional_summary";
        var geometryNote = BuildRegionalGeometryNote(regionalResult.Metadata);
        var autoVisualizationIncluded = ShouldAutoVisualizeRegionalResult(regionalResult, mode);
        var pointCount = regionalResult.GridSlices.Sum(static slice => slice.Cells.Count);
        if (pointCount == 0)
        {
            pointCount = regionalResult.TimeSeries.Count > 0
                ? regionalResult.TimeSeries.Count
                : regionalResult.SubregionRankings.Count;
        }

        var resultSize = pointCount switch
        {
            <= 100 => "small",
            <= 500 => "medium",
            _ => "large"
        };

        var hasFocusedMember = !string.IsNullOrWhiteSpace(GetRegionalMetadataString(regionalResult.Metadata, "regionalFocus:matchedMemberName"))
            || !string.IsNullOrWhiteSpace(GetRegionalMetadataString(regionalResult.Metadata, "regionalFocus:requestedName"));
        var suggestedActionDescriptors = BuildRegionalSuggestedActionDescriptors(mode, hasFocusedMember);
        var suggestedActions = suggestedActionDescriptors
            .Select(static action => action.Key)
            .ToList();

        var modeKind = mode switch
        {
            "regional_ranking" => "regional_ranking_first",
            "regional_timeseries" => "regional_timeseries_first",
            "regional_snapshot" => "regional_map_first",
            _ => "regional_summary_first"
        };

        var regionLabel = regionalResult.Region.Name
            ?? regionalResult.Region.RegionPackCode
            ?? regionalResult.Region.RegionType;
        var modeTitleZh = modeKind switch
        {
            "regional_ranking_first" => "优先展示行政区排行",
            "regional_timeseries_first" => "优先展示区域时间序列",
            "regional_map_first" => "优先展示区域网格快照",
            _ => "优先展示区域概况"
        };
        var modeTitle = modeKind switch
        {
            "regional_ranking_first" => "Administrative ranking first",
            "regional_timeseries_first" => "Regional time series first",
            "regional_map_first" => "Regional grid snapshot first",
            _ => "Regional overview first"
        };

        return new DeliveryDecision
        {
            ResultSize = resultSize,
            EffectiveGranularity = regionalResult.RequestedInterval,
            AutoVisualizationIncluded = autoVisualizationIncluded,
            SuggestedNextActions = suggestedActions,
            SuggestedActionModes = BuildSuggestedActionModes(suggestedActionDescriptors),
            SuggestedActions = suggestedActionDescriptors,
            Presentation = new DeliveryPresentation
            {
                ModeKind = modeKind,
                Title = $"Regional delivery for {regionLabel}",
                TitleZh = $"{regionLabel} 区域结果已进入结构化交付",
                ModeTitle = modeTitle,
                ModeTitleZh = modeTitleZh,
                ModeDescription = geometryNote is null
                    ? "This regional forecast result stays in the shared deliveryDecision pipeline."
                    : $"This regional forecast result stays in the shared deliveryDecision pipeline. {geometryNote}",
                ModeDescriptionZh = "区域预报结果继续走统一 deliveryDecision 主链，而不是独立写死输出。",
                NextStepDescription = suggestedActions.Count > 0
                    ? "Use a suggested follow-up to pivot between summary, ranking, timeseries, and snapshot views."
                    : "The current regional delivery mode is already the preferred mode.",
                NextStepDescriptionZh = suggestedActions.Count > 0
                    ? "可以继续在概况、排行、时间序列和快照之间切换。"
                    : "当前区域交付模式已经是默认优先展示方式。"
            },
            PointCount = pointCount,
            ReasonDetail = new DeliveryReasonDetail
            {
                Kind = "regional_result",
                Text = BuildRegionalReasonText(regionalResult.Summary, regionLabel, geometryNote),
                TextZh = regionalResult.Summary ?? $"{regionLabel} 的区域预报结果已生成。"
            },
            Reason = regionalResult.Summary
        };
    }

    private static List<DeliverySuggestedAction> BuildRegionalSuggestedActionDescriptors(string currentMode, bool hasFocusedMember)
    {
        var candidates = new List<RegionalSuggestedActionDefinition>
        {
            new RegionalSuggestedActionDefinition(
                "regional_summary",
                "regional_summary",
                "regional_summary_current_result",
                "Switch back to the overview summary for the current regional result.",
                "把当前区域结果切回概况视图。",
                30),
            new RegionalSuggestedActionDefinition(
                "regional_ranking",
                "regional_ranking",
                "regional_ranking_current_result",
                "Pivot the current regional result into an administrative ranking view.",
                "把当前区域结果切到行政区排行视图。",
                10),
            new RegionalSuggestedActionDefinition(
                "regional_timeseries",
                "regional_timeseries",
                "regional_timeseries_current_result",
                "Pivot the current regional result into a regional time series view.",
                "把当前区域结果切到区域时间序列视图。",
                20),
            new RegionalSuggestedActionDefinition(
                "regional_snapshot",
                "regional_snapshot",
                "regional_snapshot_current_result",
                "Pivot the current regional result into a single-time grid snapshot.",
                "把当前区域结果切到单时刻网格快照视图。",
                25)
        };

        if (hasFocusedMember)
        {
            candidates.Add(new RegionalSuggestedActionDefinition(
                "regional_clear_focus",
                "regional_clear_focus",
                "regional_clear_focus_current_result",
                "Clear the current regional focus and return to the whole-region view.",
                "清除当前聚焦并回到全区域视图。",
                35));
        }

        var normalizedCurrentMode = string.IsNullOrWhiteSpace(currentMode)
            ? "regional_summary"
            : currentMode.Trim();
        var primaryKey = normalizedCurrentMode.ToLowerInvariant() switch
        {
            "regional_summary" => "regional_ranking",
            "regional_ranking" => "regional_timeseries",
            "regional_timeseries" => "regional_snapshot",
            "regional_snapshot" => "regional_summary",
            _ => "regional_ranking"
        };

        return candidates
            .Where(candidate => !candidate.Key.Equals(normalizedCurrentMode, StringComparison.OrdinalIgnoreCase))
            .Select(candidate => new DeliverySuggestedAction
            {
                Key = candidate.Key,
                Mode = "draft",
                IsPrimary = candidate.Key.Equals(primaryKey, StringComparison.OrdinalIgnoreCase),
                Priority = candidate.Priority,
                Section = "refine",
                SectionTitle = "Refine this result",
                SectionTitleZh = "继续整理结果",
                LabelKind = candidate.LabelKind,
                PromptKind = candidate.PromptKind,
                HintText = candidate.HintText,
                HintTextZh = candidate.HintTextZh,
                ElementCategory = "generic"
            })
            .OrderBy(static action => action.Priority)
            .ToList();
    }

    private sealed record RegionalSuggestedActionDefinition(
        string Key,
        string LabelKind,
        string PromptKind,
        string HintText,
        string HintTextZh,
        int Priority);

    private sealed record RegionalSnapshotSubregionSummary(
        string Name,
        string? Code,
        string? Type,
        string? AssignmentMethod,
        int CellCount,
        double? AverageValue,
        double? MinimumValue,
        double? MaximumValue);

    private static List<DeliveryTransformation> BuildTransformationDetails(IReadOnlyCollection<string> transformations)
    {
        return transformations
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(BuildTransformationDetail)
            .ToList();
    }

    private static DeliveryTransformation BuildTransformationDetail(string transformation)
    {
        var parts = transformation.Split(':', 2);
        var key = parts[0];
        var value = parts.Length > 1 ? parts[1] : null;

        return key.ToLowerInvariant() switch
        {
            "fixed_time_slice" => new DeliveryTransformation
            {
                Key = transformation,
                Kind = "fixed_time_slice",
                Label = string.IsNullOrWhiteSpace(value) ? "Fixed time slice" : $"Fixed time slice: {value}",
                LabelZh = string.IsNullOrWhiteSpace(value) ? "固定时刻切片" : $"固定时刻切片：{value}",
                Description = "Keeps only the selected time of day from each date in the current result.",
                DescriptionZh = "只保留当前结果中每一天选定时刻的数据。",
                SliceTime = value
            },
            "resample_daily" => new DeliveryTransformation
            {
                Key = transformation,
                Kind = "resample_daily",
                Label = string.IsNullOrWhiteSpace(value) ? "Resampled daily" : $"Resampled daily ({value})",
                LabelZh = string.IsNullOrWhiteSpace(value) ? "按日重采样" : $"按日重采样：{value}",
                Description = "Compresses the current series into a daily view before delivery.",
                DescriptionZh = "在交付前先把当前序列压缩为日级视图。",
                Aggregation = value
            },
            "resample_weekly" => new DeliveryTransformation
            {
                Key = transformation,
                Kind = "resample_weekly",
                Label = string.IsNullOrWhiteSpace(value) ? "Resampled weekly" : $"Resampled weekly ({value})",
                LabelZh = string.IsNullOrWhiteSpace(value) ? "按周重采样" : $"按周重采样：{value}",
                Description = "Compresses the current series into a weekly view before delivery.",
                DescriptionZh = "在交付前先把当前序列压缩为周级视图。",
                Aggregation = value
            },
            "aggregate_daily" => new DeliveryTransformation
            {
                Key = transformation,
                Kind = "aggregate_daily",
                Label = string.IsNullOrWhiteSpace(value) ? "Aggregated daily" : $"Aggregated daily ({value})",
                LabelZh = string.IsNullOrWhiteSpace(value) ? "按日聚合" : $"按日聚合：{value}",
                Description = "Reorganizes the current result into a daily aggregation view.",
                DescriptionZh = "把当前结果重组为日级聚合视图。",
                Aggregation = value
            },
            "aggregate_weekly" => new DeliveryTransformation
            {
                Key = transformation,
                Kind = "aggregate_weekly",
                Label = string.IsNullOrWhiteSpace(value) ? "Aggregated weekly" : $"Aggregated weekly ({value})",
                LabelZh = string.IsNullOrWhiteSpace(value) ? "按周聚合" : $"按周聚合：{value}",
                Description = "Reorganizes the current result into a weekly aggregation view.",
                DescriptionZh = "把当前结果重组为周级聚合视图。",
                Aggregation = value
            },
            _ => new DeliveryTransformation
            {
                Key = transformation,
                Kind = key,
                Label = transformation,
                LabelZh = transformation
            }
        };
    }

    private static DeliveryPresentation BuildDeliveryPresentation(
        bool explicitExport,
        bool autoVisualizationIncluded,
        bool singlePointMetricCard,
        bool hasSuggestedActions)
    {
        var modeKind = explicitExport
            ? "file_first"
            : singlePointMetricCard
                ? "metric_card"
            : autoVisualizationIncluded
                ? "inline_chart"
                : "summary_first";

        return modeKind switch
        {
            "metric_card" => new DeliveryPresentation
            {
                ModeKind = modeKind,
                Title = "This result stays focused as a metric card",
                TitleZh = "当前结果更适合作为焦点指标卡展示",
                ModeTitle = "Metric card first",
                ModeTitleZh = "当前优先展示指标卡",
                ModeDescription = "This is a single-point result, so the default delivery keeps the value focused instead of expanding into a trend chart.",
                ModeDescriptionZh = "这是一条单时刻结果，所以默认交付会优先突出当前数值，而不是直接展开成趋势图。",
                NextStepDescription = hasSuggestedActions
                    ? "If you want to keep working with this result, use one of the suggested actions below."
                    : "The current response is already in its preferred delivery mode.",
                NextStepDescriptionZh = hasSuggestedActions
                    ? "如果你想继续处理这份结果，可以直接点下面的建议动作。"
                    : "当前结果已经是合适的默认交付方式。"
            },
            "file_first" => new DeliveryPresentation
            {
                ModeKind = modeKind,
                Title = "This result stays file-first by default",
                TitleZh = "当前结果默认以文件交付优先",
                ModeTitle = "File first",
                ModeTitleZh = "当前先交付文件",
                ModeDescription = "This response is already oriented toward export, so the default delivery keeps the file output in front instead of adding charts inline.",
                ModeDescriptionZh = "这份结果当前已经进入导出导向的交付方式，所以默认会优先保留文件输出，而不是继续在回复里附加图表。",
                NextStepDescription = hasSuggestedActions
                    ? "If you want to keep working with this result, use one of the suggested actions below."
                    : "The current response is already in its preferred delivery mode.",
                NextStepDescriptionZh = hasSuggestedActions
                    ? "如果你想继续处理这份结果，可以直接点下面的建议动作。"
                    : "当前结果已经是合适的默认交付方式。"
            },
            "inline_chart" => new DeliveryPresentation
            {
                ModeKind = modeKind,
                Title = "This result can include an inline chart",
                TitleZh = "当前结果可以直接附带图表",
                ModeTitle = "Inline chart included",
                ModeTitleZh = "当前允许直接附带图表",
                ModeDescription = "This result is small enough to stay readable with an inline chart in the conversation.",
                ModeDescriptionZh = "当前结果规模适中，系统允许直接把图表一起带在回复里。",
                NextStepDescription = hasSuggestedActions
                    ? "If you want to keep working with this result, use one of the suggested actions below."
                    : "The current response is already in its preferred delivery mode.",
                NextStepDescriptionZh = hasSuggestedActions
                    ? "如果你想继续处理这份结果，可以直接点下面的建议动作。"
                    : "当前结果已经是合适的默认交付方式。"
            },
            _ => new DeliveryPresentation
            {
                ModeKind = "summary_first",
                Title = "This result stays summary-first by default",
                TitleZh = "当前结果默认以摘要优先",
                ModeTitle = "Summary first",
                ModeTitleZh = "当前先展示摘要",
                ModeDescription = "This result is better handled as a summary first, then refined into charts, exports, or time slices when needed.",
                ModeDescriptionZh = "这份结果的数据范围或点数更适合先阅读摘要，再决定是否继续作图、导出或做切片处理。",
                NextStepDescription = hasSuggestedActions
                    ? "If you want to keep working with this result, use one of the suggested actions below."
                    : "The current response is already in its preferred delivery mode.",
                NextStepDescriptionZh = hasSuggestedActions
                    ? "如果你想继续处理这份结果，可以直接点下面的建议动作。"
                    : "当前结果已经是合适的默认交付方式。"
            }
        };
    }

    private static DeliveryReasonDetail? BuildDeliveryReasonDetail(
        WeatherQueryResult? weatherResult,
        bool explicitChart,
        bool explicitExport,
        int pointCount,
        string effectiveGranularity,
        bool autoVisualizationIncluded,
        bool singlePointMetricCard,
        IReadOnlyList<string> transformations)
    {
        if (explicitExport)
        {
            return CreateReasonDetail(
                "explicit_export",
                "Export was requested explicitly, so the default response stays file-first.",
                "当前已明确请求导出，所以默认交付方式保持文件优先。");
        }

        if (weatherResult == null)
        {
            return null;
        }

        if (singlePointMetricCard && autoVisualizationIncluded)
        {
            return CreateReasonDetail(
                "single_point_metric_card",
                "This is a single-point weather result, so the default delivery keeps it focused as a metric card.",
                "这是一条单时刻天气结果，所以默认交付会保持为焦点指标卡。");
        }

        var historicalRangeDays = Math.Max(0, (weatherResult.EndTime.Date - weatherResult.StartTime.Date).TotalDays + 1);
        var normalizedGranularity = effectiveGranularity.ToLowerInvariant();

        if (weatherResult.TimeType == WeatherTimeType.Historical && historicalRangeDays > 365)
        {
            return CreateReasonDetail(
                "historical_over_one_year",
                "Historical range exceeds one year, so the default response stays summary-first and aggregates to weekly granularity.",
                "历史范围超过一年，所以默认交付方式保持摘要优先，并收敛到周级粒度。");
        }

        if (weatherResult.TimeType == WeatherTimeType.Historical && historicalRangeDays >= 90)
        {
            return normalizedGranularity.Equals("daily", StringComparison.OrdinalIgnoreCase)
                ? CreateReasonDetail(
                    "historical_over_ninety_days_daily",
                    "Historical range exceeds 90 days, so the default response aggregates to daily granularity.",
                    "历史范围超过 90 天，所以默认交付方式会先收敛到日级粒度。")
                : CreateReasonDetail(
                    "historical_over_ninety_days_summary",
                    "Historical range exceeds 90 days, so the default response prefers an aggregated summary.",
                    "历史范围超过 90 天，所以默认交付方式更偏向聚合后的摘要视图。");
        }

        if (explicitChart && transformations.Count > 0)
        {
            return normalizedGranularity switch
            {
                "weekly" => CreateReasonDetail(
                    "chart_aggregated_weekly",
                    "Chart requested for a large dataset, so the visualization was aggregated to weekly granularity.",
                    "当前明确要求图表，但数据范围较大，所以可视化先收敛到周级粒度。"),
                "daily" => CreateReasonDetail(
                    "chart_resampled_daily",
                    "Chart requested for a large dataset, so the visualization was resampled to daily granularity.",
                    "当前明确要求图表，但数据范围较大，所以可视化先重采样到日级粒度。"),
                "fixed_time_slice" => CreateReasonDetail(
                    "chart_fixed_time_slice",
                    "Chart requested for a fixed-time slice, so the result keeps only the selected time of day.",
                    "当前图表基于固定时刻切片，所以结果只保留选定时刻的数据。"),
                _ => CreateReasonDetail(
                    "chart_inline",
                    "Chart requested explicitly, so the result keeps the chart inline.",
                    "当前已明确要求图表，所以结果会直接以内联图表方式交付。")
            };
        }

        if (!autoVisualizationIncluded && pointCount > 240)
        {
            return normalizedGranularity switch
            {
                "weekly" => CreateReasonDetail(
                    "large_dataset_weekly_view",
                    "The dataset is large, so the default response stays summary-first and keeps a weekly-level view.",
                    "当前数据量较大，所以默认交付方式保持摘要优先，并保留周级视图。"),
                "daily" => CreateReasonDetail(
                    "large_dataset_daily_view",
                    "The dataset is large, so the default response stays summary-first and keeps a daily-level view.",
                    "当前数据量较大，所以默认交付方式保持摘要优先，并保留日级视图。"),
                _ => CreateReasonDetail(
                    "large_dataset_summary",
                    "The dataset is large, so the default response stays summary-first.",
                    "当前数据量较大，所以默认交付方式保持摘要优先。")
            };
        }

        if (normalizedGranularity.Equals("fixed_time_slice", StringComparison.OrdinalIgnoreCase))
        {
            return CreateReasonDetail(
                "fixed_time_slice_applied",
                "The result was sliced to the requested time of day before delivery.",
                "结果在交付前已经按请求的固定时刻完成切片。");
        }

        return null;
    }

    private static DeliveryReasonDetail CreateReasonDetail(string kind, string text, string textZh)
    {
        return new DeliveryReasonDetail
        {
            Kind = kind,
            Text = text,
            TextZh = textZh
        };
    }

    private static List<string> BuildSuggestedNextActions(
        WeatherQueryResult? weatherResult,
        bool explicitChart,
        bool explicitExport,
        bool explicitSchedule,
        string effectiveGranularity,
        int pointCount,
        bool autoVisualizationIncluded)
    {
        var suggestedActions = new List<string>();
        var context = BuildSuggestedActionContext(weatherResult, effectiveGranularity, pointCount, autoVisualizationIncluded);

        AddBaseSuggestedActions(suggestedActions, context, explicitChart, explicitExport, explicitSchedule);

        if (ShouldSuggestSliceByTime(context))
        {
            suggestedActions.Add("slice_by_time");
        }

        if (ShouldSuggestDailyAggregation(context))
        {
            AddSuggestedAggregationAction(
                suggestedActions,
                action: "aggregate_daily",
                insertAtFront: context.IsPrecipitationSeries && context.RequestedAggregation == "sum");
        }

        if (ShouldSuggestWeeklyAggregation(context))
        {
            AddSuggestedAggregationAction(
                suggestedActions,
                action: "aggregate_weekly",
                insertAtFront: context.NormalizedGranularity == "daily");
        }

        return suggestedActions
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static SuggestedActionContext BuildSuggestedActionContext(
        WeatherQueryResult? weatherResult,
        string effectiveGranularity,
        int pointCount,
        bool autoVisualizationIncluded)
    {
        var normalizedGranularity = effectiveGranularity.ToLowerInvariant();
        var primaryElement = ResolvePrimaryElement(weatherResult);
        var currentProcessing = weatherResult?.RequestedTask?.Processing;

        return new SuggestedActionContext(
            WeatherResult: weatherResult,
            NormalizedGranularity: normalizedGranularity,
            TimeType: weatherResult?.TimeType ?? WeatherTimeType.Forecast,
            PointCount: pointCount,
            AutoVisualizationIncluded: autoVisualizationIncluded,
            IsPrecipitationSeries: IsPrecipitationElement(primaryElement),
            PrefersFixedTimeSlice: PrefersFixedTimeSlice(primaryElement),
            IsAlreadySliced:
                normalizedGranularity.Equals("fixed_time_slice", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(currentProcessing?.Mode, "fixed_time_slice", StringComparison.OrdinalIgnoreCase),
            IsAlreadyAggregated:
                string.Equals(currentProcessing?.Mode, "aggregate_daily", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(currentProcessing?.Mode, "aggregate_weekly", StringComparison.OrdinalIgnoreCase),
            RequestedAggregation: currentProcessing?.RequestedAggregation?.Trim().ToLowerInvariant(),
            HistoricalRangeDays: weatherResult == null
                ? 0
                : (int)Math.Max(0, (weatherResult.EndTime.Date - weatherResult.StartTime.Date).TotalDays + 1));
    }

    private static bool IsSinglePointWeatherResult(WeatherQueryResult weatherResult, int pointCount)
    {
        if (pointCount != 1)
        {
            return false;
        }

        if (weatherResult.HourlyData.Count == 1 || weatherResult.DailyData.Count == 1)
        {
            return true;
        }

        return string.Equals(weatherResult.RequestedTask?.TimeRange.Mode, "single_time_point", StringComparison.OrdinalIgnoreCase)
            || string.Equals(weatherResult.RequestedInterval, "fixed_time_slice", StringComparison.OrdinalIgnoreCase);
    }

    private static void AddBaseSuggestedActions(
        List<string> suggestedActions,
        SuggestedActionContext context,
        bool explicitChart,
        bool explicitExport,
        bool explicitSchedule)
    {
        if (!explicitChart && context.PointCount > 0 && !context.AutoVisualizationIncluded)
        {
            suggestedActions.Add("chart");
        }

        if (!explicitExport)
        {
            suggestedActions.Add("export");
        }

        if (!explicitSchedule)
        {
            suggestedActions.Add("schedule");
        }
    }

    private static bool ShouldSuggestSliceByTime(SuggestedActionContext context)
    {
        return context.TimeType == WeatherTimeType.Historical &&
               context.PrefersFixedTimeSlice &&
               !context.IsAlreadySliced &&
               !context.IsAlreadyAggregated &&
               context.NormalizedGranularity == "hourly" &&
               context.PointCount >= 24;
    }

    private static bool ShouldSuggestDailyAggregation(SuggestedActionContext context)
    {
        return context.NormalizedGranularity == "hourly" &&
               context.PointCount > 24 * 7 &&
               !context.IsAlreadyAggregated;
    }

    private static bool ShouldSuggestWeeklyAggregation(SuggestedActionContext context)
    {
        return (context.NormalizedGranularity == "hourly" && context.PointCount > 24 * 30) ||
               (context.NormalizedGranularity == "daily" &&
                (context.WeatherResult?.DailyData.Count >= 30 || context.HistoricalRangeDays >= 30));
    }

    private static void AddSuggestedAggregationAction(
        List<string> suggestedActions,
        string action,
        bool insertAtFront)
    {
        if (insertAtFront)
        {
            suggestedActions.Insert(0, action);
            return;
        }

        suggestedActions.Add(action);
    }

    private static Dictionary<string, string> BuildSuggestedActionModes(
        IReadOnlyCollection<DeliverySuggestedAction> suggestedActions)
    {
        return suggestedActions
            .GroupBy(static action => action.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                static group => group.Key,
                static group => group.First().Mode ?? "draft",
                StringComparer.OrdinalIgnoreCase);
    }

    private static List<DeliverySuggestedAction> BuildSuggestedActionDescriptors(
        WeatherQueryResult? weatherResult,
        string effectiveGranularity,
        string resultSize,
        IReadOnlyCollection<string> suggestedActions,
        bool explicitChart,
        bool explicitExport,
        bool explicitSchedule)
    {
        var actionList = suggestedActions
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var primaryAction = ResolvePrimarySuggestedActionKey(weatherResult, effectiveGranularity, resultSize, actionList);
        var elementCategory = ResolveElementCategory(weatherResult);
        var preferredSliceTime = ResolvePreferredSliceTime(elementCategory);
        var recommendedSliceTimes = ResolveRecommendedSliceTimes(elementCategory, preferredSliceTime);
        var aggregationSemantic = ResolveAggregationSemantic(elementCategory);
        var exportGranularity = ResolveExportGranularity(effectiveGranularity);

        return actionList
            .Select(action => CreateSuggestedActionDescriptor(
                action,
                primaryAction,
                weatherResult,
                effectiveGranularity,
                resultSize,
                explicitChart,
                explicitExport,
                explicitSchedule,
                elementCategory,
                preferredSliceTime,
                recommendedSliceTimes,
                aggregationSemantic,
                exportGranularity))
            .OrderBy(static action => action.Priority)
            .ThenBy(static action => action.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static DeliverySuggestedAction CreateSuggestedActionDescriptor(
        string action,
        string? primaryAction,
        WeatherQueryResult? weatherResult,
        string effectiveGranularity,
        string resultSize,
        bool explicitChart,
        bool explicitExport,
        bool explicitSchedule,
        string elementCategory,
        string? preferredSliceTime,
        IReadOnlyList<string> recommendedSliceTimes,
        string aggregationSemantic,
        string? exportGranularity)
    {
        var isPrimary = string.Equals(action, primaryAction, StringComparison.OrdinalIgnoreCase);
        var mode = ResolveSuggestedActionMode(
            action,
            weatherResult,
            effectiveGranularity,
            explicitChart,
            explicitExport,
            explicitSchedule);
        var section = ResolveActionSection(action);

        return new DeliverySuggestedAction
        {
            Key = action,
            Mode = mode,
            IsPrimary = isPrimary,
            Priority = ResolveActionPriority(action, isPrimary),
            Section = section,
            SectionTitle = ResolveActionSectionTitle(section, zh: false),
            SectionTitleZh = ResolveActionSectionTitle(section, zh: true),
            LabelKind = ResolveLabelKind(action, elementCategory),
            PromptKind = ResolvePromptKind(action, elementCategory, exportGranularity),
            HintText = BuildSuggestedActionHint(action, effectiveGranularity, resultSize, elementCategory, zh: false),
            HintTextZh = BuildSuggestedActionHint(action, effectiveGranularity, resultSize, elementCategory, zh: true),
            ElementCategory = elementCategory,
            PreferredSliceTime = action.Equals("slice_by_time", StringComparison.OrdinalIgnoreCase) ? preferredSliceTime : null,
            RecommendedSliceTimes = action.Equals("slice_by_time", StringComparison.OrdinalIgnoreCase)
                ? recommendedSliceTimes.ToList()
                : [],
            SupportsCustomTimeOverride = action.Equals("slice_by_time", StringComparison.OrdinalIgnoreCase),
            CustomTimeOverrideHint = action.Equals("slice_by_time", StringComparison.OrdinalIgnoreCase)
                ? "You can keep the recommended time or override it with another daily slice."
                : null,
            CustomTimeOverrideHintZh = action.Equals("slice_by_time", StringComparison.OrdinalIgnoreCase)
                ? "你可以直接用推荐时刻，也可以改成别的每日固定时刻。"
                : null,
            AggregationSemantic = action.StartsWith("aggregate_", StringComparison.OrdinalIgnoreCase) ? aggregationSemantic : null,
            ExportGranularity = action.Equals("export", StringComparison.OrdinalIgnoreCase) ? exportGranularity : null
        };
    }

    private static string ResolveSuggestedActionMode(
        string action,
        WeatherQueryResult? weatherResult,
        string effectiveGranularity,
        bool explicitChart,
        bool explicitExport,
        bool explicitSchedule)
    {
        var normalizedAction = action.ToLowerInvariant();
        var normalizedGranularity = effectiveGranularity.ToLowerInvariant();
        var timeType = weatherResult?.TimeType ?? WeatherTimeType.Forecast;

        return normalizedAction switch
        {
            "slice_by_time" => "run",
            "aggregate_daily" => "run",
            "aggregate_weekly" => "run",
            "export" when !explicitExport &&
                          timeType == WeatherTimeType.Historical &&
                          (normalizedGranularity == "daily" ||
                           normalizedGranularity == "weekly" ||
                           normalizedGranularity == "fixed_time_slice") => "run",
            "chart" when explicitChart => "run",
            "schedule" when explicitSchedule => "run",
            _ => "draft"
        };
    }

    private static string ResolveActionSection(string action)
    {
        return action.ToLowerInvariant() switch
        {
            "aggregate_daily" or "aggregate_weekly" or "slice_by_time" or "chart" => "refine",
            "export" => "deliver",
            "schedule" => "automate",
            _ => "refine"
        };
    }

    private static string ResolveActionSectionTitle(string section, bool zh)
    {
        return section.ToLowerInvariant() switch
        {
            "deliver" => zh ? "交付与导出" : "Deliver or export",
            "automate" => zh ? "沉淀为自动化" : "Automate this workflow",
            _ => zh ? "继续整理结果" : "Refine this result"
        };
    }

    private static int ResolveActionPriority(string action, bool isPrimary)
    {
        if (isPrimary)
        {
            return 0;
        }

        return action.ToLowerInvariant() switch
        {
            "aggregate_daily" => 10,
            "slice_by_time" => 20,
            "aggregate_weekly" => 30,
            "chart" => 40,
            "export" => 50,
            "schedule" => 60,
            _ => 100
        };
    }

    private static string ResolvePrimaryElement(WeatherQueryResult? weatherResult)
    {
        return weatherResult?.RequestedElements.FirstOrDefault(static element => !string.IsNullOrWhiteSpace(element))
            ?? weatherResult?.ReturnedElements.FirstOrDefault(static element => !string.IsNullOrWhiteSpace(element))
            ?? string.Empty;
    }

    private static string ResolveElementCategory(WeatherQueryResult? weatherResult)
    {
        var element = ResolvePrimaryElement(weatherResult);
        if (IsPrecipitationElement(element))
        {
            return "precipitation";
        }

        if (string.Equals(element, "visibility", StringComparison.OrdinalIgnoreCase))
        {
            return "visibility";
        }

        if (string.Equals(element, "wind_speed", StringComparison.OrdinalIgnoreCase))
        {
            return "wind_speed";
        }

        if (string.Equals(element, "cloud_cover", StringComparison.OrdinalIgnoreCase))
        {
            return "cloud_cover";
        }

        if (string.Equals(element, "uv_index", StringComparison.OrdinalIgnoreCase))
        {
            return "uv_index";
        }

        if (string.Equals(element, "humidity", StringComparison.OrdinalIgnoreCase))
        {
            return "humidity";
        }

        if (string.Equals(element, "pressure", StringComparison.OrdinalIgnoreCase))
        {
            return "pressure";
        }

        if (string.Equals(element, "temperature", StringComparison.OrdinalIgnoreCase))
        {
            return "temperature";
        }

        return "generic";
    }

    private static string? ResolvePreferredSliceTime(string elementCategory)
    {
        return elementCategory switch
        {
            "uv_index" => "12:00",
            "visibility" or "cloud_cover" or "humidity" => "14:00",
            _ => null
        };
    }

    private static IReadOnlyList<string> ResolveRecommendedSliceTimes(string elementCategory, string? preferredSliceTime)
    {
        string[] recommended = elementCategory switch
        {
            "uv_index" => ["12:00", "10:00", "14:00"],
            "visibility" => ["09:00", "14:00", "18:00"],
            "cloud_cover" => ["09:00", "14:00", "18:00"],
            "humidity" => ["06:00", "14:00", "20:00"],
            _ => preferredSliceTime is null ? [] : [preferredSliceTime]
        };

        return recommended
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => preferredSliceTime is not null && value.Equals(preferredSliceTime, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(static value => value, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string ResolveAggregationSemantic(string elementCategory)
    {
        return elementCategory == "precipitation" ? "sum" : "mean";
    }

    private static string? ResolveExportGranularity(string effectiveGranularity)
    {
        return effectiveGranularity.ToLowerInvariant() switch
        {
            "daily" => "daily",
            "weekly" => "weekly",
            "fixed_time_slice" => "fixed_time_slice",
            _ => null
        };
    }

    private static string ResolveLabelKind(string action, string elementCategory)
    {
        var normalizedAction = action.ToLowerInvariant();
        return normalizedAction switch
        {
            "chart" => "chart",
            "export" => "export",
            "schedule" => "schedule",
            "slice_by_time" when elementCategory == "uv_index" => "slice_by_time_uv",
            "slice_by_time" => "slice_by_time_fixed",
            "aggregate_daily" when elementCategory == "precipitation" => "aggregate_daily_totals",
            "aggregate_daily" => "aggregate_daily_mean",
            "aggregate_weekly" when elementCategory == "precipitation" => "aggregate_weekly_totals",
            "aggregate_weekly" => "aggregate_weekly_mean",
            _ => normalizedAction
        };
    }

    private static string ResolvePromptKind(string action, string elementCategory, string? exportGranularity)
    {
        var normalizedAction = action.ToLowerInvariant();
        return normalizedAction switch
        {
            "chart" => "chart_current_result",
            "schedule" => "schedule_current_result",
            "export" when exportGranularity == "daily" => "export_daily_view",
            "export" when exportGranularity == "weekly" => "export_weekly_view",
            "export" when exportGranularity == "fixed_time_slice" => "export_fixed_time_slice",
            "export" => "export_current_result",
            "slice_by_time" when elementCategory == "uv_index" => "slice_by_time_uv",
            "slice_by_time" => "slice_by_time_fixed",
            "aggregate_daily" when elementCategory == "precipitation" => "aggregate_daily_totals",
            "aggregate_daily" => "aggregate_daily_mean",
            "aggregate_weekly" when elementCategory == "precipitation" => "aggregate_weekly_totals",
            "aggregate_weekly" => "aggregate_weekly_mean",
            _ => normalizedAction
        };
    }

    private static string BuildSuggestedActionHint(
        string action,
        string effectiveGranularity,
        string resultSize,
        string elementCategory,
        bool zh)
    {
        var normalized = action.ToLowerInvariant();
        var granularity = effectiveGranularity.ToLowerInvariant();
        var normalizedResultSize = resultSize.ToLowerInvariant();

        if (normalized == "aggregate_weekly")
        {
            if (elementCategory == "precipitation")
            {
                return zh
                    ? "这类降水结果更适合先按周累计整理，再判断是否继续画图或导出。"
                    : "This precipitation result is best consolidated into weekly totals before charting or exporting further.";
            }

            return zh
                ? "当前结果已经压到日级，但范围仍然偏长，先按周整理会更容易读出整体变化。"
                : "This result is already daily but still spans a long range, so grouping it weekly is the clearest next refinement.";
        }

        if (normalized == "aggregate_daily")
        {
            if (elementCategory == "precipitation")
            {
                return zh
                    ? "当前还是小时级降水长序列，先按日累计整理，会比直接看原始点列清楚得多。"
                    : "This is still an hourly precipitation series, so daily totals are the clearest next step before charting or exporting.";
            }

            return zh
                ? "当前还是小时级长序列，先按日整理，后面的图表和摘要都会更清楚。"
                : "This result is still a long hourly series, so daily aggregation is the best next step before charting or summarizing further.";
        }

        if (normalized == "slice_by_time")
        {
            if (elementCategory is "visibility" or "cloud_cover" or "uv_index" or "humidity")
            {
                return zh
                    ? "这类连续型要素更适合固定到每天同一时刻比较，先切到同一时段会更容易看出逐日变化。"
                    : "This kind of continuous metric is easier to compare at the same time each day, so a fixed-time slice is the clearest next view.";
            }

            return zh
                ? "当前粒度足够细，但范围较长；固定到每天同一时刻，可以更快比较每天的变化。"
                : "The current result is detailed enough already, so slicing the same time each day is the fastest way to compare day-to-day changes.";
        }

        if (normalized == "chart")
        {
            return zh
                ? "当前数据规模已经适合继续可视化，这一步最适合把结果转成图表继续看。"
                : "The current size and granularity are ready for visualization, so turning this result into a chart is the most useful next step.";
        }

        if (normalized == "export")
        {
            return zh
                ? "当前结果更适合带出到文件里继续处理或归档，所以系统先建议导出。"
                : "This result is better suited for external analysis or archiving next, so exporting is the most practical follow-up.";
        }

        if (normalized == "schedule")
        {
            return zh
                ? "这类结果已经形成稳定查询模式，下一步最适合沉淀成可重复执行的任务。"
                : "This pattern already looks repeatable, so turning it into a scheduled task is the most durable next step.";
        }

        return zh
            ? normalizedResultSize is "large" || granularity is "daily" or "weekly"
                ? "系统根据当前结果规模和粒度，优先推荐先做这一层收敛或整理。"
                : "系统根据当前结果规模和粒度，优先推荐先做这一步。"
            : normalizedResultSize is "large" || granularity is "daily" or "weekly"
                ? "Based on the current size and granularity, this is the best next consolidation step."
                : "Based on the current result size and granularity, this is the best next refinement step.";
    }

    private static string? ResolvePrimarySuggestedActionKey(
        WeatherQueryResult? weatherResult,
        string effectiveGranularity,
        string resultSize,
        IReadOnlyCollection<string> suggestedActions)
    {
        var actions = suggestedActions
            .Select(static action => action.ToLowerInvariant())
            .ToList();
        var granularity = effectiveGranularity.ToLowerInvariant();
        var normalizedResultSize = resultSize.ToLowerInvariant();
        var elementCategory = ResolveElementCategory(weatherResult);

        if (actions.Contains("aggregate_weekly") && elementCategory == "precipitation" && granularity == "daily")
        {
            return "aggregate_weekly";
        }

        if (actions.Contains("aggregate_daily") && elementCategory == "precipitation" && granularity == "hourly")
        {
            return "aggregate_daily";
        }

        if (actions.Contains("slice_by_time") &&
            granularity == "hourly" &&
            elementCategory is "visibility" or "cloud_cover" or "uv_index" or "humidity" &&
            normalizedResultSize is "medium" or "large")
        {
            return "slice_by_time";
        }

        if (actions.Contains("aggregate_weekly") && (granularity == "daily" || normalizedResultSize == "large"))
        {
            return "aggregate_weekly";
        }

        if (actions.Contains("aggregate_daily") && granularity == "hourly")
        {
            return "aggregate_daily";
        }

        if (actions.Contains("slice_by_time") && granularity == "hourly")
        {
            return "slice_by_time";
        }

        if (actions.Contains("chart"))
        {
            return "chart";
        }

        return suggestedActions.FirstOrDefault();
    }

    private static bool IsPrecipitationElement(string? element)
    {
        return string.Equals(element, "precipitation", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(element, "evapotranspiration", StringComparison.OrdinalIgnoreCase);
    }

    private static bool PrefersFixedTimeSlice(string? element)
    {
        return string.Equals(element, "visibility", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(element, "cloud_cover", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(element, "uv_index", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(element, "humidity", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record SuggestedActionContext(
        WeatherQueryResult? WeatherResult,
        string NormalizedGranularity,
        WeatherTimeType TimeType,
        int PointCount,
        bool AutoVisualizationIncluded,
        bool IsPrecipitationSeries,
        bool PrefersFixedTimeSlice,
        bool IsAlreadySliced,
        bool IsAlreadyAggregated,
        string? RequestedAggregation,
        int HistoricalRangeDays);

    public List<VisualizationResult> BuildRecommendedVisualizations(
        PlanningResult? plan,
        ExecutionResult executionResult,
        DeliveryDecision deliveryDecision,
        IReadOnlyList<VisualizationResult>? existingVisualizations = null)
    {
        var existing = existingVisualizations ?? [];
        if (existing.Any(static visualization => string.Equals(visualization.Role, "primary", StringComparison.OrdinalIgnoreCase)))
        {
            return [];
        }

        var recommended = new List<VisualizationResult>();
        var existingKeys = new HashSet<string>(
            existing.Select(static visualization => BuildVisualizationKey(visualization.Type, visualization.Title)),
            StringComparer.OrdinalIgnoreCase);

        if (!executionResult.IsSuccess)
        {
            return recommended;
        }

        if (!deliveryDecision.AutoVisualizationIncluded)
        {
            return recommended;
        }

        var latestComparison = executionResult.StepResults
            .Where(static step => step.IsSuccess)
            .Select(static step => step.Data)
            .OfType<WeatherComparisonResult>()
            .LastOrDefault();

        if (latestComparison != null)
        {
            TryAddVisualization(recommended, existingKeys, BuildRecommendedComparisonVisualization(latestComparison));
            return recommended;
        }

        var latestWeatherResult = executionResult.StepResults
            .Where(static step => step.IsSuccess)
            .Select(static step => step.Data)
            .OfType<WeatherQueryResult>()
            .LastOrDefault();

        if (latestWeatherResult != null)
        {
            var processedWeatherResult = GetProcessedWeatherResult(latestWeatherResult, plan?.OriginalQuery, deliveryDecision);
            TryAddVisualization(recommended, existingKeys, BuildRecommendedWeatherVisualization(processedWeatherResult));
            return recommended;
        }

        var latestRegionalResult = executionResult.StepResults
            .Where(static step => step.IsSuccess)
            .Select(static step => step.Data)
            .OfType<RegionalWeatherQueryResult>()
            .LastOrDefault();

        if (latestRegionalResult != null)
        {
            TryAddVisualization(recommended, existingKeys, BuildRecommendedRegionalVisualization(latestRegionalResult));
        }

        return recommended;
    }

    public List<ChatArtifact> EnrichArtifacts(IEnumerable<ChatArtifact> artifacts)
    {
        var materialized = artifacts.Select(CloneArtifact).ToList();
        if (materialized.Count == 0)
        {
            return materialized;
        }

        var primary = SelectPrimaryArtifact(materialized);
        foreach (var artifact in materialized)
        {
            artifact.Role = ReferenceEquals(artifact, primary) ? "primary" : "secondary";

            if (!File.Exists(artifact.FilePath))
            {
                continue;
            }

            var fileInfo = new FileInfo(artifact.FilePath);
            artifact.SizeBytes ??= fileInfo.Length;
            artifact.CreatedAt ??= fileInfo.CreationTimeUtc;
            artifact.MediaType ??= InferMediaType(artifact.FilePath, artifact.Type);
            artifact.Description ??= InferDescription(artifact);
            artifact.Preview ??= BuildPreview(artifact);
            artifact.PreviewUrl ??= BuildPreviewUrl(artifact);
        }

        return materialized;
    }

    public ArtifactBundle? BuildArtifactBundle(IReadOnlyList<ChatArtifact> artifacts, string? bundleName = null)
    {
        if (artifacts.Count == 0)
        {
            return null;
        }

        var primary = artifacts.FirstOrDefault(static artifact => string.Equals(artifact.Role, "primary", StringComparison.OrdinalIgnoreCase))
            ?? artifacts[0];

        return new ArtifactBundle
        {
            BundleName = bundleName ?? $"Execution Bundle - {DateTime.UtcNow:yyyyMMddHHmmss}",
            PrimaryArtifact = primary,
            SecondaryArtifacts = artifacts.Where(artifact => !ReferenceEquals(artifact, primary)).ToList(),
            Summary = $"Generated {artifacts.Count} artifact(s). Primary artifact: {primary.Label}."
        };
    }

    public RegionalResultPayload? BuildRegionalResultPayload(ExecutionResult executionResult)
    {
        var regionalResult = executionResult.StepResults
            .Where(static step => step.IsSuccess)
            .Select(static step => step.Data)
            .OfType<RegionalWeatherQueryResult>()
            .LastOrDefault();
        if (regionalResult == null)
        {
            return null;
        }

        var regionLabel = regionalResult.Region.Name
            ?? regionalResult.Region.RegionPackCode
            ?? regionalResult.Region.RegionType;
        var latestSnapshot = BuildRegionalSnapshotPreview(regionalResult);
        var payloadMetadata = new Dictionary<string, object?>(regionalResult.Metadata, StringComparer.OrdinalIgnoreCase);
        var memberDisplayNamesZhByCode = BuildRegionalMemberDisplayNamesZhByCode(regionalResult.Region);
        if (memberDisplayNamesZhByCode.Count > 0)
        {
            payloadMetadata["regionalDisplay:memberNamesZhByCode"] = memberDisplayNamesZhByCode;
        }

        var regionLabelZh = ResolveRegionalRegionLabelZh(regionalResult.Region);
        if (!string.IsNullOrWhiteSpace(regionLabelZh))
        {
            payloadMetadata["regionalDisplay:regionLabelZh"] = regionLabelZh;
        }

        if (regionalResult.SubregionRankings.Count > 0)
        {
            payloadMetadata["regionalPreview:rankingSortBy"] = "rank";
            payloadMetadata["regionalPreview:rankingSortDirection"] = "asc";
            payloadMetadata["regionalPreview:rankingAvailableSorts"] = new[] { "rank", "value" };
            payloadMetadata["regionalPreview:rankingVisibleCount"] = Math.Min(5, regionalResult.SubregionRankings.Count);
            payloadMetadata["regionalPreview:rankingTotalCount"] = regionalResult.SubregionRankings.Count;
        }
        if (latestSnapshot?.Subregions.Count > 0)
        {
            payloadMetadata["regionalPreview:snapshotSortBy"] = "coverageRatio";
            payloadMetadata["regionalPreview:snapshotSortDirection"] = "desc";
            payloadMetadata["regionalPreview:snapshotAvailableSorts"] = new[] { "coverageRatio", "averageValue" };
            payloadMetadata["regionalPreview:snapshotVisibleCount"] = latestSnapshot.Subregions.Count;
            payloadMetadata["regionalPreview:snapshotTotalCount"] = CountRegionalSnapshotSubregions(regionalResult);
        }

        return new RegionalResultPayload
        {
            Mode = regionalResult.RequestedTask?.DeliveryMode ?? "regional_summary",
            RegionLabel = regionLabel,
            SourceName = regionalResult.SourceName,
            Summary = regionalResult.Summary,
            TimeRange = new DeliveryTimeRange
            {
                StartTime = regionalResult.StartTime,
                EndTime = regionalResult.EndTime,
                TimeZone = regionalResult.TimeZone
            },
            RequestedElements = regionalResult.RequestedElements.ToList(),
            ReturnedElements = regionalResult.ReturnedElements.ToList(),
            Aggregations = regionalResult.Aggregations
                .Take(6)
                .Select(CloneRegionalAggregationValue)
                .ToList(),
            Rankings = regionalResult.SubregionRankings
                .OrderBy(static item => item.Rank)
                .Take(5)
                .Select(CloneRegionalSubregionRankingItem)
                .ToList(),
            TimeSeriesPreview = SampleRegionalSeriesPreview(regionalResult.TimeSeries, 6),
            SnapshotPreview = latestSnapshot,
            Metadata = payloadMetadata
        };
    }

    public DeliverySummary BuildDeliverySummary(
        PlanningResult? plan,
        ExecutionResult executionResult,
        IReadOnlyList<ChatArtifact> artifacts,
        DeliveryDecision? deliveryDecision = null,
        ScheduledTask? scheduledTask = null)
    {
        if (scheduledTask != null)
        {
            return new DeliverySummary
            {
                Type = "schedule_created",
                Title = scheduledTask.Name,
                Summary = $"已创建周期任务“{scheduledTask.Name}”。",
                Highlights =
                [
                    DescribeSchedule(scheduledTask.CronExpression),
                    $"复用流程：{scheduledTask.WorkflowQuery}"
                ],
                Locations = [],
                SourceNames = []
            };
        }

        var weatherResults = executionResult.StepResults
            .Select(static step => step.Data)
            .OfType<WeatherQueryResult>()
            .ToList();
        var regionalResults = executionResult.StepResults
            .Select(static step => step.Data)
            .OfType<RegionalWeatherQueryResult>()
            .ToList();
        var comparisonResult = executionResult.StepResults
            .Select(static step => step.Data)
            .OfType<WeatherComparisonResult>()
            .LastOrDefault();
        var reportResult = executionResult.StepResults
            .Select(static step => step.Data)
            .OfType<WeatherReportResult>()
            .LastOrDefault();

        if (comparisonResult != null)
        {
            return BuildAnalysisDeliverySummary(comparisonResult, reportResult, artifacts);
        }

        if (weatherResults.Count > 0)
        {
            return BuildWeatherDeliverySummary(plan, weatherResults, artifacts, deliveryDecision);
        }

        if (regionalResults.Count > 0)
        {
            return BuildRegionalDeliverySummary(plan, regionalResults, artifacts, deliveryDecision);
        }

        return new DeliverySummary
        {
            Type = executionResult.IsSuccess ? "workflow_completed" : "workflow_failed",
            Title = plan?.OriginalQuery ?? "Workflow execution",
            Summary = executionResult.IsSuccess ? "工作流已完成。" : $"工作流执行失败：{executionResult.Error}",
            Highlights = BuildFailureOrArtifactHighlights(executionResult, artifacts),
            SourceNames = []
        };
    }

    private static DeliverySummary BuildRegionalDeliverySummary(
        PlanningResult? plan,
        IReadOnlyList<RegionalWeatherQueryResult> regionalResults,
        IReadOnlyList<ChatArtifact> artifacts,
        DeliveryDecision? deliveryDecision)
    {
        var first = regionalResults[0];
        var regionLabel = first.Region.Name
            ?? first.Region.RegionPackCode
            ?? first.Region.RegionType;
        var geometryNote = BuildRegionalGeometryNote(first.Metadata);
        var focusNote = BuildRegionalFocusNote(first.Metadata);
        var highlights = new List<string>
        {
            first.Summary ?? $"{regionLabel} 区域预报结果已生成。",
            $"返回了 {first.GridSlices.Count} 个网格切片、{first.TimeSeries.Count} 个时间序列点。"
        };

        if (deliveryDecision is not null)
        {
            highlights.Add($"交付模式：{deliveryDecision.Presentation?.ModeTitleZh ?? deliveryDecision.Presentation?.ModeKind ?? "regional_summary"}");
            highlights.Add($"结果规模：{deliveryDecision.ResultSize}（{deliveryDecision.PointCount} 点）");
        }

        if (!string.IsNullOrWhiteSpace(geometryNote))
        {
            highlights.Add(geometryNote);
        }

        if (!string.IsNullOrWhiteSpace(focusNote))
        {
            highlights.Add(focusNote);
        }

        if (artifacts.Count > 0)
        {
            highlights.Add($"主产物：{artifacts.FirstOrDefault(static artifact => artifact.Role == "primary")?.Label ?? "无"}");
        }

        return new DeliverySummary
        {
            Type = "regional_forecast",
            Title = plan?.OriginalQuery ?? $"{regionLabel} 区域预报",
            Summary = first.Summary ?? $"{regionLabel} 区域预报结果已进入统一交付链路。",
            Highlights = highlights,
            TimeRange = new DeliveryTimeRange
            {
                StartTime = first.StartTime,
                EndTime = first.EndTime,
                TimeZone = first.TimeZone
            },
            Locations = [regionLabel],
            SourceNames = [first.SourceName]
        };
    }

    private static string BuildRegionalReasonText(string? summary, string regionLabel, string? geometryNote)
    {
        var baseText = summary ?? $"Regional forecast result for {regionLabel}.";
        return string.IsNullOrWhiteSpace(geometryNote)
            ? baseText
            : $"{baseText} {geometryNote}";
    }

    private static string? BuildRegionalGeometryNote(IReadOnlyDictionary<string, object?> metadata)
    {
        if (metadata.Count == 0)
        {
            return null;
        }

        var source = GetRegionalMetadataString(metadata, "regionGeometry:source");
        var strategy = GetRegionalMetadataString(metadata, "regionGeometryStrategy");
        var fallback = GetRegionalMetadataString(metadata, "regionGeometry:fallback");
        var administrativeCode = GetRegionalMetadataString(metadata, "regionGeometry:administrativeCode");
        var regionLevel = GetRegionalMetadataString(metadata, "regionGeometry:regionLevel");
        var isApproximate = GetRegionalMetadataBoolean(metadata, "regionGeometryApproximate");

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(source) || !string.IsNullOrWhiteSpace(strategy))
        {
            parts.Add($"Region geometry resolved via {source ?? "unknown"} using {strategy ?? "unspecified"}.");
        }

        if (isApproximate == true)
        {
            parts.Add("Current region coverage is an approximate analysis window.");
        }

        if (!string.IsNullOrWhiteSpace(fallback))
        {
            parts.Add($"Fallback path: {fallback}.");
        }

        if (!string.IsNullOrWhiteSpace(administrativeCode))
        {
            parts.Add(string.IsNullOrWhiteSpace(regionLevel)
                ? $"Administrative catalog match: {administrativeCode}."
                : $"Administrative catalog match: {administrativeCode} ({regionLevel}).");
        }

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    private static string? BuildRegionalFocusNote(IReadOnlyDictionary<string, object?> metadata)
    {
        if (metadata.Count == 0)
        {
            return null;
        }

        var requestedName = GetRegionalMetadataString(metadata, "regionalFocus:requestedName");
        var matchedName = GetRegionalMetadataString(metadata, "regionalFocus:matchedMemberName");
        var applied = GetRegionalMetadataBoolean(metadata, "regionalFocus:applied");
        var matchedCellCount = GetRegionalMetadataInt(metadata, "regionalFocus:matchedCellCount");
        var rank = GetRegionalMetadataInt(metadata, "regionalFocus:rank");
        var rankingContextRetained = GetRegionalMetadataBoolean(metadata, "regionalFocus:rankingContextRetained");
        var focusLabel = matchedName ?? requestedName;

        if (string.IsNullOrWhiteSpace(focusLabel))
        {
            return null;
        }

        if (applied == false)
        {
            return $"Focused member requested: {focusLabel}, but no matched subregion cells were resolved.";
        }

        var parts = new List<string>
        {
            $"Focused member: {focusLabel}."
        };

        if (matchedCellCount.HasValue)
        {
            parts.Add($"Matched cells: {matchedCellCount.Value}.");
        }

        if (rank.HasValue)
        {
            parts.Add($"Regional rank: #{rank.Value}.");
        }

        if (rankingContextRetained == true)
        {
            parts.Add("Administrative ranking context is retained.");
        }

        return string.Join(' ', parts);
    }

    private static RegionalFocusVisualizationMeta? BuildRegionalFocusVisualizationMeta(IReadOnlyDictionary<string, object?> metadata)
    {
        if (metadata.Count == 0)
        {
            return null;
        }

        var requestedName = GetRegionalMetadataString(metadata, "regionalFocus:requestedName");
        var matchedName = GetRegionalMetadataString(metadata, "regionalFocus:matchedMemberName");
        var applied = GetRegionalMetadataBoolean(metadata, "regionalFocus:applied");
        var matchedCellCount = GetRegionalMetadataInt(metadata, "regionalFocus:matchedCellCount");
        var rank = GetRegionalMetadataInt(metadata, "regionalFocus:rank");
        var rankingContextRetained = GetRegionalMetadataBoolean(metadata, "regionalFocus:rankingContextRetained");

        if (string.IsNullOrWhiteSpace(requestedName)
            && string.IsNullOrWhiteSpace(matchedName)
            && applied is null
            && matchedCellCount is null
            && rank is null
            && rankingContextRetained is null)
        {
            return null;
        }

        return new RegionalFocusVisualizationMeta
        {
            RequestedMemberName = requestedName,
            MatchedMemberName = matchedName,
            Applied = applied ?? false,
            MatchedCellCount = matchedCellCount,
            Rank = rank,
            RankingContextRetained = rankingContextRetained ?? false
        };
    }

    private static string? GetRegionalMetadataString(IReadOnlyDictionary<string, object?> metadata, string key)
    {
        if (!metadata.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            string text when !string.IsNullOrWhiteSpace(text) => text,
            _ => value.ToString()
        };
    }

    private static List<RegionalSeriesPoint> SampleRegionalSeriesPreview(IReadOnlyList<RegionalSeriesPoint> points, int maxCount)
    {
        if (points.Count <= maxCount)
        {
            return points.Select(CloneRegionalSeriesPoint).ToList();
        }

        var sampled = new List<RegionalSeriesPoint>(maxCount);
        for (var index = 0; index < maxCount; index++)
        {
            var sourceIndex = (int)Math.Round(index * (points.Count - 1d) / (maxCount - 1d), MidpointRounding.AwayFromZero);
            sampled.Add(CloneRegionalSeriesPoint(points[sourceIndex]));
        }

        return sampled;
    }

    private static RegionalSnapshotPreview? BuildRegionalSnapshotPreview(RegionalWeatherQueryResult regionalResult)
    {
        var slice = ResolvePreferredRegionalSnapshotSlice(regionalResult);
        if (slice == null)
        {
            return null;
        }

        var values = slice.Cells
            .Select(static cell => cell.Value)
            .Where(static value => value.HasValue)
            .Select(static value => value!.Value)
            .ToList();

        return new RegionalSnapshotPreview
        {
            ValidTime = slice.ValidTime,
            Element = slice.Element,
            Unit = slice.Unit,
            CellCount = slice.Cells.Count,
            MinimumValue = values.Count > 0 ? values.Min() : null,
            MaximumValue = values.Count > 0 ? values.Max() : null,
            AverageValue = values.Count > 0 ? values.Average() : null,
            BoundingBox = slice.BoundingBox == null
                ? null
                : new RegionalBoundingBox
                {
                    MinLatitude = slice.BoundingBox.MinLatitude,
                    MaxLatitude = slice.BoundingBox.MaxLatitude,
                    MinLongitude = slice.BoundingBox.MinLongitude,
                    MaxLongitude = slice.BoundingBox.MaxLongitude
                },
            Subregions = BuildRegionalSnapshotSubregionPreview(slice, 5)
        };
    }

    private static int CountRegionalSnapshotSubregions(RegionalWeatherQueryResult regionalResult)
    {
        var slice = ResolvePreferredRegionalSnapshotSlice(regionalResult);
        return slice == null ? 0 : GroupRegionalSnapshotSubregions(slice).Count;
    }

    private static RegionalGridSlice? ResolvePreferredRegionalSnapshotSlice(RegionalWeatherQueryResult regionalResult)
    {
        var orderedSlices = regionalResult.GridSlices
            .OrderBy(static item => item.ValidTime)
            .ToList();
        if (orderedSlices.Count == 0)
        {
            return null;
        }

        foreach (var element in EnumeratePreferredRegionalElements(regionalResult))
        {
            var matchedSlice = orderedSlices.LastOrDefault(slice =>
                string.Equals(slice.Element, element, StringComparison.OrdinalIgnoreCase));
            if (matchedSlice != null)
            {
                return matchedSlice;
            }
        }

        return orderedSlices[^1];
    }

    private static IEnumerable<string> EnumeratePreferredRegionalElements(RegionalWeatherQueryResult regionalResult)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var element in regionalResult.RequestedTask?.Elements ?? [])
        {
            if (!string.IsNullOrWhiteSpace(element) && seen.Add(element))
            {
                yield return element;
            }
        }

        foreach (var element in regionalResult.RequestedElements)
        {
            if (!string.IsNullOrWhiteSpace(element) && seen.Add(element))
            {
                yield return element;
            }
        }

        foreach (var element in regionalResult.ReturnedElements)
        {
            if (!string.IsNullOrWhiteSpace(element) && seen.Add(element))
            {
                yield return element;
            }
        }
    }

    private static List<RegionalSnapshotSubregionPreview> BuildRegionalSnapshotSubregionPreview(
        RegionalGridSlice slice,
        int visibleLimit)
    {
        return GroupRegionalSnapshotSubregions(slice)
            .Take(visibleLimit)
            .Select(item => new RegionalSnapshotSubregionPreview
            {
                Name = item.Name,
                Code = item.Code,
                Type = item.Type,
                AssignmentMethod = item.AssignmentMethod,
                CellCount = item.CellCount,
                CoverageRatio = slice.Cells.Count == 0 ? null : (double)item.CellCount / slice.Cells.Count,
                AverageValue = item.AverageValue,
                MinimumValue = item.MinimumValue,
                MaximumValue = item.MaximumValue
            })
            .ToList();
    }

    private static List<RegionalSnapshotSubregionSummary> GroupRegionalSnapshotSubregions(RegionalGridSlice slice)
    {
        return slice.Cells
            .Where(static cell => !string.IsNullOrWhiteSpace(cell.SubregionName) && cell.Value.HasValue)
            .GroupBy(cell => new
            {
                Name = cell.SubregionName!,
                Code = cell.SubregionCode,
                Type = cell.Metadata.TryGetValue("subregionMemberType", out var memberType) ? memberType?.ToString() : null
            })
            .Select(group =>
            {
                var groupValues = group
                    .Where(static cell => cell.Value.HasValue)
                    .Select(static cell => cell.Value!.Value)
                    .ToList();
                var methods = group
                    .Select(cell => cell.Metadata.TryGetValue("regionGeometryAssignmentMethod", out var method) ? method?.ToString() : null)
                    .Where(static method => !string.IsNullOrWhiteSpace(method))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return new RegionalSnapshotSubregionSummary(
                    group.Key.Name,
                    group.Key.Code,
                    group.Key.Type,
                    methods.Count switch
                    {
                        0 => null,
                        1 => methods[0],
                        _ => "mixed"
                    },
                    group.Count(),
                    groupValues.Count > 0 ? groupValues.Average() : (double?)null,
                    groupValues.Count > 0 ? groupValues.Min() : (double?)null,
                    groupValues.Count > 0 ? groupValues.Max() : (double?)null);
            })
            .OrderByDescending(static item => item.CellCount)
            .ThenByDescending(static item => item.AverageValue ?? double.MinValue)
            .ToList();
    }

    private static RegionalSeriesPoint CloneRegionalSeriesPoint(RegionalSeriesPoint point)
    {
        return new RegionalSeriesPoint
        {
            Time = point.Time,
            Values = new Dictionary<string, double?>(point.Values, StringComparer.OrdinalIgnoreCase)
        };
    }

    private static RegionalAggregationValue CloneRegionalAggregationValue(RegionalAggregationValue value)
    {
        return new RegionalAggregationValue
        {
            Element = value.Element,
            Statistic = value.Statistic,
            Value = value.Value,
            Unit = value.Unit
        };
    }

    private static RegionalSubregionRankingItem CloneRegionalSubregionRankingItem(RegionalSubregionRankingItem item)
    {
        return new RegionalSubregionRankingItem
        {
            Name = item.Name,
            Code = item.Code,
            Element = item.Element,
            Statistic = item.Statistic,
            Value = item.Value,
            Rank = item.Rank
        };
    }

    private static Dictionary<string, string> BuildRegionalMemberDisplayNamesZhByCode(RegionSelector region)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var member in region.Members)
        {
            if (!string.IsNullOrWhiteSpace(member.Code) && !string.IsNullOrWhiteSpace(member.Name))
            {
                result[member.Code!] = member.Name;
            }
        }

        var administrativeRecord = AdministrativeRegionCatalog.GetByCode(region.AdminCode)
            ?? AdministrativeRegionCatalog.GetByCode(region.Name);
        if (administrativeRecord != null)
        {
            foreach (var member in administrativeRecord.Members)
            {
                if (!string.IsNullOrWhiteSpace(member.Code) && !string.IsNullOrWhiteSpace(member.Name))
                {
                    result[member.Code!] = member.Name;
                }
            }
        }

        var regionPackRecord = RegionPackCatalog.GetByCode(region.RegionPackCode)
            ?? RegionPackCatalog.GetByCode(region.Name);
        if (regionPackRecord != null)
        {
            foreach (var member in regionPackRecord.Members)
            {
                if (!string.IsNullOrWhiteSpace(member.Code) && !string.IsNullOrWhiteSpace(member.Name))
                {
                    result[member.Code!] = member.Name;
                }
            }
        }

        return result;
    }

    private static string? ResolveRegionalRegionLabelZh(RegionSelector region)
    {
        return AdministrativeRegionCatalog.GetByCode(region.AdminCode)?.DisplayName
            ?? AdministrativeRegionCatalog.GetByCode(region.Name)?.DisplayName
            ?? RegionPackCatalog.GetByCode(region.RegionPackCode)?.DisplayName
            ?? RegionPackCatalog.GetByCode(region.Name)?.DisplayName;
    }

    private static bool? GetRegionalMetadataBoolean(IReadOnlyDictionary<string, object?> metadata, string key)
    {
        if (!metadata.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            bool booleanValue => booleanValue,
            string text when bool.TryParse(text, out var parsed) => parsed,
            _ => null
        };
    }

    private static int? GetRegionalMetadataInt(IReadOnlyDictionary<string, object?> metadata, string key)
    {
        if (!metadata.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            int intValue => intValue,
            long longValue when longValue is >= int.MinValue and <= int.MaxValue => (int)longValue,
            double doubleValue when Math.Abs(doubleValue % 1) < double.Epsilon && doubleValue is >= int.MinValue and <= int.MaxValue => (int)doubleValue,
            string text when int.TryParse(text, out var parsed) => parsed,
            _ => null
        };
    }

    public ExecutionOutcome BuildExecutionOutcome(ExecutionResult executionResult, DeliverySummary deliverySummary, DeliveryDecision? deliveryDecision = null)
    {
        var successfulStepCount = executionResult.StepResults.Count(static step => step.IsSuccess);
        return new ExecutionOutcome
        {
            ExecutionId = executionResult.ExecutionId,
            Status = executionResult.IsSuccess ? "completed" : "failed",
            StepCount = executionResult.StepResults.Count,
            SuccessfulStepCount = successfulStepCount,
            FailedStepCount = executionResult.StepResults.Count - successfulStepCount,
            CompletedAt = executionResult.CompletedAt,
            DeliverySummary = deliverySummary,
            DeliveryDecision = deliveryDecision
        };
    }

    public ScheduledTaskSummary BuildScheduledTaskSummary(ScheduledTask task, ScheduledExecutionRecord? latestExecutionRecord = null)
    {
        return new ScheduledTaskSummary
        {
            TaskId = task.Id,
            Name = task.Name,
            ScheduleDescription = DescribeSchedule(task.CronExpression),
            WorkflowTitle = BuildWorkflowTitle(task.WorkflowQuery),
            WorkflowQuery = task.WorkflowQuery,
            NextRunLocalTime = task.NextRun.HasValue
                ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(task.NextRun.Value, DateTimeKind.Utc), ChinaTimeZone)
                : null,
            IsActive = task.IsActive,
            LatestExecution = BuildScheduledExecutionSummary(latestExecutionRecord)
        };
    }

    public ScheduledExecutionSummary? BuildScheduledExecutionSummary(ScheduledExecutionRecord? record)
    {
        if (record == null)
        {
            return null;
        }

        var failedStepDescription = ExtractFailedStepDescription(record);
        var suggestedAction = BuildSuggestedAction(record, failedStepDescription);

        return new ScheduledExecutionSummary
        {
            ExecutionId = record.ExecutionId,
            Status = record.Status,
            CompletedAt = record.CompletedAt,
            DeliveryType = record.DeliverySummary?.Type,
            DeliveryTitle = record.DeliverySummary?.Title,
            Summary = record.DeliverySummary?.Summary,
            PrimaryArtifactLabel = record.ArtifactBundle?.PrimaryArtifact?.Label,
            PrimaryArtifactPath = record.ArtifactBundle?.PrimaryArtifact?.FilePath,
            FailedStepDescription = failedStepDescription,
            SuggestedAction = suggestedAction,
            Error = record.Error
        };
    }

    public ScheduledExecutionRecord BuildScheduledExecutionRecord(
        ScheduledTask task,
        ExecutionResult executionResult,
        IReadOnlyList<ChatArtifact> artifacts,
        DeliverySummary deliverySummary,
        DeliveryDecision? deliveryDecision,
        ArtifactBundle? artifactBundle,
        IReadOnlyList<VisualizationResult>? visualizations = null)
    {
        return new ScheduledExecutionRecord
        {
            ExecutionId = executionResult.ExecutionId,
            TaskId = task.Id,
            Status = executionResult.IsSuccess ? "completed" : "failed",
            StartedAt = executionResult.StartedAt,
            CompletedAt = executionResult.CompletedAt,
            DeliverySummary = deliverySummary,
            DeliveryDecision = deliveryDecision,
            ArtifactBundle = artifactBundle,
            Visualizations = visualizations?.Select(CloneVisualization).ToList() ?? [],
            Error = executionResult.Error
        };
    }

    private DeliverySummary BuildWeatherDeliverySummary(
        PlanningResult? plan,
        IReadOnlyList<WeatherQueryResult> weatherResults,
        IReadOnlyList<ChatArtifact> artifacts,
        DeliveryDecision? deliveryDecision)
    {
        var first = deliveryDecision == null
            ? weatherResults[0]
            : GetProcessedWeatherResult(weatherResults[0], plan?.OriginalQuery, deliveryDecision);
        var allLocations = weatherResults.Select(static result => result.City).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var highlights = new List<string>();
        var focusedSummary = BuildFocusedWeatherSummary(first);

        if (weatherResults.Count == 1)
        {
            highlights.Add(focusedSummary ?? first.Summary ?? $"{first.City} 返回了 {first.ReturnedPointCount} 个 {first.RequestedInterval} 数据点");
        }
        else
        {
            highlights.Add($"共返回了 {weatherResults.Count} 个地点的天气结果");
            highlights.Add($"主产物：{artifacts.FirstOrDefault(static artifact => artifact.Role == "primary")?.Label ?? "无文件产物"}");
        }

        if (deliveryDecision != null)
        {
            highlights.Add($"数据规模：{deliveryDecision.ResultSize}（{deliveryDecision.PointCount} 点）");

            if (deliveryDecision.AppliedTransformations.Count > 0)
            {
                var transformationLabels = deliveryDecision.TransformationDetails.Count > 0
                    ? deliveryDecision.TransformationDetails.Select(static detail => detail.LabelZh)
                    : deliveryDecision.AppliedTransformations;
                highlights.Add($"已应用处理：{string.Join("、", transformationLabels)}");
            }

            if (!deliveryDecision.AutoVisualizationIncluded)
            {
                highlights.Add("默认未附带图表，可继续追问作图、导出或按固定时刻抽取。");
            }
        }

        return new DeliverySummary
        {
            Type = "weather_query",
            Title = weatherResults.Count == 1 && TryGetFocusedElement(first, out var focusedElementTitle)
                ? $"{first.City}{focusedElementTitle}结果"
                : weatherResults.Count == 1 ? $"{first.City}天气结果" : "多地点天气结果",
            Summary = weatherResults.Count == 1
                ? (focusedSummary ?? first.Summary ?? $"{first.City}天气查询已完成。")
                : $"已完成 {weatherResults.Count} 个地点的天气查询。",
            Highlights = highlights,
            TimeRange = new DeliveryTimeRange
            {
                StartTime = first.ReturnedRange.StartTime ?? first.StartTime,
                EndTime = first.ReturnedRange.EndTime ?? first.EndTime,
                TimeZone = first.TimeZone
            },
            Locations = allLocations,
            SourceNames = weatherResults.Select(static result => result.SourceName).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    private static DeliverySummary BuildAnalysisDeliverySummary(WeatherComparisonResult comparisonResult, WeatherReportResult? reportResult, IReadOnlyList<ChatArtifact> artifacts)
    {
        var highlights = new List<string>
        {
            comparisonResult.Summary
        };

        if (reportResult != null)
        {
            highlights.Add($"报告类型：{reportResult.ReportType}");
        }

        var primaryArtifact = artifacts.FirstOrDefault(static artifact => artifact.Role == "primary");
        if (primaryArtifact != null)
        {
            highlights.Add($"主产物：{primaryArtifact.Label}");
        }

        return new DeliverySummary
        {
            Type = "analysis",
            Title = $"{comparisonResult.AnalysisType} 分析结果",
            Summary = reportResult?.Summary ?? comparisonResult.Summary,
            Highlights = highlights,
            TimeRange = new DeliveryTimeRange
            {
                StartTime = comparisonResult.TimeRange.StartTime,
                EndTime = comparisonResult.TimeRange.EndTime,
                TimeZone = "Asia/Shanghai"
            },
            Locations = comparisonResult.ComparedCities,
            AnalysisType = comparisonResult.AnalysisType,
            SourceNames = comparisonResult.Series.Select(static series => series.SourceName).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    private static List<string> BuildFailureOrArtifactHighlights(ExecutionResult executionResult, IReadOnlyList<ChatArtifact> artifacts)
    {
        var highlights = new List<string>();

        if (!executionResult.IsSuccess)
        {
            var failedStep = executionResult.StepResults.FirstOrDefault(static step => !step.IsSuccess);
            if (failedStep != null)
            {
                highlights.Add($"失败步骤：{failedStep.Description}");
            }

            if (!string.IsNullOrWhiteSpace(executionResult.Error))
            {
                highlights.Add($"错误信息：{executionResult.Error}");
            }
        }

        if (artifacts.Count > 0)
        {
            highlights.Add($"生成了 {artifacts.Count} 个产物");
        }

        return highlights;
    }

    private static ChatArtifact CloneArtifact(ChatArtifact artifact)
    {
        return new ChatArtifact
        {
            Type = artifact.Type,
            FilePath = artifact.FilePath,
            Label = artifact.Label,
            SourceStepId = artifact.SourceStepId,
            Role = artifact.Role,
            Description = artifact.Description,
            MediaType = artifact.MediaType,
            SizeBytes = artifact.SizeBytes,
            CreatedAt = artifact.CreatedAt,
            Preview = artifact.Preview,
            PreviewUrl = artifact.PreviewUrl
        };
    }

    private static VisualizationResult CloneVisualization(VisualizationResult visualization)
    {
        return new VisualizationResult
        {
            Type = visualization.Type,
            Title = visualization.Title,
            Description = visualization.Description,
            Role = visualization.Role,
            Spec = new VisualizationSpec
            {
                Type = visualization.Spec.Type,
                Title = visualization.Spec.Title,
                Description = visualization.Spec.Description,
                Dataset = new VisualizationDataset
                {
                    Fields = [.. visualization.Spec.Dataset.Fields],
                    Rows = visualization.Spec.Dataset.Rows
                        .Select(static row => new Dictionary<string, object?>(row, StringComparer.OrdinalIgnoreCase))
                        .ToList()
                },
                Encoding = new VisualizationEncoding
                {
                    X = visualization.Spec.Encoding.X,
                    Y = visualization.Spec.Encoding.Y,
                    Series = visualization.Spec.Encoding.Series
                },
                Options = new VisualizationOptions
                {
                    Legend = visualization.Spec.Options.Legend,
                    Tooltip = visualization.Spec.Options.Tooltip,
                    HoverHighlight = visualization.Spec.Options.HoverHighlight
                },
                Meta = new VisualizationMeta
                {
                    Unit = visualization.Spec.Meta.Unit,
                    TimeRange = visualization.Spec.Meta.TimeRange == null
                        ? null
                        : new DeliveryTimeRange
                        {
                            StartTime = visualization.Spec.Meta.TimeRange.StartTime,
                            EndTime = visualization.Spec.Meta.TimeRange.EndTime,
                            TimeZone = visualization.Spec.Meta.TimeRange.TimeZone
                        }
                }
            }
        };
    }

    private static void TryAddVisualization(
        ICollection<VisualizationResult> target,
        ISet<string> existingKeys,
        VisualizationResult? visualization)
    {
        if (visualization?.Spec == null)
        {
            return;
        }

        var key = BuildVisualizationKey(visualization.Type, visualization.Title);
        if (!existingKeys.Add(key))
        {
            return;
        }

        target.Add(visualization);
    }

    private static string BuildVisualizationKey(string? type, string? title) =>
        $"{type ?? string.Empty}|{title ?? string.Empty}";

    private VisualizationResult? BuildRecommendedComparisonVisualization(WeatherComparisonResult comparison)
    {
        if (comparison.Series.Count == 0)
        {
            return null;
        }

        var rows = comparison.Series
            .SelectMany(series => series.Points
                .Where(static point => point.HasValue && point.Value.HasValue)
                .Select(point => new Dictionary<string, object?>
                {
                    ["time"] = point.Time,
                    ["city"] = series.City,
                    [comparison.Element] = point.Value,
                    ["source"] = series.SourceName
                }))
            .OrderBy(static row => row["time"])
            .ToList();

        if (rows.Count == 0)
        {
            return null;
        }

        var title = comparison.ComparedCities.Count <= 1
            ? $"{comparison.ComparedCities.FirstOrDefault() ?? "Weather"} {comparison.Element} trend"
            : $"{string.Join(" vs ", comparison.ComparedCities)} {comparison.Element} trend";

        return new VisualizationResult
        {
            Type = "line_chart",
            Title = title,
            Description = comparison.Summary,
            Role = "secondary",
            Spec = new VisualizationSpec
            {
                Type = "line_chart",
                Title = title,
                Description = comparison.Summary,
                Dataset = new VisualizationDataset
                {
                    Fields = ["time", "city", comparison.Element, "source"],
                    Rows = rows
                },
                Encoding = new VisualizationEncoding
                {
                    X = "time",
                    Y = comparison.Element,
                    Series = "city"
                },
                Options = new VisualizationOptions
                {
                    Legend = true,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = ResolveVisualizationUnit(comparison.Element),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = comparison.TimeRange.StartTime,
                        EndTime = comparison.TimeRange.EndTime,
                        TimeZone = "Asia/Shanghai"
                    }
                }
            }
        };
    }

    private VisualizationResult? BuildRecommendedWeatherVisualization(WeatherQueryResult weatherResult)
    {
        if (weatherResult.HourlyData.Count == 0)
        {
            return null;
        }

        var metric = ResolveRecommendedWeatherMetric(weatherResult);
        var capability = _weatherCapabilityProvider.GetElementCapability(metric);
        if (capability == null || !capability.SupportsRecommendedVisualization)
        {
            return null;
        }

        var rows = weatherResult.HourlyData
            .Select(hour => new
            {
                hour.Time,
                Value = GetHourlyMetricValue(hour, metric)
            })
            .Where(static item => item.Value.HasValue)
            .Select(hour => new Dictionary<string, object?>
            {
                ["time"] = hour.Time,
                ["city"] = weatherResult.City,
                [metric] = hour.Value,
                ["source"] = weatherResult.SourceName
            })
            .ToList();

        if (rows.Count == 0)
        {
            return null;
        }

        if (rows.Count == 1 && capability.PreferSummaryCardWhenSinglePoint)
        {
            return BuildSinglePointWeatherVisualization(weatherResult, metric, rows[0], capability);
        }

        var title = $"{weatherResult.City} {metric} trend";
        return new VisualizationResult
        {
            Type = "line_chart",
            Title = title,
            Description = weatherResult.Summary ?? $"{weatherResult.City} hourly {metric} trend",
            Role = "secondary",
            Spec = new VisualizationSpec
            {
                Type = "line_chart",
                Title = title,
                Description = weatherResult.Summary ?? $"{weatherResult.City} hourly {metric} trend",
                Dataset = new VisualizationDataset
                {
                    Fields = ["time", "city", metric, "source"],
                    Rows = rows
                },
                Encoding = new VisualizationEncoding
                {
                    X = "time",
                    Y = metric,
                    Series = "city"
                },
                Options = new VisualizationOptions
                {
                    Legend = true,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = ResolveVisualizationUnit(metric),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = weatherResult.StartTime,
                        EndTime = weatherResult.EndTime,
                        TimeZone = weatherResult.TimeZone
                    }
                }
            }
        };
    }

    private VisualizationResult? BuildRecommendedRegionalVisualization(RegionalWeatherQueryResult regionalResult)
    {
        var mode = regionalResult.RequestedTask?.DeliveryMode ?? "regional_summary";
        return mode switch
        {
            "regional_timeseries" => BuildRegionalTimeSeriesVisualization(regionalResult),
            "regional_ranking" => BuildRegionalRankingVisualization(regionalResult),
            "regional_snapshot" => BuildRegionalSnapshotVisualization(regionalResult),
            _ => null
        };
    }

    private VisualizationResult? BuildRegionalTimeSeriesVisualization(RegionalWeatherQueryResult regionalResult)
    {
        if (regionalResult.TimeSeries.Count == 0)
        {
            return null;
        }

        var metric = ResolveRecommendedRegionalMetric(regionalResult);
        if (string.IsNullOrWhiteSpace(metric))
        {
            return null;
        }

        var regionLabel = ResolveRegionalRegionLabel(regionalResult);
        var rows = regionalResult.TimeSeries
            .Select(point => new
            {
                point.Time,
                Value = point.Values.TryGetValue(metric, out var value) ? value : null
            })
            .Where(static item => item.Value.HasValue)
            .Select(item => new Dictionary<string, object?>
            {
                ["time"] = item.Time,
                ["region"] = regionLabel,
                [metric] = item.Value,
                ["source"] = regionalResult.SourceName
            })
            .ToList();

        if (rows.Count == 0)
        {
            return null;
        }

        var title = $"{regionLabel} {metric} regional trend";
        var description = regionalResult.Summary ?? $"{regionLabel} regional {metric} time series";
        return new VisualizationResult
        {
            Type = "line_chart",
            Title = title,
            Description = description,
            Role = "primary",
            Spec = new VisualizationSpec
            {
                Type = "line_chart",
                Title = title,
                Description = description,
                Dataset = new VisualizationDataset
                {
                    Fields = ["time", "region", metric, "source"],
                    Rows = rows
                },
                Encoding = new VisualizationEncoding
                {
                    X = "time",
                    Y = metric,
                    Series = "region"
                },
                Options = new VisualizationOptions
                {
                    Legend = true,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = ResolveRegionalVisualizationUnit(regionalResult, metric),
                    RegionalDisplay = BuildRegionalDisplayVisualizationMeta(regionalResult.Region),
                    RegionalFocus = BuildRegionalFocusVisualizationMeta(regionalResult.Metadata),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = regionalResult.StartTime,
                        EndTime = regionalResult.EndTime,
                        TimeZone = regionalResult.TimeZone
                    }
                }
            }
        };
    }

    private VisualizationResult? BuildRegionalRankingVisualization(RegionalWeatherQueryResult regionalResult)
    {
        if (regionalResult.SubregionRankings.Count == 0)
        {
            return null;
        }

        var metric = ResolveRecommendedRegionalMetric(regionalResult);
        if (string.IsNullOrWhiteSpace(metric))
        {
            return null;
        }

        var regionLabel = ResolveRegionalRegionLabel(regionalResult);
        var rankingItems = regionalResult.SubregionRankings
            .Where(item => item.Value.HasValue && item.Element.Equals(metric, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static item => item.Rank)
            .ToList();
        var rows = rankingItems
            .Take(20)
            .Select(item => new Dictionary<string, object?>
            {
                ["subregion"] = item.Name,
                ["rank"] = item.Rank,
                [metric] = item.Value,
                ["source"] = regionalResult.SourceName
            })
            .ToList();

        if (rows.Count == 0)
        {
            return null;
        }

        var title = $"{regionLabel} {metric} administrative ranking";
        var description = regionalResult.Summary ?? $"{regionLabel} regional {metric} ranking";
        return new VisualizationResult
        {
            Type = "histogram_chart",
            Title = title,
            Description = description,
            Role = "primary",
            Spec = new VisualizationSpec
            {
                Type = "histogram_chart",
                Title = title,
                Description = description,
                Dataset = new VisualizationDataset
                {
                    Fields = ["subregion", "rank", metric, "source"],
                    Rows = rows
                },
                Encoding = new VisualizationEncoding
                {
                    X = "subregion",
                    Y = metric
                },
                Options = new VisualizationOptions
                {
                    Legend = false,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = ResolveRegionalVisualizationUnit(regionalResult, metric),
                    RegionalDisplay = BuildRegionalDisplayVisualizationMeta(regionalResult.Region),
                    RegionalFocus = BuildRegionalFocusVisualizationMeta(regionalResult.Metadata),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = regionalResult.StartTime,
                        EndTime = regionalResult.EndTime,
                        TimeZone = regionalResult.TimeZone
                    },
                    RegionalRanking = new RegionalRankingVisualizationMeta
                    {
                        SortBy = "rank",
                        SortDirection = "asc",
                        AvailableSorts = ["rank", "value"],
                        TotalSubregionCount = rankingItems.Count,
                        VisibleSubregionCount = rows.Count
                    }
                }
            }
        };
    }

    private VisualizationResult? BuildRegionalSnapshotVisualization(RegionalWeatherQueryResult regionalResult)
    {
        var latestSlice = ResolvePreferredRegionalSnapshotSlice(regionalResult);
        if (latestSlice == null)
        {
            return null;
        }

        var regionLabel = ResolveRegionalRegionLabel(regionalResult);
        var values = latestSlice.Cells
            .Select(static cell => cell.Value)
            .Where(static value => value.HasValue)
            .Select(static value => value!.Value)
            .ToList();
        var groupedSubregions = GroupRegionalSnapshotSubregions(latestSlice);
        const int visibleSubregionLimit = 8;
        var visibleSubregions = groupedSubregions
            .Take(visibleSubregionLimit)
            .ToList();
        const int sampledCellLimit = 12;
        var rows = new List<Dictionary<string, object?>>
        {
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["rowType"] = "summary",
                ["region"] = regionLabel,
                ["element"] = latestSlice.Element,
                ["unit"] = latestSlice.Unit,
                ["validTime"] = latestSlice.ValidTime,
                ["cellCount"] = latestSlice.Cells.Count,
                ["minimumValue"] = values.Count > 0 ? values.Min() : null,
                ["maximumValue"] = values.Count > 0 ? values.Max() : null,
                ["averageValue"] = values.Count > 0 ? values.Average() : null,
                ["minLatitude"] = latestSlice.BoundingBox?.MinLatitude,
                ["maxLatitude"] = latestSlice.BoundingBox?.MaxLatitude,
                ["minLongitude"] = latestSlice.BoundingBox?.MinLongitude,
                ["maxLongitude"] = latestSlice.BoundingBox?.MaxLongitude
            }
        };

        rows.AddRange(visibleSubregions
            .Select(item => new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["rowType"] = "subregion_summary",
                ["subregion"] = item.Name,
                ["subregionCode"] = item.Code,
                ["subregionType"] = item.Type,
                ["assignmentMethod"] = item.AssignmentMethod,
                ["subregionCellCount"] = item.CellCount,
                ["coverageRatio"] = latestSlice.Cells.Count == 0 ? null : (double)item.CellCount / latestSlice.Cells.Count,
                ["averageValue"] = item.AverageValue,
                ["minimumValue"] = item.MinimumValue,
                ["maximumValue"] = item.MaximumValue
            }));

        rows.AddRange(latestSlice.Cells
            .Take(sampledCellLimit)
            .Select(cell => new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["rowType"] = "cell",
                ["latitude"] = cell.Latitude,
                ["longitude"] = cell.Longitude,
                ["value"] = cell.Value,
                ["subregion"] = cell.SubregionName,
                ["subregionCode"] = cell.SubregionCode,
                ["subregionType"] = cell.Metadata.TryGetValue("subregionMemberType", out var memberType) ? memberType : null,
                ["assignmentMethod"] = cell.Metadata.TryGetValue("regionGeometryAssignmentMethod", out var method) ? method : null
            }));

        var title = $"{regionLabel} {latestSlice.Element} grid snapshot";
        var description = regionalResult.Summary ?? $"{regionLabel} regional grid snapshot";
        return new VisualizationResult
        {
            Type = "grid_snapshot_card",
            Title = title,
            Description = description,
            Role = "primary",
            Spec = new VisualizationSpec
            {
                Type = "grid_snapshot_card",
                Title = title,
                Description = description,
                Dataset = new VisualizationDataset
                {
                    Fields =
                    [
                        "rowType",
                        "region",
                        "element",
                        "unit",
                        "validTime",
                        "cellCount",
                        "minimumValue",
                        "maximumValue",
                        "averageValue",
                        "minLatitude",
                        "maxLatitude",
                        "minLongitude",
                        "maxLongitude",
                        "latitude",
                        "longitude",
                        "value",
                        "subregion",
                        "subregionCode",
                        "subregionType",
                        "assignmentMethod",
                        "subregionCellCount",
                        "coverageRatio"
                    ],
                    Rows = rows
                },
                Encoding = new VisualizationEncoding
                {
                    X = "longitude",
                    Y = "latitude",
                    Series = "value"
                },
                Options = new VisualizationOptions
                {
                    Legend = false,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = latestSlice.Unit,
                    RegionalDisplay = BuildRegionalDisplayVisualizationMeta(regionalResult.Region),
                    RegionalFocus = BuildRegionalFocusVisualizationMeta(regionalResult.Metadata),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = regionalResult.StartTime,
                        EndTime = regionalResult.EndTime,
                        TimeZone = regionalResult.TimeZone
                    },
                    RegionalSnapshot = new RegionalSnapshotVisualizationMeta
                    {
                        SubregionSummarySortBy = "coverageRatio",
                        SubregionSummarySortDirection = "desc",
                        AvailableSubregionSorts = ["coverageRatio", "averageValue"],
                        TotalSubregionCount = groupedSubregions.Count,
                        VisibleSubregionCount = visibleSubregions.Count,
                        SampledCellCount = Math.Min(sampledCellLimit, latestSlice.Cells.Count),
                        TotalCellCount = latestSlice.Cells.Count
                    }
                }
            }
        };
    }

    private static RegionalDisplayVisualizationMeta? BuildRegionalDisplayVisualizationMeta(RegionSelector region)
    {
        var memberNamesZhByCode = BuildRegionalMemberDisplayNamesZhByCode(region);
        var regionLabelZh = ResolveRegionalRegionLabelZh(region);
        if (memberNamesZhByCode.Count == 0 && string.IsNullOrWhiteSpace(regionLabelZh))
        {
            return null;
        }

        return new RegionalDisplayVisualizationMeta
        {
            MemberNamesZhByCode = memberNamesZhByCode,
            RegionLabelZh = regionLabelZh
        };
    }

    private string ResolveRecommendedRegionalMetric(RegionalWeatherQueryResult regionalResult)
    {
        foreach (var element in regionalResult.RequestedTask?.Elements ?? [])
        {
            if (IsSupportedRecommendedMetric(element))
            {
                return element.ToLowerInvariant();
            }
        }

        foreach (var element in regionalResult.RequestedElements)
        {
            if (IsSupportedRecommendedMetric(element))
            {
                return element.ToLowerInvariant();
            }
        }

        foreach (var element in regionalResult.ReturnedElements)
        {
            if (IsSupportedRecommendedMetric(element))
            {
                return element.ToLowerInvariant();
            }
        }

        foreach (var key in regionalResult.TimeSeries.SelectMany(static point => point.Values.Keys))
        {
            if (IsSupportedRecommendedMetric(key))
            {
                return key.ToLowerInvariant();
            }
        }

        return regionalResult.SubregionRankings
            .Select(static item => item.Element)
            .FirstOrDefault(IsSupportedRecommendedMetric)
            ?.ToLowerInvariant()
            ?? string.Empty;
    }

    private string ResolveRegionalVisualizationUnit(RegionalWeatherQueryResult regionalResult, string element)
    {
        var aggregationUnit = regionalResult.Aggregations
            .FirstOrDefault(item => item.Element.Equals(element, StringComparison.OrdinalIgnoreCase))
            ?.Unit;
        if (!string.IsNullOrWhiteSpace(aggregationUnit))
        {
            return aggregationUnit!;
        }

        var sliceUnit = regionalResult.GridSlices
            .FirstOrDefault(item => item.Element.Equals(element, StringComparison.OrdinalIgnoreCase))
            ?.Unit;
        if (!string.IsNullOrWhiteSpace(sliceUnit))
        {
            return sliceUnit!;
        }

        return ResolveVisualizationUnit(element, regionalResult.RequestedTask?.UnitPreferences);
    }

    private static string ResolveRegionalRegionLabel(RegionalWeatherQueryResult regionalResult) =>
        regionalResult.Region.Name
        ?? regionalResult.Region.RegionPackCode
        ?? regionalResult.Region.RegionType;

    private static bool ShouldAutoVisualizeRegionalResult(RegionalWeatherQueryResult regionalResult, string mode) =>
        mode switch
        {
            "regional_timeseries" => regionalResult.TimeSeries.Count > 0 && regionalResult.TimeSeries.Count <= 240,
            "regional_ranking" => regionalResult.SubregionRankings.Count > 0 && regionalResult.SubregionRankings.Count <= 20,
            "regional_snapshot" => regionalResult.GridSlices.Count > 0,
            _ => false
        };

    private string ResolveRecommendedWeatherMetric(WeatherQueryResult weatherResult)
    {
        foreach (var element in weatherResult.RequestedElements)
        {
            if (IsSupportedRecommendedMetric(element))
            {
                return element.ToLowerInvariant();
            }
        }

        foreach (var element in weatherResult.ReturnedElements)
        {
            if (IsSupportedRecommendedMetric(element))
            {
                return element.ToLowerInvariant();
            }
        }

        return "temperature";
    }

    private bool IsSupportedRecommendedMetric(string? element) =>
        element is not null && _weatherCapabilityProvider.GetElementCapability(element)?.SupportsRecommendedVisualization == true;

    private static double? GetHourlyMetricValue(HourlyWeatherData hour, string metric) => metric.ToLowerInvariant() switch
    {
        "precipitation" => hour.Precipitation,
        "humidity" => hour.Humidity,
        "wind_speed" => hour.WindSpeed,
        "pressure" => hour.Pressure,
        "apparent_temperature" => hour.ApparentTemperature,
        "visibility" => hour.Visibility,
        "uv_index" => hour.UvIndex,
        "cloud_cover" => hour.CloudCover,
        _ => hour.Temperature
    };

    private string ResolveVisualizationUnit(string element, WeatherTaskUnitPreferences? preferences = null)
    {
        var preferred = _weatherUnitConversionService.ResolveDisplayUnit(element, preferences);
        return !string.IsNullOrWhiteSpace(preferred)
            ? preferred
            : _weatherCapabilityProvider.GetElementCapability(element)?.VisualizationUnit ?? string.Empty;
    }

    private VisualizationResult BuildSinglePointWeatherVisualization(
        WeatherQueryResult weatherResult,
        string metric,
        Dictionary<string, object?> row,
        WeatherElementCapabilityDescriptor capability)
    {
        var value = row.TryGetValue(metric, out var metricValue) ? metricValue : null;
        var unit = ResolveVisualizationUnit(metric, weatherResult.RequestedTask?.UnitPreferences);
        var sampledAt = row.TryGetValue("time", out var time) ? time?.ToString() : null;
        var (min, max) = GetGaugeRange(metric, value);
        var title = $"{weatherResult.City} {capability.DisplayName}";
        var description = BuildFocusedWeatherSummary(weatherResult) ?? weatherResult.Summary ?? $"{weatherResult.City} {capability.DisplayName}";
        var (status, statusZh) = ResolveSinglePointMetricStatus(metric, value, unit);

        return new VisualizationResult
        {
            Type = "metric_card",
            Title = title,
            Description = description,
            Role = "secondary",
            Spec = new VisualizationSpec
            {
                Type = "metric_card",
                Title = title,
                Description = description,
                Dataset = new VisualizationDataset
                {
                    Fields = ["value", "min", "max", "unit", "sampledAt", "status", "statusZh", "metric"],
                    Rows =
                    [
                        new Dictionary<string, object?>
                        {
                            ["value"] = value,
                            ["min"] = min,
                            ["max"] = max,
                            ["unit"] = unit,
                            ["sampledAt"] = sampledAt,
                            ["status"] = status,
                            ["statusZh"] = statusZh,
                            ["metric"] = metric
                        }
                    ]
                },
                Meta = new VisualizationMeta
                {
                    Unit = unit,
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = weatherResult.StartTime,
                        EndTime = weatherResult.EndTime,
                        TimeZone = weatherResult.TimeZone
                    }
                }
            }
        };
    }

    private static (string Status, string StatusZh) ResolveSinglePointMetricStatus(string metric, object? value, string unit)
    {
        var numericValue = value is null ? 0 : Convert.ToDouble(value, CultureInfo.InvariantCulture);
        if (string.Equals(metric, "visibility", StringComparison.OrdinalIgnoreCase))
        {
            var visibilityInMeters = unit.Equals("km", StringComparison.OrdinalIgnoreCase)
                ? numericValue * 1000d
                : unit.Equals("mi", StringComparison.OrdinalIgnoreCase)
                    ? numericValue * 1609.344d
                    : numericValue;

            return visibilityInMeters switch
            {
                >= 10000 => ("Clear visibility", "能见度良好"),
                >= 5000 => ("Moderate visibility", "能见度一般"),
                _ => ("Low visibility", "能见度偏低")
            };
        }

        if (string.Equals(metric, "wind_speed", StringComparison.OrdinalIgnoreCase))
        {
            var windInMetersPerSecond = unit.Equals("km/h", StringComparison.OrdinalIgnoreCase)
                ? numericValue / 3.6d
                : unit.Equals("mph", StringComparison.OrdinalIgnoreCase)
                    ? numericValue / 2.2369362920544d
                    : unit.Equals("kt", StringComparison.OrdinalIgnoreCase)
                        ? numericValue / 1.9438444924406d
                        : numericValue;

            return windInMetersPerSecond switch
            {
                >= 10 => ($"Strong wind ({unit})", "风速偏强"),
                >= 5 => ($"Moderate wind ({unit})", "风速中等"),
                _ => ($"Light wind ({unit})", "风速较弱")
            };
        }

        return metric.ToLowerInvariant() switch
        {
            "visibility" => numericValue switch
            {
                >= 10 => ("Clear visibility", "能见度良好"),
                >= 5 => ("Moderate visibility", "能见度一般"),
                _ => ("Low visibility", "能见度偏低")
            },
            "wind_speed" => numericValue switch
            {
                >= 40 => ($"Strong wind ({unit})", "风速偏强"),
                >= 20 => ($"Moderate wind ({unit})", "风速中等"),
                _ => ($"Light wind ({unit})", "风速较弱")
            },
            "humidity" => numericValue switch
            {
                >= 80 => ("High humidity", "湿度较高"),
                >= 40 => ("Comfortable humidity", "湿度适中"),
                _ => ("Dry air", "空气偏干")
            },
            "uv_index" => numericValue switch
            {
                >= 8 => ("Very high UV", "紫外线很强"),
                >= 3 => ("Moderate UV", "紫外线中等"),
                _ => ("Low UV", "紫外线较弱")
            },
            "cloud_cover" => numericValue switch
            {
                >= 80 => ("Dense cloud cover", "云量较多"),
                >= 40 => ("Partial cloud cover", "云量中等"),
                _ => ("Mostly clear", "云量较少")
            },
            "pressure" => numericValue switch
            {
                >= 1020 => ("High pressure", "气压偏高"),
                >= 1000 => ("Stable pressure", "气压平稳"),
                _ => ("Low pressure", "气压偏低")
            },
            _ => ("Single-point reading", "单时刻读数")
        };
    }

    private static (double min, double max) GetGaugeRange(string metric, object? value)
    {
        var numericValue = value is null ? 0 : Convert.ToDouble(value, CultureInfo.InvariantCulture);
        return metric.ToLowerInvariant() switch
        {
            "pressure" => (980, 1050),
            "apparent_temperature" => (-20, 45),
            "visibility" => (0, 20000),
            "uv_index" => (0, 15),
            "cloud_cover" => (0, 100),
            "humidity" => (0, 100),
            "wind_speed" => (0, Math.Max(20, Math.Ceiling(numericValue))),
            "precipitation" => (0, Math.Max(20, Math.Ceiling(numericValue))),
            _ => (0, Math.Max(40, Math.Ceiling(numericValue)))
        };
    }

    private bool TryGetFocusedElement(WeatherQueryResult weatherResult, out string displayName)
    {
        foreach (var element in weatherResult.RequestedElements)
        {
            var capability = _weatherCapabilityProvider.GetElementCapability(element);
            if (capability?.SupportsFocusedSummary == true)
            {
                displayName = capability.DisplayName;
                return true;
            }
        }

        displayName = string.Empty;
        return false;
    }

    private string? BuildFocusedWeatherSummary(WeatherQueryResult weatherResult)
    {
        foreach (var element in weatherResult.RequestedElements)
        {
            var capability = _weatherCapabilityProvider.GetElementCapability(element);
            if (capability?.SupportsFocusedSummary != true)
            {
                continue;
            }

            var latestPoint = weatherResult.HourlyData
                .Select(hour => new { hour.Time, Value = GetHourlyMetricValue(hour, element) })
                .Where(static item => item.Value.HasValue)
                .OrderBy(item => item.Time)
                .LastOrDefault();

            if (latestPoint?.Value is not double value)
            {
                continue;
            }

            var unit = ResolveVisualizationUnit(element, weatherResult.RequestedTask?.UnitPreferences);
            var timeLabel = latestPoint.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            var exactTime = weatherResult.HourlyData.Count == 1
                || string.Equals(weatherResult.RequestedTask?.TimeRange.Mode, "single_time_point", StringComparison.OrdinalIgnoreCase)
                || string.Equals(weatherResult.RequestedInterval, "fixed_time_slice", StringComparison.OrdinalIgnoreCase);

            if (exactTime)
            {
                return capability.SummaryTemplateKey switch
                {
                    "wind_speed" => $"{weatherResult.City} 在 {timeLabel} 的风速约为 {value:F1}{unit}。",
                    "pressure" => $"{weatherResult.City} 在 {timeLabel} 的气压约为 {value:F1}{unit}。",
                    "apparent_temperature" => $"{weatherResult.City} 在 {timeLabel} 的体感温度约为 {value:F1}{unit}。",
                    "visibility" => $"{weatherResult.City} 在 {timeLabel} 的能见度约为 {value:F1}{unit}。",
                    "uv_index" => $"{weatherResult.City} 在 {timeLabel} 的紫外线指数约为 {value:F1}。",
                    "cloud_cover" => $"{weatherResult.City} 在 {timeLabel} 的云量约为 {value:F1}{unit}。",
                    _ => null
                };
            }
            return capability.SummaryTemplateKey switch
            {
                "wind_speed" => $"{weatherResult.City} 当前/最近时段风速约为 {value:F1}{unit}。",
                "pressure" => $"{weatherResult.City} 当前/最近时段气压约为 {value:F1}{unit}。",
                "apparent_temperature" => $"{weatherResult.City} 当前/最近时段体感温度约为 {value:F1}{unit}。",
                "visibility" => $"{weatherResult.City} 当前/最近时段能见度约为 {value:F1}{unit}。",
                "uv_index" => $"{weatherResult.City} 当前/最近时段紫外线指数约为 {value:F1}。",
                "cloud_cover" => $"{weatherResult.City} 当前/最近时段云量约为 {value:F1}{unit}。",
                _ => null
            };
        }

        return null;
    }

    private WeatherQueryResult GetProcessedWeatherResult(
        WeatherQueryResult weatherResult,
        string? originalQuery,
        DeliveryDecision deliveryDecision)
    {
        if (deliveryDecision.AppliedTransformations.Count == 0 &&
            deliveryDecision.EffectiveGranularity.Equals(weatherResult.RequestedInterval, StringComparison.OrdinalIgnoreCase))
        {
            return weatherResult;
        }

        return _weatherSeriesProcessingService
            .Process(weatherResult, originalQuery, deliveryDecision.EffectiveGranularity)
            .WeatherResult;
    }

    private static bool IsNearConstantSeries(WeatherQueryResult weatherResult)
    {
        var metric = weatherResult.RequestedElements.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(metric))
        {
            return false;
        }

        var values = weatherResult.HourlyData
            .Select(hour => GetHourlyMetricValue(hour, metric))
            .Where(static value => value.HasValue)
            .Select(static value => value!.Value)
            .ToList();

        if (values.Count <= 1)
        {
            return false;
        }

        var delta = values.Max() - values.Min();
        return delta <= 0.01;
    }

    private static bool ContainsAny(string value, params string[] tokens)
    {
        return tokens.Any(token => value.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryExtractFixedTimeSlice(string? originalQuery, out string value)
    {
        value = string.Empty;
        if (WeatherTaskRequestFactory.TryExtractFixedTimeSlice(originalQuery, out value))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(originalQuery))
        {
            return false;
        }

        var match = System.Text.RegularExpressions.Regex.Match(
            originalQuery,
            @"(?:每天|每日).{0,6}?(?<hour>\d{1,2})(?:[:：](?<minute>\d{1,2}))?\s*(?:点|时)?");

        if (!match.Success)
        {
            return false;
        }

        var minute = match.Groups["minute"].Success ? match.Groups["minute"].Value.PadLeft(2, '0') : "00";
        value = $"{match.Groups["hour"].Value.PadLeft(2, '0')}:{minute}";
        return true;
    }

    private static bool TryResolveProcessingDirective(
        WeatherTaskProcessingOptions? processing,
        string? originalQuery,
        out string granularity,
        out string transformation)
    {
        granularity = string.Empty;
        transformation = string.Empty;

        if (processing != null && !string.IsNullOrWhiteSpace(processing.Mode) && !string.Equals(processing.Mode, "raw", StringComparison.OrdinalIgnoreCase))
        {
            switch (processing.Mode)
            {
                case "fixed_time_slice" when !string.IsNullOrWhiteSpace(processing.FixedTimeSlice):
                    granularity = "fixed_time_slice";
                    transformation = $"fixed_time_slice:{processing.FixedTimeSlice}";
                    return true;
                case "aggregate_daily":
                    granularity = "daily";
                    transformation = "resample_daily";
                    return true;
                case "aggregate_weekly":
                    granularity = "weekly";
                    transformation = "resample_weekly";
                    return true;
            }
        }

        if (TryExtractFixedTimeSlice(originalQuery, out var fixedSlice))
        {
            granularity = "fixed_time_slice";
            transformation = $"fixed_time_slice:{fixedSlice}";
            return true;
        }

        if (ContainsAny(originalQuery ?? string.Empty, "按周平均", "周平均", "按周汇总", "按周聚合", "每周平均"))
        {
            granularity = "weekly";
            transformation = "resample_weekly";
            return true;
        }

        if (ContainsAny(originalQuery ?? string.Empty, "按日平均", "日平均", "按天平均", "每天平均", "按日汇总", "按天汇总", "按日聚合", "按天聚合"))
        {
            granularity = "daily";
            transformation = "resample_daily";
            return true;
        }

        return false;
    }

    private static string NormalizeVisualizationRole(string? role, int index)
    {
        if (string.Equals(role, "secondary", StringComparison.OrdinalIgnoreCase))
        {
            return "secondary";
        }

        if (string.Equals(role, "primary", StringComparison.OrdinalIgnoreCase))
        {
            return "primary";
        }

        return index == 0 ? "primary" : "secondary";
    }

    private static ChatArtifact SelectPrimaryArtifact(IReadOnlyList<ChatArtifact> artifacts)
    {
        return artifacts
            .OrderBy(artifact => GetArtifactPriority(artifact.Type))
            .First();
    }

    private static int GetArtifactPriority(string artifactType) => artifactType switch
    {
        "chart_png" => 0,
        "data_csv" => 1,
        "data_json" => 2,
        _ => 10
    };

    private static string InferMediaType(string filePath, string artifactType)
    {
        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        return extension switch
        {
            ".csv" => "text/csv",
            ".json" => "application/json",
            ".png" => "image/png",
            _ => artifactType switch
            {
                "data_csv" => "text/csv",
                "data_json" => "application/json",
                "chart_png" => "image/png",
                _ => "application/octet-stream"
            }
        };
    }

    private static string InferDescription(ChatArtifact artifact) => artifact.Type switch
    {
        "data_csv" => "结构化数据表文件",
        "data_json" => "原始结构化结果文件",
        "chart_png" => "分析图表文件",
        _ => artifact.Label
    };

    private static string? BuildPreview(ChatArtifact artifact)
    {
        if (!File.Exists(artifact.FilePath))
        {
            return null;
        }

        try
        {
            return artifact.Type switch
            {
                "data_csv" => string.Join(Environment.NewLine, File.ReadLines(artifact.FilePath).Take(3)),
                "data_json" => string.Join(Environment.NewLine, File.ReadLines(artifact.FilePath).Take(6)),
                "chart_png" => BuildPngPreview(artifact.FilePath),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    private static string? BuildPreviewUrl(ChatArtifact artifact)
    {
        if (!File.Exists(artifact.FilePath))
        {
            return null;
        }

        var mediaType = artifact.MediaType ?? InferMediaType(artifact.FilePath, artifact.Type);
        if (!mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var fileInfo = new FileInfo(artifact.FilePath);
            if (fileInfo.Length > 1_500_000)
            {
                return new Uri(artifact.FilePath).AbsoluteUri;
            }

            var bytes = File.ReadAllBytes(artifact.FilePath);
            return $"data:{mediaType};base64,{Convert.ToBase64String(bytes)}";
        }
        catch
        {
            try
            {
                return new Uri(artifact.FilePath).AbsoluteUri;
            }
            catch
            {
                return null;
            }
        }
    }

    private static string? BuildPngPreview(string filePath)
    {
        try
        {
            using var image = Image.FromFile(filePath);
            return $"PNG {image.Width}x{image.Height}";
        }
        catch
        {
            return "PNG";
        }
    }

    private static string DescribeSchedule(string cronExpression)
    {
        if (string.IsNullOrWhiteSpace(cronExpression))
        {
            return "未设置执行时间";
        }

        var parts = cronExpression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 6 && string.Equals(parts[5], "MON", StringComparison.OrdinalIgnoreCase))
        {
            return $"每周一 {int.Parse(parts[2], CultureInfo.InvariantCulture):00}:{int.Parse(parts[1], CultureInfo.InvariantCulture):00}";
        }

        if (parts.Length >= 6 && string.Equals(parts[3], "*", StringComparison.OrdinalIgnoreCase))
        {
            return $"每天 {int.Parse(parts[2], CultureInfo.InvariantCulture):00}:{int.Parse(parts[1], CultureInfo.InvariantCulture):00}";
        }

        return cronExpression;
    }

    private static string BuildWorkflowTitle(string workflowQuery)
    {
        var compact = workflowQuery.Trim();
        if (compact.Length <= 32)
        {
            return compact;
        }

        return $"{compact[..32]}...";
    }

    private static string? ExtractFailedStepDescription(ScheduledExecutionRecord record)
    {
        if (record.DeliverySummary?.Highlights == null)
        {
            return null;
        }

        return record.DeliverySummary.Highlights
            .FirstOrDefault(static item => item.StartsWith("失败步骤：", StringComparison.OrdinalIgnoreCase))
            ?.Replace("失败步骤：", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    private static string? BuildSuggestedAction(ScheduledExecutionRecord record, string? failedStepDescription)
    {
        if (string.Equals(record.Status, "completed", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var error = record.Error ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(failedStepDescription))
        {
            return $"建议先检查“{failedStepDescription}”这一步的输入或数据源配置。";
        }

        if (error.Contains("Skill not found", StringComparison.OrdinalIgnoreCase))
        {
            return "建议先确认对应 skill 是否存在，或把任务改成明确的 workflowQuery。";
        }

        if (error.Contains("Planning failed", StringComparison.OrdinalIgnoreCase))
        {
            return "建议先缩小请求范围，或补充更明确的地点、时间和分析目标。";
        }

        if (!string.IsNullOrWhiteSpace(error))
        {
            return "建议查看 error 字段和执行记录详情，确认失败步骤后再重试。";
        }

        return "建议查看最近一次执行记录，确认失败步骤后再重试。";
    }

    private static TimeZoneInfo ResolveChinaTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("China Standard Time");
        }
        catch
        {
            return TimeZoneInfo.Local;
        }
    }
}
