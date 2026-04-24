using System.Text.RegularExpressions;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Infrastructure.Services;

public class QueryCompletenessChecker : IQueryCompletenessChecker
{
    private static readonly string[] KnownCities = LocationCatalog.GetAllSearchNames().ToArray();

    private static readonly string[] AnalysisTypesRequiringTimeRange =
    [
        "correlation",
        "trend",
        "period_over_period",
        "moving_average",
        "standard_deviation",
        "threshold_count",
        "threshold_duration",
        "percentile",
        "anomaly",
        "accumulated_precipitation"
    ];

    public QueryCompletenessResult Evaluate(string message, IntentGateResult intentGate, ChatSession? session = null, bool preferClarification = false)
    {
        var result = new QueryCompletenessResult
        {
            RequestCategory = intentGate.RequestCategory
        };

        var text = message.Trim();
        var lowerText = text.ToLowerInvariant();

        if (!string.IsNullOrWhiteSpace(intentGate.AnalysisTypeHint))
        {
            result.ResolvedSlots["analysis_type"] = intentGate.AnalysisTypeHint!;
        }

        if (!string.IsNullOrWhiteSpace(intentGate.AnalysisElementHint))
        {
            result.ResolvedSlots["analysis_element"] = intentGate.AnalysisElementHint!;
        }

        if (!string.IsNullOrWhiteSpace(intentGate.ExportTargetHint))
        {
            result.ResolvedSlots["export_target"] = intentGate.ExportTargetHint!;
        }

        if (intentGate.RequestCategory == "general" && !intentGate.ContainsWeatherIntent && !intentGate.IsFollowUpCandidate)
        {
            result.Status = "ready";
            return result;
        }

        if (IsQueryLikeRequest(intentGate))
        {
            if (HasTarget(text, session))
            {
                result.ResolvedSlots["target"] = "present";
            }
            else if (!intentGate.IsFollowUpCandidate)
            {
                AddMissingSlot(result, "target", BuildTargetClarification(session));
            }
        }

        if (intentGate.RequestCategory == "schedule")
        {
            if (HasSchedulableWorkflowTarget(text, session, intentGate))
            {
                result.ResolvedSlots["schedule_target_ref"] = "present";
            }
            else
            {
                AddMissingSlot(result, "schedule_target_ref", BuildScheduleTargetClarification(session));
            }

            if (HasScheduleFrequency(text))
            {
                result.ResolvedSlots["schedule_frequency"] = "present";
            }
            else
            {
                AddMissingSlot(result, "schedule_frequency", BuildScheduleFrequencyClarification());
            }

            if (HasScheduleTime(text))
            {
                result.ResolvedSlots["schedule_time"] = "present";
            }
            else
            {
                AddMissingSlot(result, "schedule_time", BuildScheduleTimeClarification());
            }
        }

        if (RequiresTimeRange(intentGate, lowerText, preferClarification) && !HasTimeRange(text) && !HasExtendedTimeRange(text))
        {
            AddMissingSlot(result, "time_range", BuildTimeRangeClarification(text));
        }
        else if (IsAmbiguousTimeRange(text, preferClarification))
        {
            AddMissingSlot(result, "time_range", BuildTimeRangeClarification(text));
        }

        if (RequiresThreshold(intentGate) && !HasThreshold(text))
        {
            AddMissingSlot(result, "threshold_value", BuildThresholdClarification());
        }

        if (intentGate.RequestCategory == "export" && !HasResolvableExportTarget(session, intentGate))
        {
            AddMissingSlot(result, "export_target", BuildExportClarification(session));
        }

        if (result.MissingSlots.Count > 0)
        {
            result.Status = "needs_clarification";
            return result;
        }

        if (intentGate.RequestCategory == "weather_query" && !preferClarification)
        {
            result.AssumedSlots["granularity"] = "hourly";
        }

        if (intentGate.RequestCategory == "export")
        {
            result.AssumedSlots["format"] = "csv";
        }

        result.Status = result.AssumedSlots.Count > 0 ? "can_assume" : "ready";
        return result;
    }

