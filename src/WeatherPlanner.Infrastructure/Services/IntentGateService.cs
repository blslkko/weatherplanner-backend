using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public class IntentGateService : IIntentGateService
{
    public IntentGateResult Analyze(string message, ChatSession? session = null)
    {
        var text = message.Trim();
        var result = new IntentGateResult
        {
            ContainsWeatherIntent = ContainsAny(text, "天气", "温度", "气温", "降水", "湿度", "风速", "风力", "高温", "低温", "气压", "雨量"),
            RequestsExportArtifact = ContainsExportIntent(text),
            RequestsChartArtifact = ContainsChartIntent(text),
            RequestsReportArtifact = ContainsReportIntent(text),
            AnalysisTypeHint = ResolveAnalysisType(text),
            AnalysisElementHint = ResolveAnalysisElement(text)
        };

        result.RequestCategory = ResolveRequestCategory(text, result);
        var hasReusableContext = session?.CurrentContext?.StepResults.Any(static step => step.IsSuccess && step.Data != null) == true;
        result.IsFollowUpCandidate = hasReusableContext
            && result.RequestCategory is "export" or "chart" or "report" or "schedule"
            && (!result.ContainsWeatherIntent || ContainsCurrentResultReference(text));

        result.WorkflowPatternHint = ResolveWorkflowPattern(text, result);
        result.ExportTargetHint = ResolveExportTarget(result, session);
        result.ClarificationHint = ResolveClarificationHint(text);

        return result;
    }

    private static string ResolveRequestCategory(string text, IntentGateResult result)
    {
        if (ContainsScheduleIntent(text))
        {
            return "schedule";
        }

        if (result.RequestsExportArtifact)
        {
            return "export";
        }

        if (result.RequestsChartArtifact)
        {
            return "chart";
        }

        if (result.RequestsReportArtifact)
        {
            return "report";
        }

        return result.ContainsWeatherIntent || result.AnalysisTypeHint != null ? "weather_query" : "general";
    }

    private static string ResolveWorkflowPattern(string text, IntentGateResult result)
    {
        if (!result.ContainsWeatherIntent && result.AnalysisTypeHint == null)
        {
            return result.RequestCategory switch
            {
                "chart" => "analysis_chart_followup",
                "report" => "analysis_report_followup",
                "schedule" => "schedule_followup",
                _ => "none"
            };
        }

        var isAnalysisWorkflow = result.AnalysisTypeHint != null || ContainsComparisonIntent(text);
        if (!isAnalysisWorkflow)
        {
            return result.RequestsExportArtifact ? "weather_export" : "none";
        }

        if (result.RequestsChartArtifact && result.RequestsExportArtifact)
        {
            return "weather_analysis_chart_export";
        }

        if (result.RequestsChartArtifact)
        {
            return "weather_analysis_chart";
        }

        if (result.RequestsReportArtifact && result.RequestsExportArtifact)
        {
            return "weather_analysis_report_export";
        }

        if (result.RequestsReportArtifact)
        {
            return "weather_analysis_report";
        }

        if (result.RequestsExportArtifact)
        {
            return "weather_analysis_export";
        }

        return "weather_analysis";
    }

    private static string? ResolveExportTarget(IntentGateResult result, ChatSession? session)
    {
        if (!result.RequestsExportArtifact && result.RequestCategory != "export")
        {
            return null;
        }

        if (result.AnalysisTypeHint == "comparison")
        {
            return "hourly_comparison";
        }

        if (result.AnalysisTypeHint != null)
        {
            return "analysis_metrics";
        }

        if (result.ContainsWeatherIntent)
        {
            return "raw_hourly_weather";
        }

        if (session?.WorkMemory.LatestWeatherContext != null)
        {
            return session.WorkMemory.LatestWeatherContext.EffectiveGranularity.ToLowerInvariant() switch
            {
                "daily" => "raw_daily_weather",
                "weekly" => "raw_weekly_weather",
                _ => "raw_hourly_weather"
            };
        }

        if (session?.WorkMemory.LatestResultStepIds.Count > 1)
        {
            return "hourly_comparison";
        }

        return "raw_hourly_weather";
    }

    private static ClarificationHint? ResolveClarificationHint(string text)
    {
        if (text.Contains("上周", StringComparison.Ordinal))
        {
            return new ClarificationHint
            {
                Type = "last_week_mode",
                Reason = "历史时间语义需要确认"
            };
        }

        return null;
    }

    private static string? ResolveAnalysisType(string text)
    {
        if (ContainsAny(text, "滑动平均", "移动平均", "均线"))
        {
            return "moving_average";
        }

        if (ContainsAny(text, "标准差", "离散度", "波动"))
        {
            return "standard_deviation";
        }

        if (ContainsAny(text, "持续时长", "持续时间", "连续多久", "连续多少小时", "持续多少小时"))
        {
            return "threshold_duration";
        }

        if (ContainsAny(text, "阈值次数", "超阈值", "超过", "高于"))
        {
            return "threshold_count";
        }

        if (ContainsAny(text, "分位数", "百分位", "p90", "p95", "p75"))
        {
            return "percentile";
        }

        if (ContainsAny(text, "异常", "距平", "偏差", "偏离均值"))
        {
            return "anomaly";
        }

        if (ContainsAny(text, "累计降水", "累计雨量", "累计降雨"))
        {
            return "accumulated_precipitation";
        }

        if (ContainsAny(text, "环比", "较上一期", "上一周期", "同比"))
        {
            return "period_over_period";
        }

        if (ContainsAny(text, "极值", "最高", "最低", "峰值"))
        {
            return "extremes";
        }

        if (ContainsAny(text, "插值", "补齐缺测", "补点", "缺测补齐"))
        {
            return "interpolation";
        }

        if (ContainsAny(text, "趋势", "变化趋势", "斜率"))
        {
            return "trend";
        }

        if (ContainsAny(text, "相关性", "相关系数", "相关分析"))
        {
            return "correlation";
        }

        if (ContainsComparisonIntent(text))
        {
            return "comparison";
        }

        return null;
    }

    private static string? ResolveAnalysisElement(string text)
    {
        if (ContainsAny(text, "湿度"))
        {
            return "humidity";
        }

        if (ContainsAny(text, "风速", "风力"))
        {
            return "wind_speed";
        }

        if (ContainsAny(text, "降水", "降雨", "雨量"))
        {
            return "precipitation";
        }

        if (ContainsAny(text, "温度", "气温", "高温", "低温"))
        {
            return "temperature";
        }

        return ContainsAny(text, "对比", "比较", "相关性", "趋势", "标准差", "滑动平均", "分位数", "百分位", "异常", "持续时长", "次数")
            ? "temperature"
            : null;
    }

    private static bool ContainsExportIntent(string text) =>
        ContainsAny(text, "导出", "csv", "excel", "export", "文件", "表格");

    private static bool ContainsChartIntent(string text) =>
        ContainsAny(text, "图", "图表", "趋势图", "折线图", "chart");

    private static bool ContainsCurrentResultReference(string text) =>
        ContainsAny(text, "当前结果", "当前视图", "刚才", "这份结果", "这个结果", "latest result", "current result", "this result");

    private static bool ContainsReportIntent(string text) =>
        ContainsAny(text, "报告", "总结", "分析");

    private static bool ContainsComparisonIntent(string text) =>
        ContainsAny(text, "对比", "比较", "逐小时");

    private static bool ContainsScheduleIntent(string text)
    {
        if (ContainsAny(text,
            "调度",
            "定时任务",
            "定时执行",
            "定时运行",
            "定时提醒",
            "提醒",
            "设成任务",
            "设置成任务",
            "创建任务",
            "创建调度",
            "调度任务",
            "自动执行",
            "自动运行",
            "定期",
            "schedule",
            "run-now"))
        {
            return true;
        }

        var hasRecurringCue = ContainsAny(text, "每周", "每天", "每月", "每小时", "以后", "工作日", "周一到周五", "周一至周五", "每周一到周五", "每周一至周五");
        var hasScheduleAction = ContainsAny(text,
            "运行",
            "执行",
            "重复执行",
            "提醒",
            "推送",
            "发送",
            "发我",
            "同步",
            "创建任务",
            "创建调度",
            "自动",
            "这样做",
            "帮我跑",
            "设成任务",
            "设置成任务");

        return hasRecurringCue && hasScheduleAction;
    }

    private static bool ContainsAny(string text, params string[] candidates) =>
        candidates.Any(candidate => text.Contains(candidate, StringComparison.OrdinalIgnoreCase));
}
