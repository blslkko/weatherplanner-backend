using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Api.Controllers;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class SchedulerApiTests
{
    [Fact]
    public async Task CreateWorkflowTaskShouldCreateScheduledWorkflow()
    {
        var schedulerService = new FakeSchedulerService();
        var controller = CreateController(
            schedulerService,
            new FakeWorkflowTemplateService());

        var actionResult = await controller.CreateWorkflowTask(new CreateWorkflowTaskRequest
        {
            Name = "Weekly Weather Report",
            WorkflowQuery = "每周一查询北京、上海、深圳天气并导出报告",
            CronExpression = "0 0 9 ? * MON"
        });

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var task = Assert.IsType<ScheduledTask>(okResult.Value);

        Assert.Equal("Weekly Weather Report", task.Name);
        Assert.Equal("每周一查询北京、上海、深圳天气并导出报告", task.WorkflowQuery);
        Assert.True(string.IsNullOrWhiteSpace(task.SkillName));
        Assert.Single(schedulerService.CreatedRequests);
        Assert.Equal(task.WorkflowQuery, schedulerService.CreatedRequests[0].WorkflowQuery);
    }

    [Fact]
    public async Task CreateWorkflowTaskShouldRejectMissingWorkflowQuery()
    {
        var controller = CreateController(
            new FakeSchedulerService(),
            new FakeWorkflowTemplateService());

        var actionResult = await controller.CreateWorkflowTask(new CreateWorkflowTaskRequest
        {
            Name = "Invalid Workflow",
            WorkflowQuery = "",
            CronExpression = "0 0 9 ? * MON"
        });

        var badRequest = Assert.IsType<BadRequestObjectResult>(actionResult);
        Assert.Contains("WorkflowQuery", badRequest.Value?.ToString());
    }

    [Fact]
    public async Task CreateWorkflowTaskShouldAcceptStructuredWorkflowDefinition()
    {
        var schedulerService = new FakeSchedulerService();
        var controller = CreateController(
            schedulerService,
            new FakeWorkflowTemplateService());

        var actionResult = await controller.CreateWorkflowTask(new CreateWorkflowTaskRequest
        {
            Name = "Structured Workflow",
            WorkflowDefinition = new WeatherWorkflowDefinition
            {
                Targets =
                [
                    new WeatherWorkflowTarget
                    {
                        City = "北京",
                        RelativeDayText = "明天"
                    }
                ],
                IncludeReport = true
            },
            CronExpression = "0 0 9 ? * MON"
        });

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var task = Assert.IsType<ScheduledTask>(okResult.Value);

        Assert.NotNull(task.WorkflowDefinition);
        Assert.Equal("北京", task.WorkflowDefinition!.Targets[0].City);
        Assert.Contains("北京", task.WorkflowQuery);
        Assert.Single(schedulerService.CreatedRequests);
        Assert.NotNull(schedulerService.CreatedRequests[0].WorkflowDefinition);
    }

    [Fact]
    public async Task CreateWorkflowTaskShouldResolveTemplateId()
    {
        var schedulerService = new FakeSchedulerService();
        var workflowTemplateService = new FakeWorkflowTemplateService();
        var template = await workflowTemplateService.CreateAsync(new CreateWorkflowTemplateRequest
        {
            Name = "Weekly Template",
            Parameters =
            [
                new WeatherWorkflowTemplateParameter
                {
                    Key = "city",
                    DefaultValue = "深圳",
                    IsRequired = true
                },
                new WeatherWorkflowTemplateParameter
                {
                    Key = "day",
                    DefaultValue = "大后天",
                    IsRequired = true
                }
            ],
            Definition = new WeatherWorkflowDefinition
            {
                Targets =
                [
                    new WeatherWorkflowTarget
                    {
                        City = "{{city}}",
                        RelativeDayText = "{{day}}"
                    }
                ],
                IncludeExport = true
            }
        });

        var controller = CreateController(
            schedulerService,
            workflowTemplateService);

        var actionResult = await controller.CreateWorkflowTask(new CreateWorkflowTaskRequest
        {
            Name = "From Template",
            WorkflowTemplateId = template.Id,
            TemplateParameters = new Dictionary<string, string>
            {
                ["city"] = "深圳",
                ["day"] = "大后天"
            },
            CronExpression = "0 0 9 ? * MON"
        });

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var task = Assert.IsType<ScheduledTask>(okResult.Value);

        Assert.NotNull(task.WorkflowDefinition);
        Assert.Equal("深圳", task.WorkflowDefinition!.Targets[0].City);
        Assert.Contains("深圳", task.WorkflowQuery);
        Assert.Contains("大后天", task.WorkflowQuery);
    }

    [Fact]
    public async Task CreateWorkflowTaskShouldRejectMissingTemplateParameters()
    {
        var schedulerService = new FakeSchedulerService();
        var workflowTemplateService = new FakeWorkflowTemplateService();
        var template = await workflowTemplateService.CreateAsync(new CreateWorkflowTemplateRequest
        {
            Name = "Required Params Template",
            Parameters =
            [
                new WeatherWorkflowTemplateParameter
                {
                    Key = "city",
                    IsRequired = true
                }
            ],
            Definition = new WeatherWorkflowDefinition
            {
                Targets =
                [
                    new WeatherWorkflowTarget
                    {
                        City = "{{city}}",
                        RelativeDayText = "明天"
                    }
                ]
            }
        });

        var controller = CreateController(
            schedulerService,
            workflowTemplateService);

        var actionResult = await controller.CreateWorkflowTask(new CreateWorkflowTaskRequest
        {
            Name = "Incomplete Template Task",
            WorkflowTemplateId = template.Id,
            CronExpression = "0 0 9 ? * MON"
        });

        var badRequest = Assert.IsType<BadRequestObjectResult>(actionResult);
        Assert.Contains("missingParameters", badRequest.Value?.ToString());
    }

    [Fact]
    public async Task RunTaskNowShouldExecuteScheduledWorkflowAndWriteOutputFile()
    {
        var schedulerService = new FakeSchedulerService
        {
            TaskById = new ScheduledTask
            {
                Id = "task-run-now",
                Name = "Run Now Task",
                WorkflowQuery = "查询北京明天的天气"
            }
        };
        var runner = new FakeScheduledWorkflowRunner();
        var controller = CreateController(
            schedulerService,
            new FakeWorkflowTemplateService());

        var outputPath = Path.Combine(Path.GetTempPath(), $"weatherplanner-run-now-{Guid.NewGuid():N}.json");

        try
        {
            var actionResult = await controller.RunTaskNow("task-run-now", new RunScheduledTaskRequest
            {
                OutputFilePath = outputPath
            }, runner);

            var okResult = Assert.IsType<OkObjectResult>(actionResult);
            var payload = okResult.Value?.ToString();

            Assert.True(runner.WasExecuted);
            Assert.True(File.Exists(outputPath));
            Assert.Contains("outputFilePath", payload);
        }
        finally
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }
        }
    }

    [Fact]
    public async Task UpdateTaskShouldReturnUpdatedScheduledTask()
    {
        var schedulerService = new FakeSchedulerService
        {
            TaskById = new ScheduledTask
            {
                Id = "task-update",
                Name = "Old Task",
                WorkflowQuery = "查询北京明日天气",
                CronExpression = "0 0 8 * * ?",
                IsActive = true
            }
        };
        var controller = CreateController(
            schedulerService,
            new FakeWorkflowTemplateService());

        var actionResult = await controller.UpdateTask("task-update", new UpdateTaskRequest
        {
            Name = "Updated Task",
            CronExpression = "0 0 20 * * ?"
        });

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var task = Assert.IsType<ScheduledTask>(okResult.Value);

        Assert.Equal("Updated Task", task.Name);
        Assert.Equal("0 0 20 * * ?", task.CronExpression);
    }

    [Fact]
    public async Task DuplicateTaskShouldReturnPausedCopy()
    {
        var schedulerService = new FakeSchedulerService
        {
            TaskById = new ScheduledTask
            {
                Id = "task-duplicate",
                Name = "Delivery Decision Task",
                WorkflowQuery = "鏌ヨ鍖椾含鏄庢棩澶╂皵",
                CronExpression = "0 0 8 * * ?",
                DefaultParams = new Dictionary<string, object>
                {
                    ["unitSystem"] = "metric"
                },
                IsActive = true,
                NextRun = DateTime.UtcNow.AddDays(1)
            }
        };
        var controller = CreateController(
            schedulerService,
            new FakeWorkflowTemplateService());

        var actionResult = await controller.DuplicateTask("task-duplicate");

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var task = Assert.IsType<ScheduledTask>(okResult.Value);

        Assert.Equal("Delivery Decision Task Copy", task.Name);
        Assert.False(task.IsActive);
        Assert.Null(task.NextRun);
        Assert.Equal("metric", task.DefaultParams["unitSystem"]);
    }

    private static SchedulerController CreateController(
        ISchedulerService schedulerService,
        IWorkflowTemplateService workflowTemplateService)
    {
        return new SchedulerController(
            schedulerService,
            workflowTemplateService,
            new ResultDeliveryService(),
            NullLogger<SchedulerController>.Instance);
    }

    private sealed class FakeSchedulerService : ISchedulerService
    {
        public List<CreateTaskRequest> CreatedRequests { get; } = [];
        public ScheduledTask? TaskById { get; set; }
        public List<ScheduledExecutionRecord> ExecutionRecords { get; } = [];

        public Task<IEnumerable<ScheduledTask>> GetAllTasksAsync()
            => Task.FromResult<IEnumerable<ScheduledTask>>(TaskById == null ? [] : [TaskById]);

        public Task<ScheduledTask?> GetTaskByIdAsync(string id)
            => Task.FromResult(TaskById?.Id == id ? TaskById : null);

        public Task<ScheduledTask> CreateTaskAsync(CreateTaskRequest request)
        {
            CreatedRequests.Add(request);

            var workflowQuery = request.WorkflowQuery;
            if (string.IsNullOrWhiteSpace(workflowQuery) && request.WorkflowDefinition != null)
            {
                workflowQuery = WeatherWorkflowQueryBuilder.BuildQuery(request.WorkflowDefinition);
            }

            var task = new ScheduledTask
            {
                Id = TaskById?.Id ?? Guid.NewGuid().ToString(),
                Name = request.Name,
                SkillName = request.SkillName,
                WorkflowQuery = workflowQuery,
                WorkflowDefinition = request.WorkflowDefinition,
                CronExpression = request.CronExpression,
                DefaultParams = request.DefaultParams,
                IsActive = true,
                NextRun = DateTime.UtcNow.AddDays(7)
            };

            TaskById = task;
            return Task.FromResult(task);
        }

        public Task<ScheduledTask?> UpdateTaskAsync(string id, UpdateTaskRequest request)
        {
            if (TaskById?.Id != id)
            {
                return Task.FromResult<ScheduledTask?>(null);
            }

            if (!string.IsNullOrWhiteSpace(request.Name))
            {
                TaskById.Name = request.Name;
            }

            if (request.SkillName != null)
            {
                TaskById.SkillName = request.SkillName;
            }

            if (request.WorkflowQuery != null)
            {
                TaskById.WorkflowQuery = request.WorkflowQuery;
            }

            if (request.WorkflowDefinition != null)
            {
                TaskById.WorkflowDefinition = request.WorkflowDefinition;
            }

            if (!string.IsNullOrWhiteSpace(request.CronExpression))
            {
                TaskById.CronExpression = request.CronExpression;
            }

            if (request.DefaultParams != null)
            {
                TaskById.DefaultParams = request.DefaultParams;
            }

            return Task.FromResult<ScheduledTask?>(TaskById);
        }

        public Task<ScheduledTask?> DuplicateTaskAsync(string id)
        {
            if (TaskById?.Id != id)
            {
                return Task.FromResult<ScheduledTask?>(null);
            }

            var duplicatedTask = new ScheduledTask
            {
                Id = $"{id}-copy",
                Name = $"{TaskById.Name} Copy",
                SkillName = TaskById.SkillName,
                WorkflowQuery = TaskById.WorkflowQuery,
                WorkflowDefinition = TaskById.WorkflowDefinition,
                CronExpression = TaskById.CronExpression,
                DefaultParams = TaskById.DefaultParams.ToDictionary(
                    static entry => entry.Key,
                    static entry => entry.Value),
                IsActive = false,
                NextRun = null
            };

            TaskById = duplicatedTask;
            return Task.FromResult<ScheduledTask?>(duplicatedTask);
        }

        public Task DeleteTaskAsync(string id) => Task.CompletedTask;

        public Task PauseTaskAsync(string id) => Task.CompletedTask;

        public Task ResumeTaskAsync(string id) => Task.CompletedTask;

        public Task<IEnumerable<ScheduledExecutionRecord>> GetExecutionRecordsAsync(string taskId)
            => Task.FromResult<IEnumerable<ScheduledExecutionRecord>>(
                ExecutionRecords.Where(record => record.TaskId == taskId).ToList());

        public Task<ScheduledExecutionRecord?> GetExecutionRecordByIdAsync(string executionId)
            => Task.FromResult(ExecutionRecords.FirstOrDefault(record => record.ExecutionId == executionId));

        public Task MarkTaskExecutedAsync(string id, DateTime? nextRun, ScheduledExecutionRecord? executionRecord = null)
        {
            if (executionRecord != null)
            {
                ExecutionRecords.Add(executionRecord);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FakeWorkflowTemplateService : IWorkflowTemplateService
    {
        private readonly List<WeatherWorkflowTemplate> _templates = [];

        public Task<IEnumerable<WeatherWorkflowTemplate>> GetAllAsync()
            => Task.FromResult<IEnumerable<WeatherWorkflowTemplate>>(_templates);

        public Task<WeatherWorkflowTemplate?> GetByIdAsync(string id)
            => Task.FromResult(_templates.FirstOrDefault(template => template.Id == id));

        public Task<WeatherWorkflowTemplate> CreateAsync(CreateWorkflowTemplateRequest request)
        {
            var template = new WeatherWorkflowTemplate
            {
                Name = request.Name,
                Description = request.Description,
                Definition = request.Definition,
                Parameters = request.Parameters
            };

            _templates.Add(template);
            return Task.FromResult(template);
        }

        public Task<WeatherWorkflowTemplate?> UpdateAsync(string id, UpdateWorkflowTemplateRequest request)
        {
            var template = _templates.FirstOrDefault(item => item.Id == id);
            if (template == null)
            {
                return Task.FromResult<WeatherWorkflowTemplate?>(null);
            }

            template.Name = request.Name;
            template.Description = request.Description;
            template.Definition = request.Definition;
            template.Parameters = request.Parameters;
            template.UpdatedAt = DateTime.UtcNow;
            return Task.FromResult<WeatherWorkflowTemplate?>(template);
        }

        public Task<RenderedWeatherWorkflow?> RenderAsync(string id, IReadOnlyDictionary<string, string>? parameters = null)
        {
            var template = _templates.FirstOrDefault(item => item.Id == id);
            if (template == null)
            {
                return Task.FromResult<RenderedWeatherWorkflow?>(null);
            }

            return Task.FromResult<RenderedWeatherWorkflow?>(
                WeatherWorkflowTemplateRenderer.Render(template.Definition, template.Parameters, parameters));
        }

        public Task DeleteAsync(string id)
        {
            _templates.RemoveAll(template => template.Id == id);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeScheduledWorkflowRunner : IScheduledWorkflowRunner
    {
        public bool WasExecuted { get; private set; }

        public Task<ExecutionResult> ExecuteAsync(ScheduledTask task, DateTime? nextRun = null)
        {
            WasExecuted = true;
            return Task.FromResult(new ExecutionResult
            {
                IsSuccess = true,
                StepResults =
                [
                    new StepResult
                    {
                        IsSuccess = true,
                        Description = "查询天气数据"
                    }
                ]
            });
        }
    }
}
