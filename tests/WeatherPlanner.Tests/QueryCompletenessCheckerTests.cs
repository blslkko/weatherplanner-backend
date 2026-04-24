using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;
using ExecutionContextModel = WeatherPlanner.Core.Models.ExecutionContext;

namespace WeatherPlanner.Tests;

public class QueryCompletenessCheckerTests
{
    [Fact]
    public void EvaluateShouldRequireTimeRangeForCorrelationAnalysis()
    {
        var checker = new QueryCompletenessChecker();
        var intent = new IntentGateService().Analyze("分析北京和上海温度相关性并生成报告");

        var result = checker.Evaluate("分析北京和上海温度相关性并生成报告", intent);

        Assert.Equal("needs_clarification", result.Status);
        Assert.Contains("time_range", result.MissingSlots);
        Assert.Contains(result.ClarificationRequests, request => request.Slot == "time_range");
    }

    [Fact]
    public void EvaluateShouldRequireExportTargetWhenFollowUpResultIsAmbiguous()
    {
        var checker = new QueryCompletenessChecker();
        var session = new ChatSession
        {
            CurrentContext = new ExecutionContextModel
            {
                StepResults =
                [
                    new StepResult { StepId = "s1", Description = "北京天气", IsSuccess = true, Data = new { Value = 1 } },
                    new StepResult { StepId = "s2", Description = "上海天气", IsSuccess = true, Data = new { Value = 2 } }
                ]
            },
            WorkMemory = new SessionWorkMemory
            {
                LatestResultStepIds = ["s1", "s2"]
            }
        };
        var intent = new IntentGateService().Analyze("导出成表格文件", session);

        var result = checker.Evaluate("导出成表格文件", intent, session);

        Assert.Equal("needs_clarification", result.Status);
        Assert.Contains("export_target", result.MissingSlots);
    }

    [Fact]
    public void EvaluateShouldRequireTargetWhenWeatherQueryHasNoLocation()
    {
        var checker = new QueryCompletenessChecker();
        var intent = new IntentGateService().Analyze("帮我查天气");

        var result = checker.Evaluate("帮我查天气", intent);

        Assert.Equal("needs_clarification", result.Status);
        Assert.Contains("target", result.MissingSlots);
        Assert.Contains(result.ClarificationRequests, request => request.Slot == "target");
    }

    [Fact]
    public void EvaluateShouldRequireThresholdWhenThresholdAnalysisHasNoThresholdValue()
    {
        var checker = new QueryCompletenessChecker();
        var intent = new IntentGateService().Analyze("统计深圳上周高温持续时长并导出");

        var result = checker.Evaluate("统计深圳上周高温持续时长并导出", intent);

        Assert.Equal("needs_clarification", result.Status);
        Assert.Contains("threshold_value", result.MissingSlots);
    }

    [Fact]
    public void EvaluateShouldRequireScheduleTimeWhenSchedulingRequestIsIncomplete()
    {
        var checker = new QueryCompletenessChecker();
        var session = new ChatSession
        {
            CurrentContext = new ExecutionContextModel
            {
                StepResults =
                [
                    new StepResult { StepId = "s1", Description = "北京天气", IsSuccess = true, Data = new { Value = 1 } }
                ]
            },
            WorkMemory = new SessionWorkMemory
            {
                RecentSchedulableWorkflows =
                [
                    new SchedulableWorkflowMemory { Id = "wf1", Name = "北京天气流程", Query = "查询北京明日天气" }
                ]
            }
        };
        var intent = new IntentGateService().Analyze("以后每周一这样做", session);

        var result = checker.Evaluate("以后每周一这样做", intent, session);

        Assert.Equal("needs_clarification", result.Status);
        Assert.Contains("schedule_time", result.MissingSlots);
    }

