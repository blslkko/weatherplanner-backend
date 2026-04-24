using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Api.Controllers;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Tests;

public class WorkflowTemplateApiTests
{
    [Fact]
    public async Task CreateTemplateShouldPersistTemplate()
    {
        var service = new FakeWorkflowTemplateService();
        var controller = new WorkflowTemplatesController(
            service,
            new FakeSchedulerService(),
            NullLogger<WorkflowTemplatesController>.Instance);

        var actionResult = await controller.CreateTemplate(new CreateWorkflowTemplateRequest
        {
            Name = "Multi City Weekly Report",
            Description = "每周一生成多城市天气报告",
            Definition = new WeatherWorkflowDefinition
            {
                Targets =
                [
                    new WeatherWorkflowTarget
                    {
                        City = "北京",
                        RelativeDayText = "明天"
                    },
                    new WeatherWorkflowTarget
                    {
                        City = "上海",
                        RelativeDayText = "后天"
                    }
                ],
                IncludeExport = true,
                IncludeReport = true
            }
        });

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var template = Assert.IsType<WeatherWorkflowTemplate>(okResult.Value);

        Assert.Equal("Multi City Weekly Report", template.Name);
        Assert.Equal(2, template.Definition.Targets.Count);
        Assert.Single(service.CreatedTemplates);
    }

    [Fact]
    public async Task GetTemplateShouldReturnNotFoundWhenMissing()
    {
        var controller = new WorkflowTemplatesController(
            new FakeWorkflowTemplateService(),
            new FakeSchedulerService(),
            NullLogger<WorkflowTemplatesController>.Instance);

        var actionResult = await controller.GetTemplate("missing-id");

        Assert.IsType<NotFoundObjectResult>(actionResult);
    }

