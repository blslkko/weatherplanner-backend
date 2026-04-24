using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public class WorkflowTemplateService : IWorkflowTemplateService
{
    private readonly ILogger<WorkflowTemplateService> _logger;
    private readonly List<WeatherWorkflowTemplate> _templates = new();
    private readonly object _lock = new();

    public WorkflowTemplateService(ILogger<WorkflowTemplateService> logger)
    {
        _logger = logger;
        SeedBuiltInTemplates();
    }

    public Task<IEnumerable<WeatherWorkflowTemplate>> GetAllAsync()
    {
        lock (_lock)
        {
            return Task.FromResult<IEnumerable<WeatherWorkflowTemplate>>(_templates.ToList());
        }
    }

    public Task<WeatherWorkflowTemplate?> GetByIdAsync(string id)
    {
        lock (_lock)
        {
            return Task.FromResult(_templates.FirstOrDefault(template => template.Id == id));
        }
    }

    public Task<WeatherWorkflowTemplate> CreateAsync(CreateWorkflowTemplateRequest request)
    {
        ValidateTemplateInput(request.Name, request.Definition);
        var normalizedParameters = NormalizeParameters(request.Definition, request.Parameters);
        var now = DateTime.UtcNow;
        var template = new WeatherWorkflowTemplate
        {
            Name = request.Name.Trim(),
            Description = request.Description.Trim(),
            Definition = request.Definition,
            Parameters = normalizedParameters,
            IsBuiltIn = false,
            CreatedAt = now,
            UpdatedAt = now
        };

        lock (_lock)
        {
            _templates.Add(template);
        }

        _logger.LogInformation("Created workflow template: {Name}", template.Name);
        return Task.FromResult(template);
    }

    public Task<WeatherWorkflowTemplate?> UpdateAsync(string id, UpdateWorkflowTemplateRequest request)
    {
        ValidateTemplateInput(request.Name, request.Definition);
        var normalizedParameters = NormalizeParameters(request.Definition, request.Parameters);

        lock (_lock)
        {
            var template = _templates.FirstOrDefault(item => item.Id == id);
            if (template == null)
            {
                return Task.FromResult<WeatherWorkflowTemplate?>(null);
            }

            template.Name = request.Name.Trim();
            template.Description = request.Description.Trim();
            template.Definition = request.Definition;
            template.Parameters = normalizedParameters;
            template.UpdatedAt = DateTime.UtcNow;

            _logger.LogInformation("Updated workflow template: {Id}", id);
            return Task.FromResult<WeatherWorkflowTemplate?>(template);
        }
    }

    public Task<RenderedWeatherWorkflow?> RenderAsync(string id, IReadOnlyDictionary<string, string>? parameters = null)
    {
        WeatherWorkflowTemplate? template;
        lock (_lock)
        {
            template = _templates.FirstOrDefault(item => item.Id == id);
        }

        if (template == null)
        {
            return Task.FromResult<RenderedWeatherWorkflow?>(null);
        }

        return Task.FromResult<RenderedWeatherWorkflow?>(
            WeatherWorkflowTemplateRenderer.Render(template.Definition, template.Parameters, parameters));
    }

    public Task DeleteAsync(string id)
    {
        lock (_lock)
        {
            _templates.RemoveAll(template => template.Id == id);
        }

        _logger.LogInformation("Deleted workflow template: {Id}", id);
        return Task.CompletedTask;
    }

    private static List<WeatherWorkflowTemplateParameter> NormalizeParameters(
        WeatherWorkflowDefinition definition,
        IEnumerable<WeatherWorkflowTemplateParameter>? requestedParameters)
    {
        var requestedByKey = (requestedParameters ?? [])
            .Where(parameter => !string.IsNullOrWhiteSpace(parameter.Key))
            .GroupBy(parameter => parameter.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);

        var discoveredKeys = WeatherWorkflowTemplateRenderer.DiscoverParameterKeys(definition);
        var normalized = new List<WeatherWorkflowTemplateParameter>();

        foreach (var key in discoveredKeys)
        {
            if (requestedByKey.TryGetValue(key, out var parameter))
            {
                normalized.Add(new WeatherWorkflowTemplateParameter
                {
                    Key = key,
                    DisplayName = string.IsNullOrWhiteSpace(parameter.DisplayName) ? key : parameter.DisplayName.Trim(),
                    Description = parameter.Description?.Trim() ?? string.Empty,
                    DefaultValue = parameter.DefaultValue?.Trim() ?? string.Empty,
                    IsRequired = parameter.IsRequired
                });
            }
            else
            {
                normalized.Add(new WeatherWorkflowTemplateParameter
                {
                    Key = key,
                    DisplayName = key,
                    IsRequired = true
                });
            }
        }

        foreach (var parameter in requestedByKey.Values.Where(parameter =>
                     discoveredKeys.All(key => !string.Equals(key, parameter.Key, StringComparison.OrdinalIgnoreCase))))
        {
            normalized.Add(new WeatherWorkflowTemplateParameter
            {
                Key = parameter.Key.Trim(),
                DisplayName = string.IsNullOrWhiteSpace(parameter.DisplayName) ? parameter.Key.Trim() : parameter.DisplayName.Trim(),
                Description = parameter.Description?.Trim() ?? string.Empty,
                DefaultValue = parameter.DefaultValue?.Trim() ?? string.Empty,
                IsRequired = parameter.IsRequired
            });
        }

        return normalized
            .OrderBy(parameter => parameter.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ValidateTemplateInput(string name, WeatherWorkflowDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Template name is required.");
        }

        if (definition.Targets.Count == 0)
        {
            throw new InvalidOperationException("Workflow template must contain at least one target.");
        }
    }

    private void SeedBuiltInTemplates()
    {
        var now = DateTime.UtcNow;
        var builtIns = new[]
        {
            new WeatherWorkflowTemplate
            {
                Name = "多城市周报模板",
                Description = "按多个城市和相对日期生成天气查询、导出与对比报告。",
                IsBuiltIn = true,
                Definition = new WeatherWorkflowDefinition
                {
                    Targets =
                    [
                        new WeatherWorkflowTarget { City = "{{city1}}", RelativeDayText = "{{day1}}" },
                        new WeatherWorkflowTarget { City = "{{city2}}", RelativeDayText = "{{day2}}" },
                        new WeatherWorkflowTarget { City = "{{city3}}", RelativeDayText = "{{day3}}" }
                    ],
                    IncludeExport = true,
                    IncludeReport = true,
                    ReportFocus = "{{focus}}"
                },
                Parameters = NormalizeParameters(
                    new WeatherWorkflowDefinition
                    {
                        Targets =
                        [
                            new WeatherWorkflowTarget { City = "{{city1}}", RelativeDayText = "{{day1}}" },
                            new WeatherWorkflowTarget { City = "{{city2}}", RelativeDayText = "{{day2}}" },
                            new WeatherWorkflowTarget { City = "{{city3}}", RelativeDayText = "{{day3}}" }
                        ],
                        IncludeExport = true,
                        IncludeReport = true,
                        ReportFocus = "{{focus}}"
                    },
                    [
                        new WeatherWorkflowTemplateParameter { Key = "city1", DisplayName = "城市 1", DefaultValue = "北京", IsRequired = true },
                        new WeatherWorkflowTemplateParameter { Key = "day1", DisplayName = "日期 1", DefaultValue = "明天", IsRequired = true },
                        new WeatherWorkflowTemplateParameter { Key = "city2", DisplayName = "城市 2", DefaultValue = "上海", IsRequired = true },
                        new WeatherWorkflowTemplateParameter { Key = "day2", DisplayName = "日期 2", DefaultValue = "后天", IsRequired = true },
                        new WeatherWorkflowTemplateParameter { Key = "city3", DisplayName = "城市 3", DefaultValue = "深圳", IsRequired = true },
                        new WeatherWorkflowTemplateParameter { Key = "day3", DisplayName = "日期 3", DefaultValue = "大后天", IsRequired = true },
                        new WeatherWorkflowTemplateParameter { Key = "focus", DisplayName = "报告重点", DefaultValue = "温度", IsRequired = false }
                    ]),
                CreatedAt = now,
                UpdatedAt = now
            },
            new WeatherWorkflowTemplate
            {
                Name = "坐标点天气模板",
                Description = "针对固定经纬度点查询指定日期天气，可直接导出。",
                IsBuiltIn = true,
                Definition = new WeatherWorkflowDefinition
                {
                    Targets =
                    [
                        new WeatherWorkflowTarget
                        {
                            LocationName = "{{location}}",
                            RelativeDayText = "{{day}}"
                        }
                    ],
                    IncludeExport = true
                },
                Parameters = NormalizeParameters(
                    new WeatherWorkflowDefinition
                    {
                        Targets =
                        [
                            new WeatherWorkflowTarget
                            {
                                LocationName = "{{location}}",
                                RelativeDayText = "{{day}}"
                            }
                        ],
                        IncludeExport = true
                    },
                    [
                        new WeatherWorkflowTemplateParameter { Key = "location", DisplayName = "地点描述", DefaultValue = "经度119.60°E,纬度39.93°N地点", IsRequired = true },
                        new WeatherWorkflowTemplateParameter { Key = "day", DisplayName = "日期", DefaultValue = "明日", IsRequired = true }
                    ]),
                CreatedAt = now,
                UpdatedAt = now
            },
            new WeatherWorkflowTemplate
            {
                Name = "城市时段精细查询模板",
                Description = "针对单城市的具体时段做小时级天气查询并生成报告。",
                IsBuiltIn = true,
                Definition = new WeatherWorkflowDefinition
                {
                    Targets =
                    [
                        new WeatherWorkflowTarget
                        {
                            City = "{{city}}",
                            TimeRangeText = "{{timeRange}}"
                        }
                    ],
                    IncludeReport = true,
                    ReportFocus = "{{focus}}"
                },
                Parameters = NormalizeParameters(
                    new WeatherWorkflowDefinition
                    {
                        Targets =
                        [
                            new WeatherWorkflowTarget
                            {
                                City = "{{city}}",
                                TimeRangeText = "{{timeRange}}"
                            }
                        ],
                        IncludeReport = true,
                        ReportFocus = "{{focus}}"
                    },
                    [
                        new WeatherWorkflowTemplateParameter { Key = "city", DisplayName = "城市", DefaultValue = "北京", IsRequired = true },
                        new WeatherWorkflowTemplateParameter { Key = "timeRange", DisplayName = "时间范围", DefaultValue = "明天中午12点到11日早上8点", IsRequired = true },
                        new WeatherWorkflowTemplateParameter { Key = "focus", DisplayName = "报告重点", DefaultValue = "风和降水", IsRequired = false }
                    ]),
                CreatedAt = now,
                UpdatedAt = now
            }
        };

        lock (_lock)
        {
            if (_templates.Count == 0)
            {
                _templates.AddRange(builtIns);
            }
        }
    }
}