    [Fact]
    public void EvaluateShouldRequireScheduleTargetRefWhenMultipleSchedulableFlowsExist()
    {
        var checker = new QueryCompletenessChecker();
        var session = new ChatSession
        {
            WorkMemory = new SessionWorkMemory
            {
                RecentSchedulableWorkflows =
                [
                    new SchedulableWorkflowMemory { Id = "wf1", Name = "北京流程", Query = "查询北京明日天气" },
                    new SchedulableWorkflowMemory { Id = "wf2", Name = "上海流程", Query = "查询上海明日天气" }
                ]
            }
        };
        var intent = new IntentGateService().Analyze("以后每周一早上8点这样做", session);

        var result = checker.Evaluate("以后每周一早上8点这样做", intent, session);

        Assert.Equal("needs_clarification", result.Status);
        Assert.Contains("schedule_target_ref", result.MissingSlots);
    }

    [Fact]
    public void EvaluateShouldRequireConcreteTimeForWorkdayScheduleRequest()
    {
        var checker = new QueryCompletenessChecker();
        var session = new ChatSession
        {
            WorkMemory = new SessionWorkMemory
            {
                RecentSchedulableWorkflows =
                [
                    new SchedulableWorkflowMemory { Id = "wf1", Name = "北京流程", Query = "查询北京明日天气" }
                ]
            }
        };
        var intent = new IntentGateService().Analyze("把刚才这条查询设成工作日早上执行", session);

        var result = checker.Evaluate("把刚才这条查询设成工作日早上执行", intent, session);

        Assert.Equal("needs_clarification", result.Status);
        Assert.Contains("schedule_time", result.MissingSlots);
    }

    [Fact]
    public void EvaluateShouldRecognizeImplicitDailyScheduleFrequencyFromColloquialPrompt()
    {
        var checker = new QueryCompletenessChecker();
        var session = new ChatSession
        {
            WorkMemory = new SessionWorkMemory
            {
                RecentSchedulableWorkflows =
                [
                    new SchedulableWorkflowMemory { Id = "wf1", Name = "北京流程", Query = "查询北京明日天气" }
                ]
            }
        };
        var intent = new IntentGateService().Analyze("以后晚8点自动查", session);

        var result = checker.Evaluate("以后晚8点自动查", intent, session);

        Assert.DoesNotContain("schedule_frequency", result.MissingSlots);
        Assert.DoesNotContain("schedule_time", result.MissingSlots);
    }

    [Fact]
    public void EvaluateShouldRequireScheduleTimeForColloquialDailyRunOncePromptWithoutConcreteHour()
    {
        var checker = new QueryCompletenessChecker();
        var session = new ChatSession
        {
            WorkMemory = new SessionWorkMemory
            {
                RecentSchedulableWorkflows =
                [
                    new SchedulableWorkflowMemory { Id = "wf1", Name = "北京流程", Query = "查询北京明日天气" }
                ]
            }
        };
        var intent = new IntentGateService().Analyze("以后每天帮我跑一次", session);

        var result = checker.Evaluate("以后每天帮我跑一次", intent, session);

        Assert.Equal("needs_clarification", result.Status);
        Assert.DoesNotContain("schedule_frequency", result.MissingSlots);
        Assert.Contains("schedule_time", result.MissingSlots);
    }

    [Fact]
    public void EvaluateShouldRequireScheduleTimeForWorkdayAutoSendPromptWithoutConcreteHour()
    {
        var checker = new QueryCompletenessChecker();
        var session = new ChatSession
        {
            WorkMemory = new SessionWorkMemory
            {
                RecentSchedulableWorkflows =
                [
                    new SchedulableWorkflowMemory { Id = "wf1", Name = "北京流程", Query = "查询北京明日天气" }
                ]
            }
        };
        var intent = new IntentGateService().Analyze("把刚才这条查询设成每周一到周五晚上自动发我", session);

        var result = checker.Evaluate("把刚才这条查询设成每周一到周五晚上自动发我", intent, session);

        Assert.Equal("needs_clarification", result.Status);
        Assert.DoesNotContain("schedule_frequency", result.MissingSlots);
        Assert.Contains("schedule_time", result.MissingSlots);
    }
}