    [Fact]
    public async Task ListTemplatesShouldReturnExampleQueries()
    {
        var service = new FakeWorkflowTemplateService();
        await service.CreateAsync(new CreateWorkflowTemplateRequest
        {
            Name = "List Template",
            Description = "用于测试列表",
            Parameters =
            [
                new WeatherWorkflowTemplateParameter
                {
                    Key = "city",
                    DefaultValue = "北京",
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

        var controller = new WorkflowTemplatesController(
            service,
            new FakeSchedulerService(),
            NullLogger<WorkflowTemplatesController>.Instance);

        var actionResult = await controller.ListTemplates();

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var items = Assert.IsAssignableFrom<IEnumerable<WeatherWorkflowTemplateListItem>>(okResult.Value).ToList();

        Assert.Single(items);
        Assert.Equal("List Template", items[0].Name);
        Assert.Contains("查询北京明天的天气", items[0].ExampleQuery);
    }

    [Fact]
    public async Task RenderTemplateShouldApplyParameters()
    {
        var service = new FakeWorkflowTemplateService();
        var template = await service.CreateAsync(new CreateWorkflowTemplateRequest
        {
            Name = "Parameterized Template",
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
                IncludeReport = true,
                ReportFocus = "{{focus}}"
            }
        });

        var controller = new WorkflowTemplatesController(
            service,
            new FakeSchedulerService(),
            NullLogger<WorkflowTemplatesController>.Instance);

        var actionResult = await controller.RenderTemplate(template.Id, new RenderWorkflowTemplateRequest
        {
            Parameters = new Dictionary<string, string>
            {
                ["city"] = "北京",
                ["day"] = "明天",
                ["focus"] = "温度"
            }
        });

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var rendered = Assert.IsType<RenderedWeatherWorkflow>(okResult.Value);

        Assert.Equal("北京", rendered.Definition.Targets[0].City);
        Assert.Equal("明天", rendered.Definition.Targets[0].RelativeDayText);
        Assert.Contains("查询北京明天的天气", rendered.Query);
        Assert.Contains("温度变化", rendered.Query);
        Assert.True(rendered.IsValid);
    }

    [Fact]
    public async Task RenderTemplateShouldReturnMissingParametersWhenRequiredInputsAbsent()
    {
        var service = new FakeWorkflowTemplateService();
        var template = await service.CreateAsync(new CreateWorkflowTemplateRequest
        {
            Name = "Missing Params Template",
            Parameters =
            [
                new WeatherWorkflowTemplateParameter
                {
                    Key = "city",
                    DisplayName = "城市",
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

        var controller = new WorkflowTemplatesController(
            service,
            new FakeSchedulerService(),
            NullLogger<WorkflowTemplatesController>.Instance);

        var actionResult = await controller.RenderTemplate(template.Id, new RenderWorkflowTemplateRequest());

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var rendered = Assert.IsType<RenderedWeatherWorkflow>(okResult.Value);

        Assert.False(rendered.IsValid);
        Assert.Contains("city", rendered.MissingParameters);
    }

    [Fact]
    public async Task UpdateTemplateShouldPersistChanges()
    {
        var service = new FakeWorkflowTemplateService();
        var template = await service.CreateAsync(new CreateWorkflowTemplateRequest
        {
            Name = "Template To Update",
            Definition = new WeatherWorkflowDefinition
            {
                Targets =
                [
                    new WeatherWorkflowTarget
                    {
                        City = "北京",
                        RelativeDayText = "明天"
                    }
                ]
            }
        });

        var controller = new WorkflowTemplatesController(
            service,
            new FakeSchedulerService(),
            NullLogger<WorkflowTemplatesController>.Instance);

        var actionResult = await controller.UpdateTemplate(template.Id, new UpdateWorkflowTemplateRequest
        {
            Name = "Updated API Template",
            Description = "用于校验更新接口",
            Parameters =
            [
                new WeatherWorkflowTemplateParameter
                {
                    Key = "city",
                    DisplayName = "城市",
                    DefaultValue = "上海",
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
                        RelativeDayText = "后天"
                    }
                ],
                IncludeExport = true
            }
        });

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var updated = Assert.IsType<WeatherWorkflowTemplate>(okResult.Value);

        Assert.Equal("Updated API Template", updated.Name);
        Assert.True(updated.Definition.IncludeExport);
        Assert.Single(updated.Parameters);
    }

    [Fact]
    public async Task UpdateTemplateShouldReturnNotFoundWhenMissing()
    {
        var controller = new WorkflowTemplatesController(
            new FakeWorkflowTemplateService(),
            new FakeSchedulerService(),
            NullLogger<WorkflowTemplatesController>.Instance);

        var actionResult = await controller.UpdateTemplate("missing-id", new UpdateWorkflowTemplateRequest
        {
            Name = "Missing Template",
            Definition = new WeatherWorkflowDefinition
            {
                Targets =
                [
                    new WeatherWorkflowTarget
                    {
                        City = "北京",
                        RelativeDayText = "明天"
                    }
                ]
            }
        });

        Assert.IsType<NotFoundObjectResult>(actionResult);
    }

    [Fact]
    public async Task CreateTemplateFromTaskShouldCreateTemplateFromStructuredTask()
    {
        var templateService = new FakeWorkflowTemplateService();
        var schedulerService = new FakeSchedulerService
        {
            TaskById = new ScheduledTask
            {
                Id = "task-1",
                Name = "Weekly Multi City Workflow",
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
                }
            }
        };

        var controller = new WorkflowTemplatesController(
            templateService,
            schedulerService,
            NullLogger<WorkflowTemplatesController>.Instance);

        var actionResult = await controller.CreateTemplateFromTask("task-1", new CreateTemplateFromTaskRequest
        {
            Name = "Saved From Task",
            Description = "从现有定时任务保存",
            Parameters =
            [
                new WeatherWorkflowTemplateParameter
                {
                    Key = "city",
                    DisplayName = "城市",
                    DefaultValue = "北京",
                    IsRequired = true
                }
            ]
        });

        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var template = Assert.IsType<WeatherWorkflowTemplate>(okResult.Value);

        Assert.Equal("Saved From Task", template.Name);
        Assert.True(template.Definition.IncludeReport);
        Assert.Single(templateService.CreatedTemplates);
        Assert.Single(template.Parameters);
    }

    [Fact]
    public async Task CreateTemplateFromTaskShouldRejectTaskWithoutWorkflowDefinition()
    {
        var controller = new WorkflowTemplatesController(
            new FakeWorkflowTemplateService(),
            new FakeSchedulerService
            {
                TaskById = new ScheduledTask
                {
                    Id = "task-2",
                    Name = "Query Only Task",
                    WorkflowQuery = "查询北京明天的天气"
                }
            },
            NullLogger<WorkflowTemplatesController>.Instance);

        var actionResult = await controller.CreateTemplateFromTask("task-2", new CreateTemplateFromTaskRequest());

        Assert.IsType<BadRequestObjectResult>(actionResult);
    }

    private sealed class FakeWorkflowTemplateService : IWorkflowTemplateService
    {
        public List<WeatherWorkflowTemplate> CreatedTemplates { get; } = [];

        public Task<IEnumerable<WeatherWorkflowTemplate>> GetAllAsync()
            => Task.FromResult<IEnumerable<WeatherWorkflowTemplate>>(CreatedTemplates);

        public Task<WeatherWorkflowTemplate?> GetByIdAsync(string id)
            => Task.FromResult(CreatedTemplates.FirstOrDefault(template => template.Id == id));

        public Task<WeatherWorkflowTemplate> CreateAsync(CreateWorkflowTemplateRequest request)
        {
            var template = new WeatherWorkflowTemplate
            {
                Name = request.Name,
                Description = request.Description,
                Definition = request.Definition,
                Parameters = request.Parameters
            };

            CreatedTemplates.Add(template);
            return Task.FromResult(template);
        }

        public Task<WeatherWorkflowTemplate?> UpdateAsync(string id, UpdateWorkflowTemplateRequest request)
        {
            var template = CreatedTemplates.FirstOrDefault(item => item.Id == id);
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
            var template = CreatedTemplates.FirstOrDefault(item => item.Id == id);
            if (template == null)
            {
                return Task.FromResult<RenderedWeatherWorkflow?>(null);
            }

            return Task.FromResult<RenderedWeatherWorkflow?>(
                WeatherWorkflowTemplateRenderer.Render(template.Definition, template.Parameters, parameters));
        }

        public Task DeleteAsync(string id)
        {
            CreatedTemplates.RemoveAll(template => template.Id == id);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSchedulerService : ISchedulerService
    {
        public ScheduledTask? TaskById { get; set; }
        public List<ScheduledExecutionRecord> ExecutionRecords { get; } = [];

        public Task<IEnumerable<ScheduledTask>> GetAllTasksAsync()
            => Task.FromResult<IEnumerable<ScheduledTask>>(TaskById == null ? [] : [TaskById]);

        public Task<ScheduledTask?> GetTaskByIdAsync(string id)
            => Task.FromResult(TaskById?.Id == id ? TaskById : null);

        public Task<ScheduledTask> CreateTaskAsync(CreateTaskRequest request)
            => throw new NotSupportedException();

        public Task<ScheduledTask?> UpdateTaskAsync(string id, UpdateTaskRequest request)
            => throw new NotSupportedException();

        public Task<ScheduledTask?> DuplicateTaskAsync(string id)
            => throw new NotSupportedException();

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
}
