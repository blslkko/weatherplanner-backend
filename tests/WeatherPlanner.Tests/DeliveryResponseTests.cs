using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Api.Controllers;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.Infrastructure.Services;
using ExecutionContextModel = WeatherPlanner.Core.Models.ExecutionContext;

namespace WeatherPlanner.Tests;

public class DeliveryResponseTests
{
    private static readonly JsonSerializerOptions CamelCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    [Fact]
    public async Task ChatResponseShouldIncludeDeliveryExecutionAndPrimaryArtifact()
    {
        var artifactPath = Path.Combine(Path.GetTempPath(), $"delivery-chat-{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(artifactPath, "city,time,temperature\n北京,2026-04-13T00:00:00+08:00,18");

        try
        {
            var planner = new DeliveryPlannerService(artifactPath);
            var service = new ChatService(
                new IntentGateService(),
                new QueryCompletenessChecker(),
                planner,
                new FakeSchedulerService(),
                new ResultDeliveryService(),
                new FakeSkillLoader(),
                new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
                new FakeExecutionLogger(),
                NullLogger<ChatService>.Instance);

            var response = await service.ProcessMessageAsync(new ChatRequest
            {
                Message = "查询北京明日天气并导出"
            });

            Assert.True(response.IsSuccess);
            Assert.NotNull(response.Delivery);
            Assert.NotNull(response.Execution);
            Assert.NotNull(response.ArtifactBundle);
            Assert.Empty(response.Visualizations);
            var primaryArtifact = Assert.Single(response.Artifacts.Where(static artifact => artifact.Role == "primary"));
            Assert.Equal("text/csv", primaryArtifact.MediaType);
            Assert.NotNull(primaryArtifact.SizeBytes);
            Assert.NotNull(primaryArtifact.CreatedAt);
            Assert.NotNull(primaryArtifact.Preview);
        }
        finally
        {
            if (File.Exists(artifactPath))
            {
                File.Delete(artifactPath);
            }
        }
    }

    [Fact]
    public async Task ChatResponseShouldIncludeScheduledTaskSummaryForScheduleCreation()
    {
        var scheduler = new FakeSchedulerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new DeliveryPlannerService(null),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京和上海上周天气，做相关性分析，以后每周一早上8点都这样做"
        });