    private static bool IsQueryLikeRequest(IntentGateResult intentGate) =>
        intentGate.RequestCategory is "weather_query" or "chart" or "report"
        || intentGate.AnalysisTypeHint != null;

    private static bool RequiresTimeRange(IntentGateResult intentGate, string lowerText, bool preferClarification)
    {
        if (preferClarification && intentGate.ContainsWeatherIntent)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(intentGate.AnalysisTypeHint)
            && AnalysisTypesRequiringTimeRange.Contains(intentGate.AnalysisTypeHint, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        return lowerText.Contains("历史", StringComparison.Ordinal)
            || lowerText.Contains("过去", StringComparison.Ordinal)
            || lowerText.Contains("上周", StringComparison.Ordinal)
            || lowerText.Contains("最近", StringComparison.Ordinal)
            || lowerText.Contains("昨天", StringComparison.Ordinal)
            || lowerText.Contains("昨日", StringComparison.Ordinal);
    }

    private static bool IsAmbiguousTimeRange(string text, bool preferClarification) =>
        preferClarification && text.Contains("上周", StringComparison.Ordinal);

    private static bool RequiresThreshold(IntentGateResult intentGate) =>
        intentGate.AnalysisTypeHint is "threshold_count" or "threshold_duration";

    private static bool HasResolvableExportTarget(ChatSession? session, IntentGateResult intentGate)
    {
        if (!intentGate.IsFollowUpCandidate)
        {
            return intentGate.ContainsWeatherIntent || intentGate.AnalysisTypeHint != null;
        }

        return session?.WorkMemory.LatestResultStepIds.Count == 1
            || session?.CurrentContext?.StepResults.Count(static step => step.IsSuccess && step.Data != null) == 1;
    }

    private static bool HasSchedulableWorkflowTarget(string text, ChatSession? session, IntentGateResult intentGate)
    {
        if (intentGate.ContainsWeatherIntent || intentGate.AnalysisTypeHint != null || intentGate.RequestsChartArtifact || intentGate.RequestsExportArtifact || intentGate.RequestsReportArtifact)
        {
            return true;
        }

        if (session?.WorkMemory.RecentSchedulableWorkflows.Count == 1)
        {
            return true;
        }

        if (ContainsAny(text, "刚才", "上一轮", "上一次", "这个流程", "这样做", "这份分析", "刚才那个流程"))
        {
            return session?.WorkMemory.RecentSchedulableWorkflows.Count == 1;
        }

        return false;
    }

    private static ClarificationRequest BuildTargetClarification(ChatSession? session)
    {
        var question = session?.CurrentContext?.StepResults.Any(static step => step.IsSuccess && step.Data != null) == true
            ? "我已经理解你想继续做查询或后续处理。还需要确认查询对象：你想查哪个城市、坐标，还是指刚才那组结果？"
            : "你想查询哪个城市或坐标？";

        return new ClarificationRequest
        {
            Slot = "target",
            Reason = "当前请求缺少明确的查询对象",
            Question = question,
            Options =
            [
                new ClarificationOption { Label = "北京", Value = "北京" },
                new ClarificationOption { Label = "上海", Value = "上海" },
                new ClarificationOption { Label = "刚才那组结果", Value = "刚才那组结果" }
            ]
        };
    }

    private static ClarificationRequest BuildExportClarification(ChatSession? session)
    {
        var options = new List<ClarificationOption>();
        if (session?.CurrentContext != null)
        {
            options.AddRange(session.CurrentContext.StepResults
                .Where(static step => step.IsSuccess && step.Data != null)
                .Select(step => new ClarificationOption
                {
                    Label = step.Description,
                    Value = step.StepId,
                    Description = step.Summary?.Content
                }));
        }

        return new ClarificationRequest
        {
            Slot = "export_target",
            Reason = "当前导出请求缺少明确的导出对象",
            Question = options.Count > 0 ? "你想导出哪一组结果？" : "你想导出什么结果？请先说明要导出的天气、分析或报告结果。",
            Options = options
        };
    }

    private static ClarificationRequest BuildScheduleTargetClarification(ChatSession? session)
    {
        var options = session?.WorkMemory.RecentSchedulableWorkflows
            .Select(workflow => new ClarificationOption
            {
                Label = workflow.Name,
                Value = workflow.Id,
                Description = workflow.Query
            })
            .ToList() ?? [];

        return new ClarificationRequest
        {
            Slot = "schedule_target_ref",
            Reason = "当前定时任务缺少明确的 workflow 引用",
            Question = options.Count > 0
                ? "你想把哪一条 workflow 变成定时任务？"
                : "你想定时执行哪条查询或分析流程？请先说明要复用的流程。",
            Options = options
        };
    }

    private static ClarificationRequest BuildScheduleFrequencyClarification()
    {
        return new ClarificationRequest
        {
            Slot = "schedule_frequency",
            Reason = "当前定时任务缺少执行频率",
            Question = "你希望这项任务按什么频率执行？例如每周一、每天，或每 6 小时。",
            Options =
            [
                new ClarificationOption { Label = "每周一", Value = "每周一" },
                new ClarificationOption { Label = "每天", Value = "每天" },
                new ClarificationOption { Label = "每 6 小时", Value = "每 6 小时" }
            ]
        };
    }

    private static ClarificationRequest BuildScheduleTimeClarification()
    {
        return new ClarificationRequest
        {
            Slot = "schedule_time",
            Reason = "当前定时任务缺少执行时间",
            Question = "你希望这项任务在什么时间执行？例如每周一早上 8 点。",
            Options =
            [
                new ClarificationOption { Label = "每周一早上 8 点", Value = "每周一早上 8 点" },
                new ClarificationOption { Label = "每周一上午 9 点", Value = "每周一上午 9 点" },
                new ClarificationOption { Label = "每周一晚上 6 点", Value = "每周一晚上 6 点" }
            ]
        };
    }

    private static ClarificationRequest BuildThresholdClarification()
    {
        return new ClarificationRequest
        {
            Slot = "threshold_value",
            Reason = "当前分析需要一个明确的阈值",
            Question = "你希望使用哪个阈值？例如 30 度、35 度，或 10 米每秒。",
            Options =
            [
                new ClarificationOption { Label = "30 度", Value = "30" },
                new ClarificationOption { Label = "35 度", Value = "35" },
                new ClarificationOption { Label = "40 度", Value = "40" }
            ]
        };
    }

    private static ClarificationRequest BuildTimeRangeClarification(string text)
    {
        if (text.Contains("上周", StringComparison.Ordinal))
        {
            return new ClarificationRequest
            {
                Slot = "time_range",
                Reason = "历史时间语义需要确认",
                Question = "你说的“上周”，是指上一个完整自然周，还是最近 7 天？",
                Options =
                [
                    new ClarificationOption { Label = "上一个完整自然周", Value = "上一个完整自然周", Description = "按周一到周日理解" },
                    new ClarificationOption { Label = "最近 7 天", Value = "最近 7 天", Description = "按当前时间向前滚动 7 天理解" }
                ]
            };
        }

        return new ClarificationRequest
        {
            Slot = "time_range",
            Reason = "当前请求缺少可靠执行所需的时间范围",
            Question = "你希望基于哪个时间范围执行这次查询或分析？例如今天、最近 24 小时、上周或自定义区间。",
            Options =
            [
                new ClarificationOption { Label = "今天", Value = "今天" },
                new ClarificationOption { Label = "最近 24 小时", Value = "最近 24 小时" },
                new ClarificationOption { Label = "上周", Value = "上周" }
            ]
        };
    }

    private static void AddMissingSlot(QueryCompletenessResult result, string slot, ClarificationRequest clarification)
    {
        if (result.MissingSlots.Contains(slot, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        result.MissingSlots.Add(slot);
        result.ClarificationRequests.Add(clarification);
    }

    private static bool HasTarget(string text, ChatSession? session)
    {
        if (TryFindCity(text, out _)
            || TryFindCoordinates(text)
            || TryFindExtendedCoordinates(text)
            || ContainsAny(text, "刚才", "上一次", "上一轮"))
        {
            return true;
        }

        return session?.CurrentContext?.StepResults.Any(static step => step.IsSuccess && step.Data != null) == true
            && !ContainsExplicitQueryVerbOnly(text);
    }

    private static bool HasTimeRange(string text)
    {
        return ContainsAny(text, "今天", "今日", "明天", "明日", "后天", "大后天", "上周", "下周", "最近", "过去", "历史", "未来", "本周", "本月")
            || Regex.IsMatch(text, @"\d{1,2}日")
            || Regex.IsMatch(text, @"\d{1,2}\s*(点|时)")
            || Regex.IsMatch(text, @"\d{4}-\d{2}-\d{2}");
    }

    private static bool HasThreshold(string text) =>
        Regex.IsMatch(text, @"\d+(\.\d+)?\s*(度|℃|%|米每秒|m/s)?");

    private static bool HasScheduleFrequency(string text) =>
        ContainsAny(text, "每周", "每天", "每月", "每小时", "工作日", "周一到周五", "周一至周五", "每周一到周五", "每周一至周五")
        || Regex.IsMatch(text, @"以后每天帮我跑(一次)?")
        || Regex.IsMatch(text, @"每\s*\d+\s*小时")
        || Regex.IsMatch(text, @"以后\s*(早上|上午|中午|下午|晚上|凌晨|晚|早)\s*\d{1,2}(?:[:：]\d{1,2})?\s*(点|时)?\s*(自动执行|自动运行|自动查询|自动查|提醒|执行|运行|重复执行)")
        || Regex.IsMatch(text, @"(?:工作日|(?:每周)?[一二三四五](?:到|至)周?[一二三四五])\s*(早上|上午|中午|下午|晚上|凌晨|晚|早)\s*\d{1,2}(?:[:：]\d{1,2})?\s*(点|时)?\s*(自动发我|发我|提醒|执行|运行)");

    private static bool HasScheduleTime(string text) =>
        Regex.IsMatch(text, @"(早上|上午|中午|下午|晚上|凌晨|晚|早)?\s*\d{1,2}(?:[:：]\d{1,2})?\s*(点|时)");

    private static bool TryFindCity(string text, out string city)
    {
        foreach (var candidate in KnownCities)
        {
            if (text.Contains(candidate, StringComparison.Ordinal))
            {
                city = candidate;
                return true;
            }
        }

        city = string.Empty;
        return false;
    }

    private static bool TryFindCoordinates(string text) =>
        Regex.IsMatch(text, @"经度\s*-?\d+(\.\d+)?")
        || Regex.IsMatch(text, @"纬度\s*-?\d+(\.\d+)?")
        || Regex.IsMatch(text, @"-?\d+(\.\d+)?\s*[,，、]\s*-?\d+(\.\d+)?");

    private static bool HasExtendedTimeRange(string text) =>
        ContainsAny(text, "昨天", "昨日")
        || Regex.IsMatch(text, @"\d{1,2}月\d{1,2}日")
        || Regex.IsMatch(text, @"\d{4}年\d{1,2}月\d{1,2}日");

    private static bool TryFindExtendedCoordinates(string text) =>
        Regex.IsMatch(text, @"(东经|西经|经度)\s*-?\d+(\.\d+)?")
        || Regex.IsMatch(text, @"(北纬|南纬|纬度)\s*-?\d+(\.\d+)?")
        || Regex.IsMatch(text, @"-?\d+(\.\d+)?\s*[,，、]\s*-?\d+(\.\d+)?");

    private static bool ContainsExplicitQueryVerbOnly(string text) =>
        ContainsAny(text, "查询", "查一个", "帮我查", "分析", "统计");

    private static bool ContainsAny(string text, params string[] candidates) =>
        candidates.Any(candidate => text.Contains(candidate, StringComparison.OrdinalIgnoreCase));
}
