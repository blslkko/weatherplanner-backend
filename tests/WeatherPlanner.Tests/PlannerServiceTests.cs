using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class PlannerServiceTests
{
    [Fact]
    public async Task PlanAsyncShouldBuildRuleBasedMultiCityWeatherWorkflow()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "先帮我查询北京明天天气，再查一下后天上海天气，再查一下大后天深圳天气，把这些数据导出到一个文件",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(4, result.Steps.Count);

        Assert.Equal("WeatherPlugin", result.Steps[0].PluginName);
        Assert.Equal("北京市", result.Steps[0].Parameters["city"]);

        Assert.Equal("WeatherPlugin", result.Steps[1].PluginName);
        Assert.Equal("上海市", result.Steps[1].Parameters["city"]);
        Assert.Equal("forecast", result.Steps[1].Parameters["timeType"]);

        Assert.Equal("WeatherPlugin", result.Steps[2].PluginName);
        Assert.Equal("深圳市", result.Steps[2].Parameters["city"]);

        Assert.Equal("ExportPlugin", result.Steps[3].PluginName);
        Assert.Equal("csv", result.Steps[3].Parameters["format"]);
    }

    [Fact]
    public async Task PlanAsyncShouldAppendReportStepForComparisonRequests()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "先帮我查询北京明天天气，再查一下后天上海天气，再查一下大后天深圳天气，对比一下这三个城市的天气并形成报告给我",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(5, result.Steps.Count);
        Assert.Equal("ComparePlugin", result.Steps[3].PluginName);
        Assert.Equal("ReportPlugin", result.Steps[4].PluginName);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildHistoricalComparisonWorkflowWithChartAndExport()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询北京上周天气，查询上海上周天气，逐小时做对比，生成对比图，并把结果同时以文件形式发给我",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(6, result.Steps.Count);
        Assert.All(result.Steps.Take(2), step => Assert.Equal("WeatherPlugin", step.PluginName));
        Assert.Equal("historical", result.Steps[0].Parameters["timeType"]);
        Assert.Equal("last_week", result.Steps[0].Parameters["relativePreset"]);
        Assert.Equal("ComparePlugin", result.Steps[2].PluginName);
        Assert.Equal("ChartPlugin", result.Steps[3].PluginName);
        Assert.Equal("ReportPlugin", result.Steps[4].PluginName);
        Assert.Equal("ExportPlugin", result.Steps[5].PluginName);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildSingleDatasetAnalysisWorkflow()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "分析上海温度标准差并生成报告",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Steps.Count);
        Assert.Equal("WeatherPlugin", result.Steps[0].PluginName);
        Assert.Equal("AnalysisPlugin", result.Steps[1].PluginName);
        Assert.Equal("standard_deviation", result.Steps[1].Parameters["analysisType"]);
        Assert.Equal("ReportPlugin", result.Steps[2].PluginName);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildSingleDatasetAnalysisExportWorkflow()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "统计深圳温度超过30度的次数并导出",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Steps.Count);
        Assert.Equal("WeatherPlugin", result.Steps[0].PluginName);
        Assert.Equal("AnalysisPlugin", result.Steps[1].PluginName);
        Assert.Equal("threshold_count", result.Steps[1].Parameters["analysisType"]);
        Assert.Equal(30d, result.Steps[1].Parameters["thresholdValue"]);
        Assert.Equal("ExportPlugin", result.Steps[2].PluginName);
        Assert.Equal("analysis_metrics", result.Steps[2].Parameters["exportTarget"]);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildPercentileReportWorkflow()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "分析北京温度P90分位数并生成报告",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Steps.Count);
        Assert.Equal("AnalysisPlugin", result.Steps[1].PluginName);
        Assert.Equal("percentile", result.Steps[1].Parameters["analysisType"]);
        Assert.Equal("ReportPlugin", result.Steps[2].PluginName);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildAccumulatedPrecipitationExportWorkflow()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "统计深圳累计降水并导出",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Steps.Count);
        Assert.Equal("AnalysisPlugin", result.Steps[1].PluginName);
        Assert.Equal("accumulated_precipitation", result.Steps[1].Parameters["analysisType"]);
        Assert.Equal("precipitation", ((string[])result.Steps[1].Parameters["comparisonElements"])[0]);
        Assert.Equal("ExportPlugin", result.Steps[2].PluginName);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildTrendReportWorkflow()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "分析北京温度趋势并生成报告",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Steps.Count);
        Assert.Equal("AnalysisPlugin", result.Steps[1].PluginName);
        Assert.Equal("trend", result.Steps[1].Parameters["analysisType"]);
        Assert.Equal("ReportPlugin", result.Steps[2].PluginName);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildThresholdDurationExportWorkflow()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "统计深圳温度超过30度的持续时长并导出",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Steps.Count);
        Assert.Equal("AnalysisPlugin", result.Steps[1].PluginName);
        Assert.Equal("threshold_duration", result.Steps[1].Parameters["analysisType"]);
        Assert.Equal(30d, result.Steps[1].Parameters["thresholdValue"]);
        Assert.Equal("ExportPlugin", result.Steps[2].PluginName);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildThresholdDurationWorkflowForHighTemperatureQueryAfterClarification()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "统计深圳上周高温持续时长并导出，阈值为35度",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Steps.Count);
        Assert.Equal("WeatherPlugin", result.Steps[0].PluginName);
        Assert.Equal("AnalysisPlugin", result.Steps[1].PluginName);
        Assert.Equal("threshold_duration", result.Steps[1].Parameters["analysisType"]);
        Assert.Equal(35d, result.Steps[1].Parameters["thresholdValue"]);
        Assert.Equal("ExportPlugin", result.Steps[2].PluginName);
    }

    [Fact]
    public async Task PlanAsyncShouldRejectForecastQueriesBeyondFourteenDaysForRelativeWeekWindow()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询北京未来3周的能见度",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.False(result.IsSuccess);
        Assert.Contains("最多只能查询未来 14 天", result.Error);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildHistoricalPlanForPastThreeWeekVisibilityQuery()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询北京过去3周的能见度",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Steps);
        Assert.Equal("WeatherPlugin", step.PluginName);
        Assert.Equal("historical", step.Parameters["timeType"]);
        Assert.Equal(21, step.Parameters["days"]);
        Assert.Equal("past_21_days", step.Parameters["relativePreset"]);
        Assert.Contains("visibility", (string[])step.Parameters["requiredParameters"]);
    }

    [Fact]
    public async Task PlanAsyncShouldCarryFixedTimeSliceProcessingIntoRuleBasedWeatherPlan()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询北京过去1个月气温，只取每天14时",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Steps);
        Assert.Equal("WeatherPlugin", step.PluginName);
        Assert.Equal("fixed_time_slice", step.Parameters["processingMode"]);
        Assert.Equal("14:00", step.Parameters["fixedTimeSlice"]);
        if (step.Parameters.TryGetValue("requiredParameters", out var requiredParametersValue))
        {
            Assert.Contains("temperature", (string[])requiredParametersValue);
        }
    }

    [Fact]
    public async Task PlanAsyncShouldTreatFutureRelativeHourOffsetAsSingleDayFixedTimeSlice()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询10小时后北京的温度",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Steps);
        Assert.Equal("WeatherPlugin", step.PluginName);
        Assert.Equal("forecast", step.Parameters["timeType"]);
        Assert.Equal("single_time_point", step.Parameters["timeRangeMode"]);
        Assert.Equal("fixed_time_slice", step.Parameters["processingMode"]);
        Assert.Equal("plus_10_hours", step.Parameters["relativePreset"]);
    }

    [Fact]
    public async Task PlanAsyncShouldCarryPreferredUnitsIntoRuleBasedWeatherPlan()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "明天中午北京风速多少，用米每秒表示",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Steps);
        Assert.True(step.Parameters.TryGetValue("preferredUnits", out var preferredUnitsValue));
        var preferredUnits = Assert.IsType<Dictionary<string, string>>(preferredUnitsValue);
        Assert.Equal("m/s", preferredUnits["wind_speed"]);
    }

    [Fact]
    public async Task PlanAsyncShouldPreserveCalendarMonthRangeForFixedTimeHistoricalQuery()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询上海去年2月的天气，取每天14时的温度",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Steps);
        Assert.Equal("WeatherPlugin", step.PluginName);
        Assert.Equal("historical", step.Parameters["timeType"]);
        Assert.Equal(28, step.Parameters["days"]);
        Assert.Equal("calendar_period", step.Parameters["timeRangeMode"]);
        Assert.Equal("last_year_month_02", step.Parameters["relativePreset"]);
        Assert.Equal(new DateTime(DateTime.Now.Year - 1, 2, 1, 0, 0, 0), DateTimeOffset.Parse(step.Parameters["startTime"].ToString()!).DateTime);
        Assert.Equal(new DateTime(DateTime.Now.Year - 1, 2, DateTime.DaysInMonth(DateTime.Now.Year - 1, 2), 23, 0, 0), DateTimeOffset.Parse(step.Parameters["endTime"].ToString()!).DateTime);
        Assert.Equal("fixed_time_slice", step.Parameters["processingMode"]);
        Assert.Equal("14:00", step.Parameters["fixedTimeSlice"]);
        if (step.Parameters.TryGetValue("requiredParameters", out var requiredParametersValue))
        {
            Assert.Contains("temperature", (string[])requiredParametersValue);
        }
    }

    [Fact]
    public async Task PlanAsyncShouldCarryDailyAggregationProcessingIntoRuleBasedWeatherPlan()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询北京过去1个月气温，按日平均",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Steps);
        Assert.Equal("WeatherPlugin", step.PluginName);
        Assert.Equal("aggregate_daily", step.Parameters["processingMode"]);
        Assert.Equal("mean", step.Parameters["requestedAggregation"]);
        Assert.Equal("daily", step.Parameters["granularity"]);
        if (step.Parameters.TryGetValue("requiredParameters", out var requiredParametersValue))
        {
            Assert.Contains("temperature", (string[])requiredParametersValue);
        }
    }

    [Fact]
    public async Task PlanAsyncShouldTreatYesterdaySpecificHourAsSingleDayFixedTimeSlice()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询昨天14时北京的温度",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Steps);
        Assert.Equal("WeatherPlugin", step.PluginName);
        Assert.Equal("historical", step.Parameters["timeType"]);
        Assert.Equal("single_time_point", step.Parameters["timeRangeMode"]);
        Assert.Equal("yesterday", step.Parameters["relativePreset"]);
        Assert.Equal("fixed_time_slice", step.Parameters["processingMode"]);
        Assert.Equal("14:00", step.Parameters["fixedTimeSlice"]);
        Assert.Equal(DateTime.Now.Date.AddDays(-1), DateTimeOffset.Parse(step.Parameters["startTime"].ToString()!).DateTime.Date);
        Assert.Equal(DateTime.Now.Date.AddDays(-1), DateTimeOffset.Parse(step.Parameters["endTime"].ToString()!).DateTime.Date);
    }

    [Fact]
    public async Task PlanAsyncShouldCarryWeeklyAggregationProcessingIntoRuleBasedWeatherPlan()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询北京过去3个月降水，按周平均",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Steps);
        Assert.Equal("WeatherPlugin", step.PluginName);
        Assert.Equal("aggregate_weekly", step.Parameters["processingMode"]);
        Assert.Equal("mean", step.Parameters["requestedAggregation"]);
        Assert.Equal("weekly", step.Parameters["granularity"]);
        Assert.Contains("precipitation", (string[])step.Parameters["requiredParameters"]);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildCorrelationReportWorkflow()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "分析北京和上海温度相关性并生成报告",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(4, result.Steps.Count);
        Assert.Equal("WeatherPlugin", result.Steps[0].PluginName);
        Assert.Equal("WeatherPlugin", result.Steps[1].PluginName);
        Assert.Equal("ComparePlugin", result.Steps[2].PluginName);
        Assert.Equal("correlation", result.Steps[2].Parameters["analysisType"]);
        Assert.Equal("ReportPlugin", result.Steps[3].PluginName);
    }

    [Fact]
    public async Task PlanAsyncShouldBuildCorrelationWorkflowAfterTargetClarificationMerge()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "分析北京和上海温度相关性并生成报告，时间范围为上周，逐小时",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(4, result.Steps.Count);
        Assert.Equal("WeatherPlugin", result.Steps[0].PluginName);
        Assert.Equal("北京市", result.Steps[0].Parameters["city"]);
        Assert.Equal("historical", result.Steps[0].Parameters["timeType"]);
        Assert.Equal("last_week", result.Steps[0].Parameters["relativePreset"]);
        Assert.Equal("WeatherPlugin", result.Steps[1].PluginName);
        Assert.Equal("上海市", result.Steps[1].Parameters["city"]);
        Assert.Equal("historical", result.Steps[1].Parameters["timeType"]);
        Assert.Equal("last_week", result.Steps[1].Parameters["relativePreset"]);
        Assert.Equal("ComparePlugin", result.Steps[2].PluginName);
        Assert.Equal("correlation", result.Steps[2].Parameters["analysisType"]);
        Assert.Equal("ReportPlugin", result.Steps[3].PluginName);
    }

    [Fact]
    public async Task PlanAsyncShouldKeepLastWeekRangeForBothCitiesInInlineCorrelationQuery()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "分析北京和上海上周逐小时温度相关性并生成报告",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        Assert.Equal(4, result.Steps.Count);
        Assert.Equal("historical", result.Steps[0].Parameters["timeType"]);
        Assert.Equal("last_week", result.Steps[0].Parameters["relativePreset"]);
        Assert.Equal("historical", result.Steps[1].Parameters["timeType"]);
        Assert.Equal("last_week", result.Steps[1].Parameters["relativePreset"]);
        Assert.Contains("上周", result.Steps[0].Description);
        Assert.Contains("上周", result.Steps[1].Description);
        Assert.Equal("ComparePlugin", result.Steps[2].PluginName);
        Assert.Equal("correlation", result.Steps[2].Parameters["analysisType"]);
    }

    [Fact]
    public async Task PlanAsyncShouldRouteRegionalForecastRequestsToRegionalWeatherPlugin()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询北京市区域未来3天温度时间序列",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Steps);
        Assert.Equal("RegionalWeatherPlugin", step.PluginName);
        Assert.Equal("administrative", step.Parameters["regionType"]);
        Assert.Equal("北京市", step.Parameters["regionName"]);
        Assert.Equal("forecast", step.Parameters["timeType"]);
        Assert.Equal("regional_timeseries", step.Parameters["regionalViewMode"]);
    }

    [Fact]
    public async Task PlanAsyncShouldRecognizeCatalogBackedRegionPackRequests()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询长三角明天降水排行前5",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Steps);
        Assert.Equal("RegionalWeatherPlugin", step.PluginName);
        Assert.Equal("region_pack", step.Parameters["regionType"]);
        Assert.Equal("yangtze_delta", step.Parameters["regionPackCode"]);
        Assert.Equal("长三角", step.Parameters["regionName"]);
        Assert.Equal("regional_ranking", step.Parameters["regionalViewMode"]);
        Assert.Equal(5, step.Parameters["topN"]);
    }

    [Fact]
    public async Task PlanAsyncShouldRejectRegionalHistoricalRequestsForNow()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        var result = await planner.PlanAsync(
            "查询北京市区域上周温度时间序列",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.False(result.IsSuccess);
        Assert.Contains("仅支持区域预报", result.Error);
    }

    [Fact]
    public async Task PlanAsyncShouldRejectRegionalRequestsWhenRegionalCapabilityIsDisabled()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance,
            new WeatherCapabilityProvider(new WeatherDataSourcesConfiguration()));

        var result = await planner.PlanAsync(
            "查询北京市区域未来3天温度时间序列",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.False(result.IsSuccess);
        Assert.Contains("未启用区域预报能力", result.Error);
    }

    [Fact]
    public async Task PlanAsyncShouldRejectUnsupportedRegionalElementsBasedOnCapabilityMatrix()
    {
        var planner = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            new FakePluginRegistry(),
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance,
            CreateRegionalCapabilityProvider("temperature", "precipitation"));

        var result = await planner.PlanAsync(
            "查询北京市区域未来3天紫外线时间序列",
            new WeatherPlanner.Core.Models.ChatHistory());

        Assert.False(result.IsSuccess);
        Assert.Contains("uv_index", result.Error);
    }

    private sealed class FakeSkillLoader : ISkillLoader
    {
        public event EventHandler<SkillChangedEventArgs>? SkillsChanged;

        public Task<IEnumerable<Skill>> LoadAllSkillsAsync() => Task.FromResult<IEnumerable<Skill>>([]);

        public Task<Skill?> GetSkillByNameAsync(string name) => Task.FromResult<Skill?>(null);

        public Task<IEnumerable<Skill>> GetRelevantSkillsAsync(string query) => Task.FromResult<IEnumerable<Skill>>([]);
    }

    private static WeatherCapabilityProvider CreateRegionalCapabilityProvider(params string[] forecastElements)
    {
        return new WeatherCapabilityProvider(new WeatherDataSourcesConfiguration
        {
            Sources =
            [
                new WeatherDataSourceConfig
                {
                    Name = "GRIB2",
                    Enabled = true,
                    SupportedTimeTypes = ["Forecast"],
                    SupportedRegionTypes = [RegionTypes.Administrative, RegionTypes.RegionPack, RegionTypes.BoundingBox],
                    SupportedElements = forecastElements.ToList(),
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = forecastElements.ToList()
                    }
                }
            ]
        });
    }

    private sealed class FakePluginRegistry : IPluginRegistry
    {
        public IPlugin? GetPlugin(string name) => null;

        public IEnumerable<IPlugin> GetAllPlugins()
        {
            return
            [
                new PluginDescriptor("WeatherPlugin", "Weather query plugin"),
                new PluginDescriptor("RegionalWeatherPlugin", "Regional weather query plugin"),
                new PluginDescriptor("ComparePlugin", "Compare plugin"),
                new PluginDescriptor("AnalysisPlugin", "Analysis plugin"),
                new PluginDescriptor("ChartPlugin", "Chart plugin"),
                new PluginDescriptor("ExportPlugin", "Export plugin"),
                new PluginDescriptor("ReportPlugin", "Report plugin")
            ];
        }

        public void RegisterPlugin(IPlugin plugin)
        {
        }
    }

    private sealed class PluginDescriptor : IPlugin
    {
        public PluginDescriptor(string name, string description)
        {
            Name = name;
            Description = description;
        }

        public string Name { get; }
        public string Description { get; }
        public PluginCapabilityDescriptor Capability => new()
        {
            PluginName = Name,
            DisplayName = Name,
            Category = PluginCategory.Analysis,
            Summary = Description
        };

        public Task<PluginResult> ExecuteAsync(PluginContext context)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class FakeExecutionLogger : IExecutionLogger
    {
        public void LogStepStart(string executionId, string stepId, string description) { }
        public void LogStepResult(string executionId, string stepId, StepResult result) { }
        public void LogDataTransfer(string executionId, string fromStep, string toStep, string dataRef) { }
        public void LogPlanning(string executionId, string query, PlanningResult result) { }
    }

    private sealed class ImmediateRetryPolicy : IRetryPolicy
    {
        public Task<T> ExecuteAsync<T>(Func<Task<T>> action, int maxRetries = 3) => action();

        public Task<T> ExecuteAsync<T>(Func<int, Task<T>> action, int maxRetries = 3) => action(1);
    }

    private sealed class FailingKernelService : IKernelService
    {
        public Kernel GetKernel() => throw new NotSupportedException();

        public IChatCompletionService GetChatCompletionService() => throw new NotSupportedException();

        public Task<ChatMessageContent> GetChatMessageContentAsync(
            Microsoft.SemanticKernel.ChatCompletion.ChatHistory chatHistory,
            string component,
            string operation,
            string sessionId,
            string? executionId = null,
            int retryCount = 0,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("Rule-based plan should bypass LLM.");
        }

        public Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
            Microsoft.SemanticKernel.ChatCompletion.ChatHistory chatHistory,
            string component,
            string operation,
            string sessionId,
            string? executionId = null,
            int retryCount = 0,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("Rule-based plan should bypass LLM.");
        }
    }
}