        Assert.True(response.IsSuccess);
        Assert.NotNull(response.ScheduledTaskSummary);
        Assert.Equal("每周一 08:00", response.ScheduledTaskSummary!.ScheduleDescription);
        Assert.NotNull(response.Delivery);
        Assert.Equal("schedule_created", response.Delivery!.Type);
    }

    [Fact]
    public async Task RunNowShouldReturnDeliveryExecutionAndArtifactBundle()
    {
        var artifactPath = Path.Combine(Path.GetTempPath(), $"delivery-run-now-{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(artifactPath, "city,time,temperature\n北京,2026-04-13T00:00:00+08:00,18");

        var outputPath = Path.Combine(Path.GetTempPath(), $"delivery-run-now-output-{Guid.NewGuid():N}.json");
        var scheduler = new FakeSchedulerService();
        var task = new ScheduledTask
        {
            Id = "task-run-now",
            Name = "Run Now Task",
            WorkflowQuery = "查询北京明日天气并导出",
            CronExpression = "0 0 8 ? * MON",
            IsActive = true
        };
        await scheduler.CreateTaskAsync(new CreateTaskRequest
        {
            Name = task.Name,
            WorkflowQuery = task.WorkflowQuery,
            CronExpression = task.CronExpression
        });
        scheduler.TaskById = scheduler.Tasks[0];

        var controller = new SchedulerController(
            scheduler,
            new FakeWorkflowTemplateService(),
            new ResultDeliveryService(),
            NullLogger<SchedulerController>.Instance);

        try
        {
            var actionResult = await controller.RunTaskNow(
                scheduler.TaskById!.Id,
                new RunScheduledTaskRequest { OutputFilePath = outputPath },
                new FakeScheduledWorkflowRunner(artifactPath, scheduler));

            var okResult = Assert.IsType<OkObjectResult>(actionResult);
            var payloadJson = JsonSerializer.Serialize(okResult.Value, CamelCaseJson);
            using var document = JsonDocument.Parse(payloadJson);

            Assert.True(document.RootElement.TryGetProperty("message", out var message));
            Assert.True(document.RootElement.TryGetProperty("delivery", out _));
            Assert.True(document.RootElement.TryGetProperty("execution", out _));
            Assert.True(document.RootElement.TryGetProperty("artifacts", out _));
            Assert.True(document.RootElement.TryGetProperty("artifactBundle", out _));
            Assert.True(document.RootElement.TryGetProperty("visualizations", out _));
            Assert.True(document.RootElement.TryGetProperty("scheduledTaskSummary", out _));
            Assert.True(document.RootElement.GetProperty("scheduledTaskSummary").TryGetProperty("latestExecution", out var latestExecution));
            Assert.Equal("completed", latestExecution.GetProperty("status").GetString());
            Assert.Contains("已执行完成", message.GetString());
            Assert.True(File.Exists(outputPath));
        }
        finally
        {
            if (File.Exists(artifactPath))
            {
                File.Delete(artifactPath);
            }

            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }
        }
    }

    [Fact]
    public async Task SchedulerExecutionRecordsShouldBeQueryable()
    {
        var scheduler = new FakeSchedulerService();
        var controller = new SchedulerController(
            scheduler,
            new FakeWorkflowTemplateService(),
            new ResultDeliveryService(),
            NullLogger<SchedulerController>.Instance);

        var task = await scheduler.CreateTaskAsync(new CreateTaskRequest
        {
            Name = "Recorded Task",
            WorkflowQuery = "查询北京明日天气并导出",
            CronExpression = "0 0 8 ? * MON"
        });

        var record = new ScheduledExecutionRecord
        {
            ExecutionId = "exec-query-1",
            TaskId = task.Id,
            Status = "completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow
        };
        await scheduler.MarkTaskExecutedAsync(task.Id, DateTime.UtcNow.AddDays(7), record);

        var listResult = await controller.ListExecutionRecords(task.Id);
        var listOk = Assert.IsType<OkObjectResult>(listResult);
        var records = Assert.IsAssignableFrom<IEnumerable<ScheduledExecutionRecord>>(listOk.Value);
        Assert.Single(records);

        var getResult = await controller.GetExecutionRecord("exec-query-1");
        var getOk = Assert.IsType<OkObjectResult>(getResult);
        var storedRecord = Assert.IsType<ScheduledExecutionRecord>(getOk.Value);
        Assert.Equal("exec-query-1", storedRecord.ExecutionId);
    }

    [Fact]
    public async Task SchedulerListShouldIncludeLatestExecutionSummary()
    {
        var scheduler = new FakeSchedulerService();
        var controller = new SchedulerController(
            scheduler,
            new FakeWorkflowTemplateService(),
            new ResultDeliveryService(),
            NullLogger<SchedulerController>.Instance);

        var task = await scheduler.CreateTaskAsync(new CreateTaskRequest
        {
            Name = "List Summary Task",
            WorkflowQuery = "分析北京和上海上周逐小时温度相关性并生成报告并导出",
            CronExpression = "0 0 8 ? * MON"
        });

        await scheduler.MarkTaskExecutedAsync(task.Id, DateTime.UtcNow.AddDays(7), new ScheduledExecutionRecord
        {
            ExecutionId = "exec-list-1",
            TaskId = task.Id,
            Status = "completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-2),
            CompletedAt = DateTime.UtcNow,
            DeliverySummary = new DeliverySummary
            {
                Type = "analysis",
                Title = "correlation 分析结果",
                Summary = "Correlation analysis finished."
            },
            ArtifactBundle = new ArtifactBundle
            {
                BundleName = "Execution Bundle",
                PrimaryArtifact = new ChatArtifact
                {
                    Type = "data_csv",
                    Label = "analysis.csv",
                    FilePath = @"H:\WeatherPlanner\docs\demos\artifacts\analysis.csv"
                }
            }
        });

        var actionResult = await controller.ListTasks();

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var payloadJson = JsonSerializer.Serialize(okResult.Value, CamelCaseJson);
        using var document = JsonDocument.Parse(payloadJson);
        var summaries = document.RootElement.GetProperty("summaries");
        Assert.Equal(1, summaries.GetArrayLength());
        var summary = summaries[0];
        Assert.True(summary.TryGetProperty("latestExecution", out var latestExecution));
        Assert.Equal("exec-list-1", latestExecution.GetProperty("executionId").GetString());
        Assert.Equal("analysis.csv", latestExecution.GetProperty("primaryArtifactLabel").GetString());
    }

    [Fact]
    public async Task SchedulerListShouldIncludeFailureSuggestionForFailedExecution()
    {
        var scheduler = new FakeSchedulerService();
        var controller = new SchedulerController(
            scheduler,
            new FakeWorkflowTemplateService(),
            new ResultDeliveryService(),
            NullLogger<SchedulerController>.Instance);

        var task = await scheduler.CreateTaskAsync(new CreateTaskRequest
        {
            Name = "Failed Task",
            WorkflowQuery = "分析失败任务",
            CronExpression = "0 0 8 ? * MON"
        });

        await scheduler.MarkTaskExecutedAsync(task.Id, DateTime.UtcNow.AddDays(7), new ScheduledExecutionRecord
        {
            ExecutionId = "exec-failed-1",
            TaskId = task.Id,
            Status = "failed",
            StartedAt = DateTime.UtcNow.AddMinutes(-2),
            CompletedAt = DateTime.UtcNow,
            DeliverySummary = new DeliverySummary
            {
                Type = "workflow_failed",
                Title = "分析失败任务",
                Summary = "工作流执行失败：Weather data source unavailable.",
                Highlights =
                [
                    "失败步骤：查询北京历史天气",
                    "错误信息：Weather data source unavailable."
                ]
            },
            Error = "Weather data source unavailable."
        });

        var actionResult = await controller.ListTasks();

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var payloadJson = JsonSerializer.Serialize(okResult.Value, CamelCaseJson);
        using var document = JsonDocument.Parse(payloadJson);
        var summary = document.RootElement.GetProperty("summaries")[0];
        var latestExecution = summary.GetProperty("latestExecution");
        Assert.Equal("failed", latestExecution.GetProperty("status").GetString());
        Assert.Equal("查询北京历史天气", latestExecution.GetProperty("failedStepDescription").GetString());
        Assert.Contains("查询北京历史天气", latestExecution.GetProperty("suggestedAction").GetString());
    }

    [Fact]
    public async Task RunNowShouldReturnReadableFailureMessage()
    {
        var scheduler = new FakeSchedulerService
        {
            TaskById = new ScheduledTask
            {
                Id = "task-failed-run-now",
                Name = "Failed Run Now Task",
                WorkflowQuery = "失败执行任务",
                CronExpression = "0 0 8 ? * MON",
                IsActive = true
            }
        };
        scheduler.ExecutionRecords.Add(new ScheduledExecutionRecord
        {
            ExecutionId = "exec-failed-run-now",
            TaskId = "task-failed-run-now",
            Status = "failed",
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            DeliverySummary = new DeliverySummary
            {
                Type = "workflow_failed",
                Title = "失败执行任务",
                Summary = "工作流执行失败：Weather data source unavailable.",
                Highlights =
                [
                    "失败步骤：查询北京历史天气",
                    "错误信息：Weather data source unavailable."
                ]
            },
            Error = "Weather data source unavailable."
        });

        var controller = new SchedulerController(
            scheduler,
            new FakeWorkflowTemplateService(),
            new ResultDeliveryService(),
            NullLogger<SchedulerController>.Instance);

        var actionResult = await controller.RunTaskNow(
            "task-failed-run-now",
            new RunScheduledTaskRequest(),
            new FakeScheduledWorkflowRunner(null));

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var payloadJson = JsonSerializer.Serialize(okResult.Value, CamelCaseJson);
        using var document = JsonDocument.Parse(payloadJson);
        var message = document.RootElement.GetProperty("message").GetString();
        Assert.Contains("执行失败", message);
        Assert.Contains("查询北京历史天气", message);
        Assert.Contains("建议先检查", message);
    }

    [Fact]
    public async Task ScheduledWorkflowRunnerShouldPersistExecutionRecordWhenPlanningFails()
    {
        var scheduler = new FakeSchedulerService();
        var task = await scheduler.CreateTaskAsync(new CreateTaskRequest
        {
            Name = "Planner Failure Task",
            WorkflowQuery = "失败规划任务",
            CronExpression = "0 0 8 ? * MON"
        });

        var runner = new ScheduledWorkflowRunner(
            new FailingPlannerService(),
            new FakeSkillLoader(),
            scheduler,
            new ResultDeliveryService(),
            NullLogger<ScheduledWorkflowRunner>.Instance);

        var result = await runner.ExecuteAsync(task, DateTime.UtcNow.AddDays(7));

        Assert.False(result.IsSuccess);
        var records = (await scheduler.GetExecutionRecordsAsync(task.Id)).ToList();
        var record = Assert.Single(records);
        Assert.Equal("failed", record.Status);
        Assert.Equal("Planning failed.", record.Error);
    }

    [Fact]
    public async Task GetTaskDetailShouldReturnSummaryAndLatestExecution()
    {
        var scheduler = new FakeSchedulerService();
        var controller = new SchedulerController(
            scheduler,
            new FakeWorkflowTemplateService(),
            new ResultDeliveryService(),
            NullLogger<SchedulerController>.Instance);

        var task = await scheduler.CreateTaskAsync(new CreateTaskRequest
        {
            Name = "Task Detail",
            WorkflowQuery = "analysis workflow",
            CronExpression = "0 0 8 ? * MON"
        });

        await scheduler.MarkTaskExecutedAsync(task.Id, DateTime.UtcNow.AddDays(7), new ScheduledExecutionRecord
        {
            ExecutionId = "exec-detail-1",
            TaskId = task.Id,
            Status = "completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-2),
            CompletedAt = DateTime.UtcNow,
            DeliverySummary = new DeliverySummary
            {
                Type = "analysis",
                Title = "correlation analysis",
                Summary = "Correlation analysis finished."
            },
            ArtifactBundle = new ArtifactBundle
            {
                BundleName = "Execution Bundle",
                PrimaryArtifact = new ChatArtifact
                {
                    Type = "data_csv",
                    Label = "detail.csv",
                    FilePath = @"H:\WeatherPlanner\docs\demos\artifacts\detail.csv"
                }
            }
        });

        var actionResult = await controller.GetTaskDetail(task.Id);

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var payloadJson = JsonSerializer.Serialize(okResult.Value, CamelCaseJson);
        using var document = JsonDocument.Parse(payloadJson);
        Assert.True(document.RootElement.TryGetProperty("message", out var message));
        Assert.Contains("最近一次执行成功", message.GetString());
        Assert.True(document.RootElement.TryGetProperty("summary", out var summary));
        Assert.True(summary.TryGetProperty("latestExecution", out var latestExecution));
        Assert.Equal("exec-detail-1", latestExecution.GetProperty("executionId").GetString());
        Assert.True(document.RootElement.TryGetProperty("recentExecutions", out var recentExecutions));
        Assert.Equal(1, recentExecutions.GetArrayLength());
    }

    [Fact]
    public async Task GetLatestExecutionShouldReturnReadableSummary()
    {
        var scheduler = new FakeSchedulerService();
        var controller = new SchedulerController(
            scheduler,
            new FakeWorkflowTemplateService(),
            new ResultDeliveryService(),
            NullLogger<SchedulerController>.Instance);

        var task = await scheduler.CreateTaskAsync(new CreateTaskRequest
        {
            Name = "Latest Execution Task",
            WorkflowQuery = "failed workflow",
            CronExpression = "0 0 8 ? * MON"
        });

        await scheduler.MarkTaskExecutedAsync(task.Id, DateTime.UtcNow.AddDays(7), new ScheduledExecutionRecord
        {
            ExecutionId = "exec-latest-1",
            TaskId = task.Id,
            Status = "failed",
            StartedAt = DateTime.UtcNow.AddMinutes(-2),
            CompletedAt = DateTime.UtcNow,
            DeliverySummary = new DeliverySummary
            {
                Type = "workflow_failed",
                Title = "Workflow failed",
                Summary = "Workflow execution failed: Weather data source unavailable.",
                Highlights =
                [
                    "失败步骤：查询北京历史天气",
                    "错误信息：Weather data source unavailable."
                ]
            },
            Error = "Weather data source unavailable."
        });

        var actionResult = await controller.GetLatestExecution(task.Id);

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var payloadJson = JsonSerializer.Serialize(okResult.Value, CamelCaseJson);
        using var document = JsonDocument.Parse(payloadJson);
        var message = document.RootElement.GetProperty("message").GetString();
        Assert.Contains("最近一次执行失败", message);
        Assert.Contains("查询北京历史天气", message);
        var latestExecution = document.RootElement.GetProperty("latestExecution");
        Assert.Equal("exec-latest-1", latestExecution.GetProperty("executionId").GetString());
        Assert.Equal("failed", latestExecution.GetProperty("status").GetString());
    }

    [Fact]
    public void BuildRecommendedVisualizationsShouldPreferPrecipitationForPrecipitationQuery()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather",
                    Description = "Query precipitation forecast",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "唐山市",
                        LocationName = "唐山市",
                        SourceName = "WeatherAPI",
                        StartTime = new DateTime(2026, 4, 16, 0, 0, 0, DateTimeKind.Utc),
                        EndTime = new DateTime(2026, 4, 16, 2, 0, 0, DateTimeKind.Utc),
                        TimeZone = "Asia/Shanghai",
                        RequestedElements = ["precipitation"],
                        ReturnedElements = ["precipitation", "temperature"],
                        HourlyData =
                        [
                            new HourlyWeatherData { Time = new DateTime(2026, 4, 16, 0, 0, 0, DateTimeKind.Utc), Temperature = 17, Precipitation = 0.8 },
                            new HourlyWeatherData { Time = new DateTime(2026, 4, 16, 1, 0, 0, DateTimeKind.Utc), Temperature = 18, Precipitation = 1.2 }
                        ]
                    }
                }
            ]
        };

        var plan = new PlanningResult { OriginalQuery = "查询降水趋势图" };
        var decision = service.BuildDeliveryDecision(plan, executionResult, []);
        var visualizations = service.BuildRecommendedVisualizations(plan, executionResult, decision);

        var visualization = Assert.Single(visualizations);
        Assert.Equal("precipitation", visualization.Spec.Encoding.Y);
        Assert.Equal("mm", visualization.Spec.Meta.Unit);
        Assert.Contains("precipitation", visualization.Title);
    }

    [Fact]
    public void BuildRecommendedVisualizationsShouldUsePressureForPressureQuery()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather",
                    Description = "Query pressure forecast",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "石家庄市",
                        LocationName = "石家庄市",
                        SourceName = "WeatherAPI",
                        StartTime = new DateTime(2026, 4, 19, 0, 0, 0, DateTimeKind.Utc),
                        EndTime = new DateTime(2026, 4, 19, 2, 0, 0, DateTimeKind.Utc),
                        TimeZone = "Asia/Shanghai",
                        RequestedElements = ["pressure"],
                        ReturnedElements = ["pressure", "humidity"],
                        HourlyData =
                        [
                            new HourlyWeatherData { Time = new DateTime(2026, 4, 19, 0, 0, 0, DateTimeKind.Utc), Pressure = 1012.5, Humidity = 70 },
                            new HourlyWeatherData { Time = new DateTime(2026, 4, 19, 1, 0, 0, DateTimeKind.Utc), Pressure = 1013.2, Humidity = 68 }
                        ]
                    }
                }
            ]
        };

        var plan = new PlanningResult { OriginalQuery = "查询明天气压图" };
        var decision = service.BuildDeliveryDecision(plan, executionResult, []);
        var visualization = Assert.Single(service.BuildRecommendedVisualizations(plan, executionResult, decision));

        Assert.Equal("pressure", visualization.Spec.Encoding.Y);
        Assert.Equal("hPa", visualization.Spec.Meta.Unit);
        Assert.Contains("pressure", visualization.Title);
    }

    [Fact]
    public void BuildRecommendedVisualizationsShouldUseMetricCardForSinglePointPressure()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather",
                    Description = "Query realtime pressure",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "石家庄市",
                        LocationName = "石家庄市",
                        SourceName = "WeatherAPI",
                        StartTime = new DateTime(2026, 4, 19, 1, 0, 0, DateTimeKind.Utc),
                        EndTime = new DateTime(2026, 4, 19, 1, 0, 0, DateTimeKind.Utc),
                        TimeZone = "Asia/Shanghai",
                        RequestedElements = ["pressure"],
                        ReturnedElements = ["pressure"],
                        HourlyData =
                        [
                            new HourlyWeatherData { Time = new DateTime(2026, 4, 19, 1, 0, 0, DateTimeKind.Utc), Pressure = 1011.7 }
                        ]
                    }
                }
            ]
        };

        var plan = new PlanningResult { OriginalQuery = "查询当前气压" };
        var decision = service.BuildDeliveryDecision(plan, executionResult, []);
        var visualization = Assert.Single(service.BuildRecommendedVisualizations(plan, executionResult, decision));

        Assert.Equal("metric_card", visualization.Type);
        Assert.Equal("hPa", visualization.Spec.Meta.Unit);
    }

    [Fact]
    public void BuildRecommendedVisualizationsShouldUseMetersPerSecondForWindSpeed()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather",
                    Description = "Query forecast wind speed",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "上海市",
                        LocationName = "上海市",
                        SourceName = "Open-Meteo",
                        StartTime = new DateTime(2026, 4, 21, 10, 0, 0, DateTimeKind.Utc),
                        EndTime = new DateTime(2026, 4, 21, 10, 0, 0, DateTimeKind.Utc),
                        TimeZone = "Asia/Shanghai",
                        RequestedElements = ["wind_speed"],
                        ReturnedElements = ["wind_speed"],
                        HourlyData =
                        [
                            new HourlyWeatherData { Time = new DateTime(2026, 4, 21, 10, 0, 0, DateTimeKind.Utc), WindSpeed = 22.7 }
                        ]
                    }
                }
            ]
        };

        var plan = new PlanningResult { OriginalQuery = "帮我查明日10时上海的风速" };
        var decision = service.BuildDeliveryDecision(plan, executionResult, []);
        var visualization = Assert.Single(service.BuildRecommendedVisualizations(plan, executionResult, decision));

        Assert.Equal("metric_card", visualization.Type);
        Assert.Equal("m/s", visualization.Spec.Meta.Unit);
        Assert.Equal("m/s", visualization.Spec.Dataset.Rows[0]["unit"]);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldUseMetricCardPresentationForSinglePointWindSpeed()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather",
                    Description = "Query forecast wind speed",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "北京",
                        LocationName = "北京",
                        SourceName = "Open-Meteo",
                        StartTime = new DateTime(2026, 4, 21, 12, 0, 0, DateTimeKind.Utc),
                        EndTime = new DateTime(2026, 4, 21, 12, 0, 0, DateTimeKind.Utc),
                        TimeZone = "Asia/Shanghai",
                        RequestedInterval = "fixed_time_slice",
                        RequestedTask = new WeatherTaskRequest
                        {
                            QueryMode = "forecast",
                            Granularity = "hourly",
                            TimeRange = new WeatherTaskTimeRange
                            {
                                Mode = "single_time_point",
                                StartTime = new DateTime(2026, 4, 21, 12, 0, 0, DateTimeKind.Utc),
                                EndTime = new DateTime(2026, 4, 21, 12, 0, 0, DateTimeKind.Utc)
                            },
                            Elements = ["wind_speed"],
                            Processing = new WeatherTaskProcessingOptions
                            {
                                Mode = "fixed_time_slice",
                                FixedTimeSlice = "12:00"
                            }
                        },
                        RequestedElements = ["wind_speed"],
                        ReturnedElements = ["wind_speed"],
                        HourlyData =
                        [
                            new HourlyWeatherData { Time = new DateTime(2026, 4, 21, 12, 0, 0, DateTimeKind.Utc), WindSpeed = 1.5 }
                        ]
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "明天中午12点北京风速多少，用米每秒表示"
        }, executionResult, []);

        Assert.True(decision.AutoVisualizationIncluded);
        Assert.Equal("metric_card", decision.Presentation.ModeKind);
        Assert.Equal("single_point_metric_card", decision.ReasonDetail?.Kind);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldDisableAutoVisualizationForLargeHistoricalDataset()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 30)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2026, 3, 1).AddHours(index),
                Temperature = 10 + index % 6,
                Precipitation = index % 3 == 0 ? 1.5 : 0
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-large",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "北京",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedElements = ["temperature"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询北京过去1个月气温"
        }, executionResult, []);

        Assert.Equal("medium", decision.ResultSize);
        Assert.False(decision.AutoVisualizationIncluded);
        Assert.Contains("chart", decision.SuggestedNextActions);
        Assert.Contains("export", decision.SuggestedNextActions);
        Assert.DoesNotContain("slice_by_time", decision.SuggestedNextActions);
        Assert.Contains("aggregate_daily", decision.SuggestedNextActions);
        Assert.DoesNotContain("aggregate_weekly", decision.SuggestedNextActions);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldResampleLargeHourlyDatasetWhenChartRequested()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 30)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2026, 3, 1).AddHours(index),
                Temperature = 12 + index % 8
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-large-chart",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "北京",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedElements = ["temperature"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var plan = new PlanningResult { OriginalQuery = "查询北京过去1个月气温并画图" };
        var decision = service.BuildDeliveryDecision(plan, executionResult, []);
        var visualizations = service.BuildRecommendedVisualizations(plan, executionResult, decision);

        Assert.True(decision.AutoVisualizationIncluded);
        Assert.Equal("daily", decision.EffectiveGranularity);
        Assert.Contains("resample_daily", decision.AppliedTransformations);
        Assert.Single(visualizations);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldHonorFixedTimeSliceFromRequestedTask()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 30)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2026, 3, 1).AddHours(index),
                Temperature = 12 + index % 8
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-fixed-slice",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "北京",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedTask = new WeatherTaskRequest
                        {
                            QueryMode = "historical",
                            Processing = new WeatherTaskProcessingOptions
                            {
                                Mode = "fixed_time_slice",
                                FixedTimeSlice = "14:00"
                            }
                        },
                        RequestedElements = ["temperature"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询过去1个月气温，只取每天14时"
        }, executionResult, []);

        Assert.Equal("fixed_time_slice", decision.EffectiveGranularity);
        Assert.Contains("fixed_time_slice:14:00", decision.AppliedTransformations);
        var sliceTransformation = Assert.Single(decision.TransformationDetails);
        Assert.Equal("fixed_time_slice", sliceTransformation.Kind);
        Assert.Equal("Fixed time slice: 14:00", sliceTransformation.Label);
        Assert.Equal("固定时刻切片：14:00", sliceTransformation.LabelZh);
        Assert.DoesNotContain("slice_by_time", decision.SuggestedNextActions);
        Assert.Contains("chart", decision.SuggestedNextActions);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldNotResuggestSliceWhenHistoricalSeriesAlreadySliced()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 45)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2026, 2, 1).AddHours(index),
                Visibility = 1000 + index % 200
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-visibility-slice",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "鍖椾含",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedInterval = "hourly",
                        RequestedTask = new WeatherTaskRequest
                        {
                            QueryMode = "historical",
                            Processing = new WeatherTaskProcessingOptions
                            {
                                Mode = "fixed_time_slice",
                                FixedTimeSlice = "14:00"
                            }
                        },
                        RequestedElements = ["visibility"],
                        ReturnedElements = ["visibility"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "鏌ヨ鍖椾含杩囧幓45澶╄兘瑙佸害锛屽彧鍙栨瘡澶?4鏃?"
        }, executionResult, []);

        Assert.Equal("fixed_time_slice", decision.EffectiveGranularity);
        Assert.DoesNotContain("slice_by_time", decision.SuggestedNextActions);
        Assert.DoesNotContain(decision.SuggestedActions, static action => action.Key == "slice_by_time");
        Assert.Contains("export", decision.SuggestedNextActions);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldHonorExplicitDailyAggregationWithoutChartRequest()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 30)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2026, 3, 1).AddHours(index),
                Temperature = 8 + index % 6
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-daily-avg",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "北京",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedTask = new WeatherTaskRequest
                        {
                            QueryMode = "historical",
                            Processing = new WeatherTaskProcessingOptions
                            {
                                Mode = "aggregate_daily",
                                RequestedAggregation = "mean"
                            }
                        },
                        RequestedElements = ["temperature"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询过去1个月气温，按日平均"
        }, executionResult, []);

        Assert.Equal("daily", decision.EffectiveGranularity);
        Assert.Contains("resample_daily", decision.AppliedTransformations);
        Assert.Equal("Resampled daily", Assert.Single(decision.TransformationDetails, static detail => detail.Kind == "resample_daily").Label);
        Assert.False(decision.AutoVisualizationIncluded);
        Assert.Contains("aggregate_weekly", decision.SuggestedNextActions);
        Assert.DoesNotContain("aggregate_daily", decision.SuggestedNextActions);
        Assert.DoesNotContain(decision.SuggestedActions, static action => action.Key == "aggregate_daily");
        Assert.DoesNotContain("slice_by_time", decision.SuggestedNextActions);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldNotResuggestDailyAggregationWhenHistoricalSeriesAlreadyAggregatedDaily()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 45)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2026, 2, 1).AddHours(index),
                Precipitation = index % 6 == 0 ? 1.5 : 0
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-precipitation-daily",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "鍖椾含",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedInterval = "hourly",
                        RequestedTask = new WeatherTaskRequest
                        {
                            QueryMode = "historical",
                            Processing = new WeatherTaskProcessingOptions
                            {
                                Mode = "aggregate_daily",
                                RequestedAggregation = "sum"
                            }
                        },
                        RequestedElements = ["precipitation"],
                        ReturnedElements = ["precipitation"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "鏌ヨ鍖椾含杩囧幓45澶╅檷姘达紝鎸夋棩绱"
        }, executionResult, []);

        Assert.Equal("daily", decision.EffectiveGranularity);
        Assert.DoesNotContain("aggregate_daily", decision.SuggestedNextActions);
        Assert.DoesNotContain(decision.SuggestedActions, static action => action.Key == "aggregate_daily");
        Assert.Contains("aggregate_weekly", decision.SuggestedNextActions);
        Assert.Equal("aggregate_weekly", Assert.Single(decision.SuggestedActions, static action => action.IsPrimary).Key);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldPreferSliceForHourlyUvSeries()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 45)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2026, 2, 1).AddHours(index),
                UvIndex = index % 12
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-uv",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "北京",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedInterval = "hourly",
                        RequestedElements = ["uv_index"],
                        ReturnedElements = ["uv_index"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询北京过去45天紫外线"
        }, executionResult, []);

        Assert.Contains("slice_by_time", decision.SuggestedNextActions);
        Assert.True(decision.SuggestedNextActions.IndexOf("slice_by_time") < decision.SuggestedNextActions.IndexOf("aggregate_daily"));
        var primaryAction = Assert.Single(decision.SuggestedActions, static action => action.IsPrimary);
        Assert.Equal("slice_by_time", primaryAction.Key);
        Assert.Equal("run", primaryAction.Mode);
        Assert.Equal("refine", primaryAction.Section);
        Assert.Equal(0, primaryAction.Priority);
        Assert.Equal("slice_by_time_uv", primaryAction.LabelKind);
        Assert.Equal("slice_by_time_uv", primaryAction.PromptKind);
        Assert.Equal("uv_index", primaryAction.ElementCategory);
        Assert.Equal("12:00", primaryAction.PreferredSliceTime);
        Assert.Equal(["12:00", "10:00", "14:00"], primaryAction.RecommendedSliceTimes);
        Assert.True(primaryAction.SupportsCustomTimeOverride);
        Assert.Equal("You can keep the recommended time or override it with another daily slice.", primaryAction.CustomTimeOverrideHint);
        Assert.Null(primaryAction.AggregationSemantic);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldExposeRecommendedSliceTimesForHourlyVisibilitySeries()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 45)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2026, 2, 1).AddHours(index),
                Visibility = 1000 + index % 200
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-visibility",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "Beijing",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedInterval = "hourly",
                        RequestedElements = ["visibility"],
                        ReturnedElements = ["visibility"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "Show Beijing historical visibility for the past 45 days"
        }, executionResult, []);

        var primaryAction = Assert.Single(decision.SuggestedActions, static action => action.IsPrimary);
        Assert.Equal("slice_by_time", primaryAction.Key);
        Assert.Equal("visibility", primaryAction.ElementCategory);
        Assert.Equal("slice_by_time_fixed", primaryAction.LabelKind);
        Assert.Equal("slice_by_time_fixed", primaryAction.PromptKind);
        Assert.Equal("14:00", primaryAction.PreferredSliceTime);
        Assert.Equal(["14:00", "09:00", "18:00"], primaryAction.RecommendedSliceTimes);
        Assert.True(primaryAction.SupportsCustomTimeOverride);
        Assert.Equal("You can keep the recommended time or override it with another daily slice.", primaryAction.CustomTimeOverrideHint);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldExposeRecommendedSliceTimesForHourlyHumiditySeries()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 45)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2026, 2, 1).AddHours(index),
                Humidity = 45 + index % 20
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-humidity",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "Beijing",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedInterval = "hourly",
                        RequestedElements = ["humidity"],
                        ReturnedElements = ["humidity"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "Show Beijing historical humidity for the past 45 days"
        }, executionResult, []);

        var primaryAction = Assert.Single(decision.SuggestedActions, static action => action.IsPrimary);
        Assert.Equal("slice_by_time", primaryAction.Key);
        Assert.Equal("humidity", primaryAction.ElementCategory);
        Assert.Equal("slice_by_time_fixed", primaryAction.LabelKind);
        Assert.Equal("slice_by_time_fixed", primaryAction.PromptKind);
        Assert.Equal("14:00", primaryAction.PreferredSliceTime);
        Assert.Equal(["14:00", "06:00", "20:00"], primaryAction.RecommendedSliceTimes);
        Assert.True(primaryAction.SupportsCustomTimeOverride);
        Assert.Equal("You can keep the recommended time or override it with another daily slice.", primaryAction.CustomTimeOverrideHint);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldPreferAggregationOverSliceForHourlyPrecipitationSeries()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 45)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2026, 2, 1).AddHours(index),
                Precipitation = index % 6 == 0 ? 1.5 : 0
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-precipitation",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "北京",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedInterval = "hourly",
                        RequestedTask = new WeatherTaskRequest
                        {
                            QueryMode = "historical",
                            Processing = new WeatherTaskProcessingOptions
                            {
                                Mode = "raw",
                                RequestedAggregation = "sum"
                            }
                        },
                        RequestedElements = ["precipitation"],
                        ReturnedElements = ["precipitation"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询北京过去45天降水"
        }, executionResult, []);

        Assert.DoesNotContain("slice_by_time", decision.SuggestedNextActions);
        Assert.Contains("aggregate_daily", decision.SuggestedNextActions);
        Assert.Contains("aggregate_weekly", decision.SuggestedNextActions);
        Assert.Equal("aggregate_daily", decision.SuggestedNextActions.First(static action => action.StartsWith("aggregate_", StringComparison.OrdinalIgnoreCase)));
        var primaryAction = Assert.Single(decision.SuggestedActions, static action => action.IsPrimary);
        Assert.Equal("aggregate_daily", primaryAction.Key);
        Assert.Equal("run", primaryAction.Mode);
        Assert.Equal("refine", primaryAction.Section);
        Assert.Equal(0, primaryAction.Priority);
        Assert.Equal("aggregate_daily_totals", primaryAction.LabelKind);
        Assert.Equal("aggregate_daily_totals", primaryAction.PromptKind);
        Assert.Equal("precipitation", primaryAction.ElementCategory);
        Assert.Equal("sum", primaryAction.AggregationSemantic);
        Assert.Null(primaryAction.PreferredSliceTime);
        var weeklyAction = Assert.Single(decision.SuggestedActions, static action => action.Key == "aggregate_weekly");
        Assert.Equal("run", weeklyAction.Mode);
        Assert.Equal("aggregate_weekly_totals", weeklyAction.LabelKind);
        Assert.Equal("aggregate_weekly_totals", weeklyAction.PromptKind);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldAggregateHistoricalDatasetsBeyondNinetyDays()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 120)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2025, 1, 1).AddHours(index),
                Temperature = 6 + index % 12
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather",
                    Description = "Query historical weather",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "北京",
                        LocationName = "北京市",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedInterval = "hourly",
                        RequestedElements = ["temperature"],
                        ReturnedElements = ["temperature"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询北京过去4个月气温"
        }, executionResult, []);

        Assert.Equal("large", decision.ResultSize);
        Assert.Equal("daily", decision.EffectiveGranularity);
        Assert.Contains("resample_daily", decision.AppliedTransformations);
        Assert.Equal("Resampled daily", Assert.Single(decision.TransformationDetails, static detail => detail.Kind == "resample_daily").Label);
        Assert.False(decision.AutoVisualizationIncluded);
        Assert.Contains("chart", decision.SuggestedNextActions);
        Assert.Contains("aggregate_weekly", decision.SuggestedNextActions);
        Assert.DoesNotContain("slice_by_time", decision.SuggestedNextActions);
        Assert.Equal("Historical range exceeds 90 days, so the default response aggregates to daily granularity.", decision.Reason);
        Assert.NotNull(decision.ReasonDetail);
        Assert.Equal("historical_over_ninety_days_daily", decision.ReasonDetail!.Kind);
        Assert.Equal("Historical range exceeds 90 days, so the default response aggregates to daily granularity.", decision.ReasonDetail.Text);
        Assert.Equal("run", decision.SuggestedActionModes["export"]);
        Assert.Equal("draft", decision.SuggestedActionModes["chart"]);
        Assert.Equal("run", decision.SuggestedActionModes["aggregate_weekly"]);
        Assert.All(decision.SuggestedActions, action => Assert.Equal(action.Mode, decision.SuggestedActionModes[action.Key]));
        Assert.NotNull(decision.Presentation);
        Assert.Equal("summary_first", decision.Presentation!.ModeKind);
        Assert.Equal("This result stays summary-first by default", decision.Presentation.Title);
        Assert.Equal("Summary first", decision.Presentation.ModeTitle);
        Assert.Equal("If you want to keep working with this result, use one of the suggested actions below.", decision.Presentation.NextStepDescription);
        var primaryAction = Assert.Single(decision.SuggestedActions, static action => action.IsPrimary);
        Assert.Equal("aggregate_weekly", primaryAction.Key);
        Assert.Equal(0, primaryAction.Priority);
        Assert.Equal("refine", primaryAction.Section);
        Assert.Equal("Refine this result", primaryAction.SectionTitle);
        Assert.Equal("temperature", primaryAction.ElementCategory);
        Assert.Equal("mean", primaryAction.AggregationSemantic);
        Assert.Equal("This result is already daily but still spans a long range, so grouping it weekly is the clearest next refinement.", primaryAction.HintText);
        var exportAction = Assert.Single(decision.SuggestedActions, static action => action.Key == "export");
        Assert.Equal("daily", exportAction.ExportGranularity);
        Assert.Equal("deliver", exportAction.Section);
        Assert.Equal("Deliver or export", exportAction.SectionTitle);
        Assert.True(exportAction.Priority > primaryAction.Priority);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldPreferSummaryOnlyForHistoricalDatasetsBeyondOneYear()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var hourly = Enumerable.Range(0, 24 * 400)
            .Select(index => new HourlyWeatherData
            {
                Time = new DateTime(2024, 1, 1).AddHours(index),
                Precipitation = index % 6 == 0 ? 1.2 : 0
            })
            .ToList();

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather",
                    Description = "Query long historical weather",
                    IsSuccess = true,
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = "北京",
                        LocationName = "北京市",
                        SourceName = "Open-Meteo",
                        TimeType = WeatherTimeType.Historical,
                        RequestedInterval = "hourly",
                        RequestedElements = ["precipitation"],
                        ReturnedElements = ["precipitation"],
                        HourlyData = hourly,
                        StartTime = hourly[0].Time,
                        EndTime = hourly[^1].Time
                    }
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询北京过去1年降水"
        }, executionResult, []);

        Assert.Equal("weekly", decision.EffectiveGranularity);
        Assert.Contains("aggregate_weekly", decision.AppliedTransformations);
        Assert.Equal("Aggregated weekly", Assert.Single(decision.TransformationDetails, static detail => detail.Kind == "aggregate_weekly").Label);
        Assert.False(decision.AutoVisualizationIncluded);
        Assert.Contains("chart", decision.SuggestedNextActions);
        Assert.Contains("export", decision.SuggestedNextActions);
        Assert.DoesNotContain("slice_by_time", decision.SuggestedNextActions);
        Assert.DoesNotContain("aggregate_weekly", decision.SuggestedNextActions);
        Assert.Equal("Historical range exceeds one year, so the default response stays summary-first and aggregates to weekly granularity.", decision.Reason);
        Assert.NotNull(decision.ReasonDetail);
        Assert.Equal("historical_over_one_year", decision.ReasonDetail!.Kind);
        Assert.Equal("Historical range exceeds one year, so the default response stays summary-first and aggregates to weekly granularity.", decision.ReasonDetail.Text);
        Assert.Equal("run", decision.SuggestedActionModes["export"]);
        Assert.Equal("draft", decision.SuggestedActionModes["chart"]);
        Assert.All(decision.SuggestedActions, action => Assert.Equal(action.Mode, decision.SuggestedActionModes[action.Key]));
        Assert.NotNull(decision.Presentation);
        Assert.Equal("summary_first", decision.Presentation!.ModeKind);
        Assert.Equal("This result stays summary-first by default", decision.Presentation.Title);
        Assert.Equal("This result is better handled as a summary first, then refined into charts, exports, or time slices when needed.", decision.Presentation.ModeDescription);
        Assert.Equal("This result is better suited for external analysis or archiving next, so exporting is the most practical follow-up.",
            Assert.Single(decision.SuggestedActions, static action => action.Key == "export").HintText);
        Assert.Equal("weekly", Assert.Single(decision.SuggestedActions, static action => action.Key == "export").ExportGranularity);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldExposeClearFocusActionForFocusedRegionalResult()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = CreateRegionalExecutionResult(focused: true);

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询北京市区域概况"
        }, executionResult, []);

        Assert.Contains("regional_clear_focus", decision.SuggestedNextActions);
        var clearFocusAction = Assert.Single(decision.SuggestedActions, static action => action.Key == "regional_clear_focus");
        Assert.Equal("draft", clearFocusAction.Mode);
        Assert.Equal("继续整理结果", clearFocusAction.SectionTitleZh);
        Assert.Equal("regional_clear_focus", clearFocusAction.LabelKind);
        Assert.Equal("regional_clear_focus_current_result", clearFocusAction.PromptKind);
        Assert.Equal("Clear the current regional focus and return to the whole-region view.", clearFocusAction.HintText);
        Assert.Equal("清除当前聚焦并回到全区域视图。", clearFocusAction.HintTextZh);
        Assert.False(clearFocusAction.IsPrimary);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldNotExposeClearFocusActionForUnfocusedRegionalResult()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = CreateRegionalExecutionResult(focused: false);

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询北京市区域概况"
        }, executionResult, []);

        Assert.DoesNotContain("regional_clear_focus", decision.SuggestedNextActions);
        Assert.DoesNotContain(decision.SuggestedActions, static action => action.Key == "regional_clear_focus");
    }

    [Theory]
    [InlineData("regional_summary", "regional_ranking")]
    [InlineData("regional_ranking", "regional_timeseries")]
    [InlineData("regional_timeseries", "regional_snapshot")]
    [InlineData("regional_snapshot", "regional_summary")]
    public void BuildDeliveryDecisionShouldRotateRegionalPrimarySuggestedActionByCurrentMode(string currentMode, string expectedPrimaryKey)
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = CreateRegionalExecutionResult(focused: true, deliveryMode: currentMode);

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = $"查询北京市{currentMode}"
        }, executionResult, []);

        Assert.DoesNotContain(currentMode, decision.SuggestedNextActions);
        Assert.DoesNotContain(decision.SuggestedActions, action => action.Key == currentMode);
        Assert.Equal(4, decision.SuggestedActions.Count);
        Assert.Contains("regional_clear_focus", decision.SuggestedNextActions);
        Assert.Equal(expectedPrimaryKey, Assert.Single(decision.SuggestedActions, static action => action.IsPrimary).Key);
    }

    [Theory]
    [InlineData("regional_summary")]
    [InlineData("regional_ranking")]
    [InlineData("regional_timeseries")]
    [InlineData("regional_snapshot")]
    public void BuildDeliveryDecisionShouldOmitClearFocusWhenRegionalResultIsNotFocusedAcrossModes(string currentMode)
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = CreateRegionalExecutionResult(focused: false, deliveryMode: currentMode);

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = $"查询北京市{currentMode}"
        }, executionResult, []);

        Assert.DoesNotContain("regional_clear_focus", decision.SuggestedNextActions);
        Assert.DoesNotContain(decision.SuggestedActions, static action => action.Key == "regional_clear_focus");
        Assert.DoesNotContain(decision.SuggestedActions, action => action.Key == currentMode);
        Assert.Equal(3, decision.SuggestedActions.Count);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldProvideLocalizedHintsForRegionalStructuredActions()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = CreateRegionalExecutionResult(focused: true);

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询北京市区域概况"
        }, executionResult, []);

        var rankingAction = Assert.Single(decision.SuggestedActions, static action => action.Key == "regional_ranking");
        Assert.Equal("Refine this result", rankingAction.SectionTitle);
        Assert.Equal("继续整理结果", rankingAction.SectionTitleZh);
        Assert.Equal("Pivot the current regional result into an administrative ranking view.", rankingAction.HintText);
        Assert.Equal("把当前区域结果切到行政区排行视图。", rankingAction.HintTextZh);
        Assert.True(rankingAction.IsPrimary);

        var timeseriesAction = Assert.Single(decision.SuggestedActions, static action => action.Key == "regional_timeseries");
        Assert.Equal("Pivot the current regional result into a regional time series view.", timeseriesAction.HintText);
        Assert.Equal("把当前区域结果切到区域时间序列视图。", timeseriesAction.HintTextZh);

        var snapshotAction = Assert.Single(decision.SuggestedActions, static action => action.Key == "regional_snapshot");
        Assert.Equal("Pivot the current regional result into a single-time grid snapshot.", snapshotAction.HintText);
        Assert.Equal("把当前区域结果切到单时刻网格快照视图。", snapshotAction.HintTextZh);
    }

    [Fact]
    public void BuildDeliveryDecisionShouldProvideLocalizedSummaryHintWhenRegionalModeIsSnapshot()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = CreateRegionalExecutionResult(focused: false, deliveryMode: "regional_snapshot");

        var decision = service.BuildDeliveryDecision(new PlanningResult
        {
            OriginalQuery = "查询北京市区域快照"
        }, executionResult, []);

        var summaryAction = Assert.Single(decision.SuggestedActions, static action => action.Key == "regional_summary");
        Assert.Equal("Switch back to the overview summary for the current regional result.", summaryAction.HintText);
        Assert.Equal("把当前区域结果切回概况视图。", summaryAction.HintTextZh);
        Assert.True(summaryAction.IsPrimary);
    }

    [Fact]
    public void BuildRegionalResultPayloadShouldExposeLocalizedMemberDisplayNamesByCode()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = CreateRegionalExecutionResult(focused: true, deliveryMode: "regional_snapshot");

        var payload = service.BuildRegionalResultPayload(executionResult);

        Assert.NotNull(payload);
        Assert.True(payload!.Metadata.TryGetValue("regionalDisplay:memberNamesZhByCode", out var memberDisplayNames));
        var displayNames = Assert.IsAssignableFrom<IDictionary<string, string>>(memberDisplayNames);
        Assert.Equal("朝阳区", displayNames["chaoyang"]);
        Assert.Equal("北京市", payload.Metadata["regionalDisplay:regionLabelZh"]);
    }

    [Fact]
    public void BuildRegionalResultPayloadShouldPreferRequestedElementForSnapshotPreview()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = CreateRegionalExecutionResult(
            focused: true,
            deliveryMode: "regional_snapshot",
            includeSecondarySnapshotElement: true);

        var payload = service.BuildRegionalResultPayload(executionResult);

        Assert.NotNull(payload);
        Assert.NotNull(payload!.SnapshotPreview);
        Assert.Equal("temperature", payload.SnapshotPreview!.Element);
        Assert.Equal("C", payload.SnapshotPreview.Unit);
    }

    [Fact]
    public void BuildRecommendedVisualizationsShouldPreferRequestedElementForRegionalSnapshotVisualization()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var executionResult = CreateRegionalExecutionResult(
            focused: true,
            deliveryMode: "regional_snapshot",
            includeSecondarySnapshotElement: true);
        var plan = new PlanningResult
        {
            OriginalQuery = "查询北京市区域温度快照"
        };

        var decision = service.BuildDeliveryDecision(plan, executionResult, []);
        var visualization = Assert.Single(service.BuildRecommendedVisualizations(plan, executionResult, decision));

        Assert.Equal("grid_snapshot_card", visualization.Type);
        Assert.Contains("temperature", visualization.Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cloud_cover", visualization.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("temperature", visualization.Spec.Dataset.Rows[0]["element"]);
        Assert.NotNull(visualization.Spec.Meta.RegionalDisplay);
        Assert.Contains("chaoyang", visualization.Spec.Meta.RegionalDisplay!.MemberNamesZhByCode.Keys);
    }

    private static ExecutionResult CreateRegionalExecutionResult(
        bool focused,
        string deliveryMode = "regional_summary",
        bool includeSecondarySnapshotElement = false)
    {
        var startTime = new DateTime(2026, 4, 22, 0, 0, 0, DateTimeKind.Unspecified);
        var endTime = startTime.AddHours(24);
        var region = new RegionSelector
        {
            RegionType = RegionTypes.Administrative,
            Name = "北京市",
            AdminCode = "beijing",
            Members =
            [
                new RegionMember { Name = "Chaoyang", Code = "chaoyang", MemberType = "administrative" },
                new RegionMember { Name = "Dongcheng", Code = "dongcheng", MemberType = "administrative" }
            ]
        };

        var task = new RegionalWeatherTaskRequest
        {
            Region = region,
            QueryMode = "forecast",
            Granularity = "hourly",
            DeliveryMode = deliveryMode,
            Elements = ["temperature"],
            Processing = new RegionalWeatherProcessingOptions
            {
                Mode = deliveryMode,
                FocusedMemberName = focused ? "朝阳区" : null,
                FocusedMemberCode = focused ? "chaoyang" : null
            },
            TimeRange = new WeatherTaskTimeRange
            {
                StartTime = startTime,
                EndTime = endTime,
                TimeZone = "Asia/Shanghai"
            }
        };

        var metadata = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (focused)
        {
            metadata["regionalFocus:requestedName"] = "朝阳区";
            metadata["regionalFocus:matchedMemberName"] = "朝阳区";
            metadata["regionalFocus:matchedCellCount"] = 24;
            metadata["regionalFocus:rank"] = 2;
            metadata["regionalFocus:rankingContextRetained"] = true;
        }

        var gridSlices = new List<RegionalGridSlice>
        {
            new()
            {
                ValidTime = startTime.AddHours(12),
                Element = "temperature",
                Unit = "C",
                Cells =
                [
                    new RegionalGridCell
                    {
                        Latitude = 39.92,
                        Longitude = 116.44,
                        Value = 24,
                        SubregionName = "Chaoyang",
                        SubregionCode = "chaoyang"
                    }
                ]
            }
        };

        if (includeSecondarySnapshotElement)
        {
            gridSlices.Add(new RegionalGridSlice
            {
                ValidTime = startTime.AddHours(18),
                Element = "cloud_cover",
                Unit = "%",
                Cells =
                [
                    new RegionalGridCell
                    {
                        Latitude = 39.92,
                        Longitude = 116.44,
                        Value = 58,
                        SubregionName = "Chaoyang",
                        SubregionCode = "chaoyang"
                    }
                ]
            });
        }

        var regionalResult = new RegionalWeatherQueryResult
        {
            Success = true,
            SourceName = "ECMWF Open Data",
            Region = region,
            TimeType = WeatherTimeType.Forecast,
            StartTime = startTime,
            EndTime = endTime,
            TimeZone = "Asia/Shanghai",
            RequestedInterval = "hourly",
            RequestedPointCount = 24,
            ReturnedPointCount = 24,
            RequestedTask = task,
            RequestedElements = ["temperature"],
            ReturnedElements = ["temperature"],
            Summary = focused ? "北京市区域结果已聚焦到朝阳区。" : "北京市区域结果已生成。",
            Aggregations =
            [
                new RegionalAggregationValue
                {
                    Element = "temperature",
                    Statistic = "mean",
                    Value = 24,
                    Unit = "C"
                }
            ],
            Metadata = metadata,
            GridSlices = gridSlices
        };

        return new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "regional-step",
                    Description = "Regional result",
                    IsSuccess = true,
                    Data = regionalResult
                }
            ]
        };
    }

    private sealed class DeliveryPlannerService(string? artifactPath) : IPlannerService
    {
        public Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            return Task.FromResult(new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = userQuery,
                Reasoning = "delivery test plan",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = "Export data",
                        PluginName = "ExportPlugin"
                    }
                ]
            });
        }

        public Task<ExecutionResult> ExecuteAsync(PlanningResult plan, ExecutionContextModel context)
        {
            var step = new StepResult
            {
                StepId = "step-export",
                Description = "Export data",
                IsSuccess = true,
                Data = new ExportResult
                {
                    FilePath = artifactPath ?? string.Empty,
                    Format = "csv",
                    Summary = "Exported test data."
                }
            };

            return Task.FromResult(new ExecutionResult
            {
                ExecutionId = Guid.NewGuid().ToString("N"),
                StartedAt = DateTime.UtcNow.AddSeconds(-1),
                CompletedAt = DateTime.UtcNow,
                IsSuccess = true,
                StepResults = [step]
            });
        }
    }

    private sealed class FailingPlannerService : IPlannerService
    {
        public Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            return Task.FromResult(new PlanningResult
            {
                IsSuccess = false,
                Error = "Planning failed."
            });
        }

        public Task<ExecutionResult> ExecuteAsync(PlanningResult plan, ExecutionContextModel context)
            => throw new NotSupportedException();
    }

    private sealed class FakeWorkflowTemplateService : IWorkflowTemplateService
    {
        public Task<IEnumerable<WeatherWorkflowTemplate>> GetAllAsync() => Task.FromResult<IEnumerable<WeatherWorkflowTemplate>>([]);
        public Task<WeatherWorkflowTemplate?> GetByIdAsync(string id) => Task.FromResult<WeatherWorkflowTemplate?>(null);
        public Task<WeatherWorkflowTemplate> CreateAsync(CreateWorkflowTemplateRequest request) => throw new NotSupportedException();
        public Task<WeatherWorkflowTemplate?> UpdateAsync(string id, UpdateWorkflowTemplateRequest request) => throw new NotSupportedException();
        public Task<RenderedWeatherWorkflow?> RenderAsync(string id, IReadOnlyDictionary<string, string>? parameters = null) => Task.FromResult<RenderedWeatherWorkflow?>(null);
        public Task DeleteAsync(string id) => Task.CompletedTask;
    }

    private sealed class FakeScheduledWorkflowRunner(string? artifactPath, FakeSchedulerService? scheduler = null) : IScheduledWorkflowRunner
    {
        public async Task<ExecutionResult> ExecuteAsync(ScheduledTask task, DateTime? nextRun = null)
        {
            var result = new ExecutionResult
            {
                ExecutionId = Guid.NewGuid().ToString("N"),
                StartedAt = DateTime.UtcNow.AddSeconds(-1),
                CompletedAt = DateTime.UtcNow,
                IsSuccess = true,
                StepResults =
                [
                    new StepResult
                    {
                        StepId = "step-export",
                        Description = "Export data",
                        IsSuccess = true,
                        Data = new ExportResult
                        {
                            FilePath = artifactPath ?? string.Empty,
                            Format = "csv",
                            Summary = "Exported test data."
                        }
                    }
                ]
            };

            if (scheduler != null)
            {
                var artifactBundle = string.IsNullOrWhiteSpace(artifactPath)
                    ? null
                    : new ArtifactBundle
                    {
                        BundleName = "Execution Bundle",
                        PrimaryArtifact = new ChatArtifact
                        {
                            Type = "data_csv",
                            Label = Path.GetFileName(artifactPath),
                            FilePath = artifactPath
                        }
                    };

                await scheduler.MarkTaskExecutedAsync(task.Id, nextRun, new ScheduledExecutionRecord
                {
                    ExecutionId = result.ExecutionId,
                    TaskId = task.Id,
                    Status = "completed",
                    StartedAt = result.StartedAt,
                    CompletedAt = result.CompletedAt,
                    DeliverySummary = new DeliverySummary
                    {
                        Type = "workflow_completed",
                        Title = task.Name,
                        Summary = "Execution completed."
                    },
                    ArtifactBundle = artifactBundle
                });
            }

            return result;
        }
    }

    [Fact]
    public void BuildDeliverySummaryShouldPreferReturnedRangeOverRequestedRangeForWeatherResults()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var weatherResult = new WeatherQueryResult
        {
            Success = true,
            City = "Shanghai",
            LocationName = "Shanghai",
            SourceName = "Open-Meteo",
            TimeType = WeatherTimeType.Historical,
            StartTime = new DateTime(2025, 4, 21, 0, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2026, 4, 20, 23, 0, 0, DateTimeKind.Utc),
            RequestedInterval = "hourly",
            RequestedPointCount = 8760,
            ReturnedPointCount = 672,
            RequestedElements = ["temperature"],
            ReturnedElements = ["temperature"],
            Summary = "Shanghai historical temperature result",
            RequestedRange = new WeatherRangeMetadata
            {
                StartTime = new DateTime(2025, 4, 21, 0, 0, 0, DateTimeKind.Utc),
                EndTime = new DateTime(2026, 4, 20, 23, 0, 0, DateTimeKind.Utc)
            },
            ReturnedRange = new WeatherRangeMetadata
            {
                StartTime = new DateTime(2025, 2, 1, 0, 0, 0, DateTimeKind.Utc),
                EndTime = new DateTime(2025, 2, 28, 23, 0, 0, DateTimeKind.Utc)
            },
            HourlyData =
            [
                new HourlyWeatherData
                {
                    Time = new DateTime(2025, 2, 1, 0, 0, 0, DateTimeKind.Utc),
                    Temperature = 5
                }
            ]
        };

        var executionResult = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = "step-weather-range",
                    Description = "Weather query",
                    IsSuccess = true,
                    Data = weatherResult
                }
            ]
        };

        var summary = service.BuildDeliverySummary(
            new PlanningResult { OriginalQuery = "查询上海去年2月的温度" },
            executionResult,
            [],
            deliveryDecision: null);

        Assert.NotNull(summary.TimeRange);
        Assert.Equal(new DateTime(2025, 2, 1, 0, 0, 0, DateTimeKind.Utc), summary.TimeRange!.StartTime);
        Assert.Equal(new DateTime(2025, 2, 28, 23, 0, 0, DateTimeKind.Utc), summary.TimeRange.EndTime);
    }

    private sealed class FakeSchedulerService : ISchedulerService
    {
        private readonly List<ScheduledExecutionRecord> _executionRecords = [];
        public List<ScheduledTask> Tasks { get; } = [];
        public List<ScheduledExecutionRecord> ExecutionRecords => _executionRecords;
        public ScheduledTask? TaskById { get; set; }

        public Task<IEnumerable<ScheduledTask>> GetAllTasksAsync() => Task.FromResult<IEnumerable<ScheduledTask>>(Tasks);

        public Task<ScheduledTask?> GetTaskByIdAsync(string id)
            => Task.FromResult(TaskById?.Id == id ? TaskById : Tasks.FirstOrDefault(task => task.Id == id));

        public Task<ScheduledTask> CreateTaskAsync(CreateTaskRequest request)
        {
            var task = new ScheduledTask
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = request.Name,
                SkillName = request.SkillName,
                WorkflowQuery = request.WorkflowQuery,
                WorkflowDefinition = request.WorkflowDefinition,
                CronExpression = request.CronExpression,
                DefaultParams = request.DefaultParams,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                NextRun = DateTime.UtcNow.AddDays(7)
            };

            Tasks.Add(task);
            TaskById = task;
            return Task.FromResult(task);
        }

        public Task<ScheduledTask?> UpdateTaskAsync(string id, UpdateTaskRequest request)
        {
            var task = Tasks.FirstOrDefault(item => item.Id == id);
            if (task == null)
            {
                return Task.FromResult<ScheduledTask?>(null);
            }

            if (!string.IsNullOrWhiteSpace(request.Name))
            {
                task.Name = request.Name;
            }

            if (request.SkillName != null)
            {
                task.SkillName = request.SkillName;
            }

            if (request.WorkflowQuery != null)
            {
                task.WorkflowQuery = request.WorkflowQuery;
            }

            if (request.WorkflowDefinition != null)
            {
                task.WorkflowDefinition = request.WorkflowDefinition;
            }

            if (!string.IsNullOrWhiteSpace(request.CronExpression))
            {
                task.CronExpression = request.CronExpression;
            }

            if (request.DefaultParams != null)
            {
                task.DefaultParams = request.DefaultParams;
            }

            return Task.FromResult<ScheduledTask?>(task);
        }

        public Task<ScheduledTask?> DuplicateTaskAsync(string id)
        {
            var task = Tasks.FirstOrDefault(item => item.Id == id);
            if (task == null)
            {
                return Task.FromResult<ScheduledTask?>(null);
            }

            var duplicatedTask = new ScheduledTask
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = $"{task.Name} Copy",
                SkillName = task.SkillName,
                WorkflowQuery = task.WorkflowQuery,
                WorkflowDefinition = task.WorkflowDefinition,
                CronExpression = task.CronExpression,
                DefaultParams = task.DefaultParams.ToDictionary(static entry => entry.Key, static entry => entry.Value),
                IsActive = false,
                CreatedAt = DateTime.UtcNow
            };

            Tasks.Add(duplicatedTask);
            return Task.FromResult<ScheduledTask?>(duplicatedTask);
        }

        public Task DeleteTaskAsync(string id)
        {
            Tasks.RemoveAll(task => task.Id == id);
            _executionRecords.RemoveAll(record => record.TaskId == id);
            return Task.CompletedTask;
        }

        public Task PauseTaskAsync(string id) => Task.CompletedTask;
        public Task ResumeTaskAsync(string id) => Task.CompletedTask;

        public Task<IEnumerable<ScheduledExecutionRecord>> GetExecutionRecordsAsync(string taskId)
            => Task.FromResult<IEnumerable<ScheduledExecutionRecord>>(_executionRecords.Where(record => record.TaskId == taskId).ToList());

        public Task<ScheduledExecutionRecord?> GetExecutionRecordByIdAsync(string executionId)
            => Task.FromResult(_executionRecords.FirstOrDefault(record => record.ExecutionId == executionId));

        public Task MarkTaskExecutedAsync(string id, DateTime? nextRun, ScheduledExecutionRecord? executionRecord = null)
        {
            var task = Tasks.FirstOrDefault(item => item.Id == id);
            if (task != null)
            {
                task.LastRun = DateTime.UtcNow;
                task.NextRun = nextRun;
            }

            if (executionRecord != null)
            {
                _executionRecords.Add(executionRecord);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FakeSkillLoader : ISkillLoader
    {
        public Task<IEnumerable<Skill>> LoadAllSkillsAsync() => Task.FromResult<IEnumerable<Skill>>([]);
        public Task<Skill?> GetSkillByNameAsync(string name) => Task.FromResult<Skill?>(null);
        public Task<IEnumerable<Skill>> GetRelevantSkillsAsync(string query) => Task.FromResult<IEnumerable<Skill>>([]);
        public event EventHandler<SkillChangedEventArgs>? SkillsChanged;
    }

    private sealed class FakeExecutionLogger : IExecutionLogger
    {
        public void LogDataTransfer(string executionId, string fromStep, string toStep, string dataRef) { }
        public void LogPlanning(string executionId, string query, PlanningResult result) { }
        public void LogStepResult(string executionId, string stepId, StepResult result) { }
        public void LogStepStart(string executionId, string stepId, string description) { }
    }

    private static WeatherCapabilityProvider CreateWeatherCapabilityProvider()
    {
        return new WeatherCapabilityProvider(new WeatherDataSourcesConfiguration
        {
            Sources =
            [
                new WeatherDataSourceConfig
                {
                    Name = "WeatherAPI",
                    Enabled = true,
                    SupportedTimeTypes = ["Forecast", "RealTime"],
                    SupportedElements = ["temperature", "humidity", "wind_speed", "precipitation", "pressure", "apparent_temperature", "visibility", "uv_index", "cloud_cover"],
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["temperature", "humidity", "wind_speed", "precipitation", "pressure", "apparent_temperature", "visibility", "uv_index", "cloud_cover"],
                        ["RealTime"] = ["temperature", "humidity", "wind_speed", "precipitation", "pressure", "apparent_temperature", "visibility", "uv_index", "cloud_cover"]
                    }
                }
            ]
        });
    }

    private sealed class ExportResult
    {
        public string FilePath { get; set; } = string.Empty;
        public string Format { get; set; } = "csv";
        public string Summary { get; set; } = string.Empty;
    }
}
