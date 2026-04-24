using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.Infrastructure.Services;
using WeatherPlanner.Plugins;

namespace WeatherPlanner.Tests;

public class ChatStatisticsWorkflowTests
{
    [Fact]
    public async Task ProcessMessageAsyncShouldCompleteMovingAverageExportWorkflow()
    {
        var service = CreateChatService();

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京上周温度滑动平均并导出"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.Context);
        Assert.Equal(3, response.Context!.StepResults.Count);
        Assert.Equal("WeatherPlugin", response.Context.StepResults[0].Data?.GetType().Name == nameof(WeatherQueryResult) ? "WeatherPlugin" : "Unknown");

        var analysisStep = response.Context.StepResults[1];
        var analysisResult = Assert.IsType<WeatherComparisonResult>(analysisStep.Data);
        Assert.Equal("moving_average", analysisResult.AnalysisType);

        var exportArtifact = Assert.Single(response.Artifacts, static artifact => artifact.Type == "data_csv");
        Assert.True(File.Exists(exportArtifact.FilePath));

        try
        {
            var csv = await File.ReadAllTextAsync(exportArtifact.FilePath);
            Assert.Contains("analysis_type", csv, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("moving_average", csv, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteIfExists(exportArtifact.FilePath);
        }
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCompleteStandardDeviationReportWorkflow()
    {
        var service = CreateChatService();

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "分析上海上周温度标准差并生成报告"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.Context);
        Assert.Equal(3, response.Context!.StepResults.Count);

        var analysisStep = response.Context.StepResults[1];
        var analysisResult = Assert.IsType<WeatherComparisonResult>(analysisStep.Data);
        Assert.Equal("standard_deviation", analysisResult.AnalysisType);
        Assert.NotEmpty(analysisResult.Metrics);

        var reportStep = response.Context.StepResults[2];
        var reportResult = Assert.IsType<WeatherReportResult>(reportStep.Data);
        Assert.Equal("weather.analysis.standard_deviation", reportResult.ReportType);
        Assert.Equal("standard_deviation", reportResult.AnalysisType);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCompleteThresholdCountExportWorkflow()
    {
        var service = CreateChatService();

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "统计深圳上周温度超过30度的次数并导出"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.Context);
        Assert.Equal(3, response.Context!.StepResults.Count);

        var analysisStep = response.Context.StepResults[1];
        var analysisResult = Assert.IsType<WeatherComparisonResult>(analysisStep.Data);
        Assert.Equal("threshold_count", analysisResult.AnalysisType);
        Assert.Contains(analysisResult.Metrics, static metric => metric.ThresholdCount > 0);

        var exportArtifact = Assert.Single(response.Artifacts, static artifact => artifact.Type == "data_csv");
        Assert.True(File.Exists(exportArtifact.FilePath));

        try
        {
            var csv = await File.ReadAllTextAsync(exportArtifact.FilePath);
            Assert.Contains("threshold_count", csv, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("30", csv, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteIfExists(exportArtifact.FilePath);
        }
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCompletePercentileReportWorkflow()
    {
        var service = CreateChatService();

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "分析北京上周温度P90分位数并生成报告"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.Context);
        Assert.Equal(3, response.Context!.StepResults.Count);

        var analysisResult = Assert.IsType<WeatherComparisonResult>(response.Context.StepResults[1].Data);
        Assert.Equal("percentile", analysisResult.AnalysisType);
        Assert.Contains(analysisResult.Metrics, metric => metric.Percentile90.HasValue);

        var reportResult = Assert.IsType<WeatherReportResult>(response.Context.StepResults[2].Data);
        Assert.Equal("weather.analysis.percentile", reportResult.ReportType);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCompleteAnomalyExportWorkflow()
    {
        var service = CreateChatService();

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "分析上海上周温度异常并导出"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.Context);
        Assert.Equal(4, response.Context!.StepResults.Count);

        var analysisResult = Assert.IsType<WeatherComparisonResult>(response.Context.StepResults[1].Data);
        Assert.Equal("anomaly", analysisResult.AnalysisType);
        Assert.Contains(analysisResult.Metrics, metric => metric.AnomalyValue.HasValue);

        var reportResult = Assert.IsType<WeatherReportResult>(response.Context.StepResults[2].Data);
        Assert.Equal("weather.analysis.anomaly", reportResult.ReportType);

        var exportArtifact = Assert.Single(response.Artifacts, static artifact => artifact.Type == "data_csv");
        try
        {
            var csv = await File.ReadAllTextAsync(exportArtifact.FilePath);
            Assert.Contains("anomaly_value", csv, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteIfExists(exportArtifact.FilePath);
        }
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCompleteAccumulatedPrecipitationExportWorkflow()
    {
        var service = CreateChatService();

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "统计深圳上周累计降水并导出"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.Context);
        Assert.Equal(3, response.Context!.StepResults.Count);

        var analysisResult = Assert.IsType<WeatherComparisonResult>(response.Context.StepResults[1].Data);
        Assert.Equal("accumulated_precipitation", analysisResult.AnalysisType);
        Assert.All(analysisResult.Metrics, metric => Assert.Equal("precipitation", metric.Element));
        Assert.Contains(analysisResult.Metrics, metric => metric.AccumulatedValue.HasValue);

        var exportArtifact = Assert.Single(response.Artifacts, static artifact => artifact.Type == "data_csv");
        try
        {
            var csv = await File.ReadAllTextAsync(exportArtifact.FilePath);
            Assert.Contains("accumulated_value", csv, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteIfExists(exportArtifact.FilePath);
        }
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCompleteTrendReportWorkflow()
    {
        var service = CreateChatService();

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "分析北京上周温度趋势并生成报告"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.Context);
        Assert.Equal(3, response.Context!.StepResults.Count);

        var analysisResult = Assert.IsType<WeatherComparisonResult>(response.Context.StepResults[1].Data);
        Assert.Equal("trend", analysisResult.AnalysisType);
        Assert.Contains(analysisResult.Metrics, metric => metric.TrendSlope.HasValue);

        var reportResult = Assert.IsType<WeatherReportResult>(response.Context.StepResults[2].Data);
        Assert.Equal("weather.analysis.trend", reportResult.ReportType);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCompleteThresholdDurationExportWorkflow()
    {
        var service = CreateChatService();

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "统计深圳上周温度超过30度的持续时长并导出"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.Context);
        Assert.Equal(3, response.Context!.StepResults.Count);

        var analysisResult = Assert.IsType<WeatherComparisonResult>(response.Context.StepResults[1].Data);
        Assert.Equal("threshold_duration", analysisResult.AnalysisType);
        Assert.Contains(analysisResult.Metrics, metric => metric.ThresholdDurationHours.HasValue);

        var exportArtifact = Assert.Single(response.Artifacts, static artifact => artifact.Type == "data_csv");
        try
        {
            var csv = await File.ReadAllTextAsync(exportArtifact.FilePath);
            Assert.Contains("threshold_duration_hours", csv, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("longest_threshold_duration_hours", csv, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteIfExists(exportArtifact.FilePath);
        }
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCompleteCorrelationReportWorkflow()
    {
        var service = CreateChatService();

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "分析北京和上海上周逐小时温度相关性并生成报告"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.Context);
        Assert.Equal(4, response.Context!.StepResults.Count);

        var analysisResult = Assert.IsType<WeatherComparisonResult>(response.Context.StepResults[2].Data);
        Assert.Equal("correlation", analysisResult.AnalysisType);
        Assert.Contains(analysisResult.Metrics, metric => metric.CorrelationCoefficient.HasValue);

        var recommendedVisualization = Assert.Single(response.Visualizations);
        Assert.Equal("line_chart", recommendedVisualization.Type);
        Assert.True(recommendedVisualization.Spec.Dataset.Rows.Count > 100);
        Assert.True(
            recommendedVisualization.Spec.Dataset.Rows
                .Where(row => row.TryGetValue("time", out _))
                .Select(row => row["time"]?.ToString())
                .Where(static value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.Ordinal)
                .Count() > 50);

        var reportResult = Assert.IsType<WeatherReportResult>(response.Context.StepResults[3].Data);
        Assert.Equal("weather.analysis.correlation", reportResult.ReportType);
    }

    private static ChatService CreateChatService()
    {
        var pluginRegistry = new TestPluginRegistry();
        var weatherQueryService = new FakeWeatherQueryService();
        pluginRegistry.RegisterPlugin(new WeatherPlugin(weatherQueryService, new WeatherSeriesProcessingService(), NullLogger<WeatherPlugin>.Instance));
        pluginRegistry.RegisterPlugin(new AnalysisPlugin(NullLogger<AnalysisPlugin>.Instance));
        pluginRegistry.RegisterPlugin(new ComparePlugin(NullLogger<ComparePlugin>.Instance));
        pluginRegistry.RegisterPlugin(new ExportPlugin(NullLogger<ExportPlugin>.Instance));
        pluginRegistry.RegisterPlugin(new ReportPlugin(NullLogger<ReportPlugin>.Instance));

        var plannerService = new PlannerService(
            new FailingKernelService(),
            new FakeSkillLoader(),
            pluginRegistry,
            new FakeExecutionLogger(),
            new ImmediateRetryPolicy(),
            NullLogger<PlannerService>.Instance);

        return new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            plannerService,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);
    }

    private static void DeleteIfExists(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private sealed class FakeWeatherQueryService : IWeatherQueryService
    {
        public WeatherTaskRequest BuildTaskRequest(
            IDictionary<string, object> parameters,
            IDictionary<string, object>? standardParameters = null,
            string? userQuery = null)
        {
            return WeatherTaskRequestFactory.FromParameters(parameters, standardParameters, userQuery);
        }

        public Task<WeatherQueryResult> QueryAsync(
            IDictionary<string, object> parameters,
            IDictionary<string, object>? standardParameters = null,
            CancellationToken cancellationToken = default)
        {
            var task = BuildTaskRequest(parameters, standardParameters);
            return QueryAsync(task, cancellationToken);
        }

        public Task<WeatherQueryResult> QueryAsync(WeatherTaskRequest taskRequest, CancellationToken cancellationToken = default)
        {
            var start = taskRequest.TimeRange.StartTime ?? DateTime.Now.Date.AddDays(-1);
            var end = taskRequest.TimeRange.EndTime ?? start.AddHours(23);
            if (end <= start)
            {
                end = start.AddHours(23);
            }

            var city = taskRequest.Target.City ?? "鍖椾含";
            var hourlyData = BuildHourlyData(city, start, end);
            var result = new WeatherQueryResult
            {
                Success = true,
                ResultType = "weather.query",
                SourceName = "FakeWeather",
                City = city,
                LocationName = city,
                Latitude = 39.9,
                Longitude = 116.4,
                TimeType = MapTimeType(taskRequest.QueryMode),
                StartTime = start,
                EndTime = end,
                RequestedTask = taskRequest,
                RequestedElements = taskRequest.Elements,
                Summary = $"{city}: {hourlyData.Count} hourly records",
                HourlyData = hourlyData
            };
            result.UpdateCoverageMetadata();
            return Task.FromResult(result);
        }

        private static List<HourlyWeatherData> BuildHourlyData(string city, DateTime start, DateTime end)
        {
            var totalHours = Math.Max((int)Math.Floor((end - start).TotalHours) + 1, 24);
            var data = new List<HourlyWeatherData>(totalHours);
            for (var index = 0; index < totalHours; index++)
            {
                var time = start.AddHours(index);
                var temperature = city switch
                {
                    "娣卞湷" => 28 + (index % 6),
                    "涓婃捣" => 16 + Math.Sin(index / 3d) * 4,
                    _ => 12 + index * 0.6
                };

                data.Add(new HourlyWeatherData
                {
                    Time = time,
                    Temperature = Math.Round(temperature, 2),
                    Humidity = 60 + index % 20,
                    WindSpeed = 2 + index % 5,
                    Precipitation = index % 7 == 0 ? 1.2 : 0,
                    WeatherCondition = "Test"
                });
            }

            return data;
        }

        private static WeatherTimeType MapTimeType(string queryMode)
        {
            return queryMode.ToLowerInvariant() switch
            {
                "forecast" => WeatherTimeType.Forecast,
                "historical" => WeatherTimeType.Historical,
                _ => WeatherTimeType.RealTime
            };
        }
    }

    private sealed class TestPluginRegistry : IPluginRegistry
    {
        private readonly Dictionary<string, IPlugin> _plugins = new(StringComparer.OrdinalIgnoreCase);

        public IPlugin? GetPlugin(string name) => _plugins.TryGetValue(name, out var plugin) ? plugin : null;

        public IEnumerable<IPlugin> GetAllPlugins() => _plugins.Values;

        public void RegisterPlugin(IPlugin plugin) => _plugins[plugin.Name] = plugin;
    }

    private sealed class FakeSkillLoader : ISkillLoader
    {
        public event EventHandler<SkillChangedEventArgs>? SkillsChanged;

        public Task<IEnumerable<Skill>> LoadAllSkillsAsync() => Task.FromResult<IEnumerable<Skill>>([]);

        public Task<Skill?> GetSkillByNameAsync(string name) => Task.FromResult<Skill?>(null);

        public Task<IEnumerable<Skill>> GetRelevantSkillsAsync(string query) => Task.FromResult<IEnumerable<Skill>>([]);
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


