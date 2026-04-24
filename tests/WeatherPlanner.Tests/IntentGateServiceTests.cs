using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;
using ExecutionContextModel = WeatherPlanner.Core.Models.ExecutionContext;

namespace WeatherPlanner.Tests;

public class IntentGateServiceTests
{
    [Fact]
    public void AnalyzeShouldMarkExportFollowUpForSecondTurnRequest()
    {
        var service = new IntentGateService();
        var session = new ChatSession
        {
            CurrentContext = new ExecutionContextModel
            {
                StepResults =
                [
                    new StepResult
                    {
                        StepId = "weather-step",
                        IsSuccess = true,
                        Data = new { Value = "weather" }
                    }
                ]
            }
        };

        var result = service.Analyze("制作成表格文件", session);

        Assert.Equal("export", result.RequestCategory);
        Assert.True(result.IsFollowUpCandidate);
        Assert.Equal("raw_hourly_weather", result.ExportTargetHint);
        Assert.True(result.RequestsExportArtifact);
    }

    [Fact]
    public void AnalyzeShouldPreferComparisonExportTargetForComparisonWorkflow()
    {
        var service = new IntentGateService();

        var result = service.Analyze("查询北京上周天气，查询上海上周天气，逐小时做对比，生成对比图，并把结果同时以文件形式发给我");

        Assert.Equal("export", result.RequestCategory);
        Assert.Equal("hourly_comparison", result.ExportTargetHint);
        Assert.Equal("weather_analysis_chart_export", result.WorkflowPatternHint);
        Assert.Equal("comparison", result.AnalysisTypeHint);
        Assert.Equal("temperature", result.AnalysisElementHint);
        Assert.NotNull(result.ClarificationHint);
        Assert.Equal("last_week_mode", result.ClarificationHint!.Type);
    }

    [Fact]
    public void AnalyzeShouldKeepFixedTimeHistoricalWeatherQueryAsWeatherQuery()
    {
        var service = new IntentGateService();

        var result = service.Analyze("查询上海去年2月的天气，取每天14时的温度");

        Assert.Equal("weather_query", result.RequestCategory);
        Assert.True(result.ContainsWeatherIntent);
        Assert.False(result.IsFollowUpCandidate);
    }

    [Fact]
    public void AnalyzeShouldOnlyTreatRecurringExecutionAsSchedule()
    {
        var service = new IntentGateService();

        var result = service.Analyze("以后每天2点自动导出当前结果");

        Assert.Equal("schedule", result.RequestCategory);
        Assert.True(result.RequestsExportArtifact);
    }

    [Fact]
    public void AnalyzeShouldNotTreatFixedTimeSliceExportFollowUpAsSchedule()
    {
        var service = new IntentGateService();
        var session = new ChatSession
        {
            CurrentContext = new ExecutionContextModel
            {
                StepResults =
                [
                    new StepResult
                    {
                        StepId = "weather-step",
                        IsSuccess = true,
                        Data = new { Value = "weather" }
                    }
                ]
            }
        };

        var result = service.Analyze("请把刚才这份“上海市湿度结果”结果当前的固定时刻切片结果导出成 CSV", session);

        Assert.Equal("export", result.RequestCategory);
        Assert.True(result.IsFollowUpCandidate);
    }

    [Theory]
    [InlineData("帮我做北京上周温度环比分析并导出文件", "period_over_period", "temperature")]
    [InlineData("查询上海温度极值并生成报告", "extremes", "temperature")]
    [InlineData("把深圳降水缺测补齐做插值图", "interpolation", "precipitation")]
    [InlineData("查询北京温度滑动平均并导出", "moving_average", "temperature")]
    [InlineData("分析上海温度标准差并生成报告", "standard_deviation", "temperature")]
    [InlineData("统计深圳温度超过30度的次数并导出", "threshold_count", "temperature")]
    [InlineData("统计深圳温度超过30度的持续时长并导出", "threshold_duration", "temperature")]
    [InlineData("分析北京温度趋势并生成报告", "trend", "temperature")]
    [InlineData("分析北京和上海温度相关性并生成报告", "correlation", "temperature")]
    [InlineData("分析北京温度P90分位数并生成报告", "percentile", "temperature")]
    [InlineData("分析上海温度异常并导出", "anomaly", "temperature")]
    [InlineData("统计深圳累计降水并导出", "accumulated_precipitation", "precipitation")]
    public void AnalyzeShouldDetectAnalysisTypeHints(string message, string expectedAnalysisType, string expectedElement)
    {
        var service = new IntentGateService();

        var result = service.Analyze(message);

        Assert.Equal(expectedAnalysisType, result.AnalysisTypeHint);
        Assert.Equal(expectedElement, result.AnalysisElementHint);
    }
}
