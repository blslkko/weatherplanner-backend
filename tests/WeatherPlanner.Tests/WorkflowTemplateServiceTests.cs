using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class WorkflowTemplateServiceTests
{
    [Fact]
    public async Task GetAllAsyncShouldIncludeBuiltInTemplates()
    {
        var service = new WorkflowTemplateService(NullLogger<WorkflowTemplateService>.Instance);

        var templates = (await service.GetAllAsync()).ToList();

        Assert.NotEmpty(templates);
        Assert.Contains(templates, template => template.IsBuiltIn);
        Assert.Contains(templates, template => template.Name == "多城市周报模板");
    }

    [Fact]
    public async Task CreateAsyncShouldRejectTemplateWithoutTargets()
    {
        var service = new WorkflowTemplateService(NullLogger<WorkflowTemplateService>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(new CreateWorkflowTemplateRequest
            {
                Name = "Invalid Template",
                Definition = new WeatherWorkflowDefinition()
            }));
    }

    [Fact]
    public async Task CreateAsyncShouldStoreTemplate()
    {
        var service = new WorkflowTemplateService(NullLogger<WorkflowTemplateService>.Instance);

        var template = await service.CreateAsync(new CreateWorkflowTemplateRequest
        {
            Name = "Coordinate Workflow",
            Description = "按坐标查询并导出",
            Definition = new WeatherWorkflowDefinition
            {
                Targets =
                [
                    new WeatherWorkflowTarget
                    {
                        Latitude = 39.93,
                        Longitude = 119.60,
                        RelativeDayText = "明日"
                    }
                ],
                IncludeExport = true
            }
        });

        var allTemplates = await service.GetAllAsync();

        Assert.Contains(allTemplates, item => item.Id == template.Id);
        Assert.Equal("Coordinate Workflow", template.Name);
        Assert.True(template.Definition.IncludeExport);
    }

    [Fact]
    public async Task RenderAsyncShouldReplaceTemplateParameters()
    {
        var service = new WorkflowTemplateService(NullLogger<WorkflowTemplateService>.Instance);
        var template = await service.CreateAsync(new CreateWorkflowTemplateRequest
        {
            Name = "Parameterized Coordinate Workflow",
            Parameters =
            [
                new WeatherWorkflowTemplateParameter
                {
                    Key = "city",
                    DisplayName = "城市",
                    IsRequired = true
                },
                new WeatherWorkflowTemplateParameter
                {
                    Key = "day",
                    DisplayName = "日期",
                    DefaultValue = "后天",
                    IsRequired = true
                },
                new WeatherWorkflowTemplateParameter
                {
                    Key = "focus",
                    DisplayName = "关注要素",
                    DefaultValue = "降水",
                    IsRequired = false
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
                IncludeReport = true,
                ReportFocus = "{{focus}}"
            }
        });

        var rendered = await service.RenderAsync(template.Id, new Dictionary<string, string>
        {
            ["city"] = "上海"
        });

        Assert.NotNull(rendered);
        Assert.Equal("上海", rendered!.Definition.Targets[0].City);
        Assert.Equal("后天", rendered.Definition.Targets[0].RelativeDayText);
        Assert.Contains("上海", rendered.Query);
        Assert.Contains("降水变化", rendered.Query);
        Assert.True(rendered.IsValid);
        Assert.Empty(rendered.MissingParameters);
    }

    [Fact]
    public async Task RenderAsyncShouldReportMissingRequiredParameters()
    {
        var service = new WorkflowTemplateService(NullLogger<WorkflowTemplateService>.Instance);
        var template = await service.CreateAsync(new CreateWorkflowTemplateRequest
        {
            Name = "Missing Params Workflow",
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

        var rendered = await service.RenderAsync(template.Id);

        Assert.NotNull(rendered);
        Assert.False(rendered!.IsValid);
        Assert.Contains("city", rendered.MissingParameters);
    }

    [Fact]
    public async Task UpdateAsyncShouldRefreshDefinitionAndParameters()
    {
        var service = new WorkflowTemplateService(NullLogger<WorkflowTemplateService>.Instance);
        var template = await service.CreateAsync(new CreateWorkflowTemplateRequest
        {
            Name = "Original Template",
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

        var updated = await service.UpdateAsync(template.Id, new UpdateWorkflowTemplateRequest
        {
            Name = "Updated Template",
            Description = "更新后的模板",
            Parameters =
            [
                new WeatherWorkflowTemplateParameter
                {
                    Key = "location",
                    DisplayName = "地点",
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
                        City = "{{location}}",
                        RelativeDayText = "后天"
                    }
                ],
                IncludeReport = true
            }
        });

        Assert.NotNull(updated);
        Assert.Equal("Updated Template", updated!.Name);
        Assert.True(updated.Definition.IncludeReport);
        Assert.Single(updated.Parameters);
        Assert.Equal("location", updated.Parameters[0].Key);
        Assert.True(updated.UpdatedAt >= updated.CreatedAt);
    }
}
