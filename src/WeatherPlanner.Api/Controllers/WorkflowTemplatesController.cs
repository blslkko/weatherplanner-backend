using Microsoft.AspNetCore.Mvc;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class WorkflowTemplatesController : ControllerBase
{
    private readonly IWorkflowTemplateService _workflowTemplateService;
    private readonly ISchedulerService _schedulerService;
    private readonly ILogger<WorkflowTemplatesController> _logger;

    public WorkflowTemplatesController(
        IWorkflowTemplateService workflowTemplateService,
        ISchedulerService schedulerService,
        ILogger<WorkflowTemplatesController> logger)
    {
        _workflowTemplateService = workflowTemplateService;
        _schedulerService = schedulerService;
        _logger = logger;
    }

    [HttpGet("list")]
    public async Task<IActionResult> ListTemplates()
    {
        var templates = await _workflowTemplateService.GetAllAsync();
        var items = templates.Select(template =>
        {
            var rendered = WeatherWorkflowTemplateRenderer.Render(template.Definition, template.Parameters);
            return new WeatherWorkflowTemplateListItem
            {
                Id = template.Id,
                Name = template.Name,
                Description = template.Description,
                IsBuiltIn = template.IsBuiltIn,
                ParameterCount = template.Parameters.Count,
                ExampleQuery = rendered.Query
            };
        });

        return Ok(items);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetTemplate(string id)
    {
        var template = await _workflowTemplateService.GetByIdAsync(id);
        if (template == null)
        {
            return NotFound(new { error = "Workflow template not found." });
        }

        return Ok(template);
    }

    [HttpPost("create")]
    public async Task<IActionResult> CreateTemplate([FromBody] CreateWorkflowTemplateRequest request)
    {
        try
        {
            var template = await _workflowTemplateService.CreateAsync(request);
            return Ok(template);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating workflow template");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateTemplate(string id, [FromBody] UpdateWorkflowTemplateRequest request)
    {
        try
        {
            var template = await _workflowTemplateService.UpdateAsync(id, request);
            if (template == null)
            {
                return NotFound(new { error = "Workflow template not found." });
            }

            return Ok(template);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating workflow template {Id}", id);
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("from-task/{taskId}")]
    public async Task<IActionResult> CreateTemplateFromTask(string taskId, [FromBody] CreateTemplateFromTaskRequest? request)
    {
        var task = await _schedulerService.GetTaskByIdAsync(taskId);
        if (task == null)
        {
            return NotFound(new { error = "Scheduled task not found." });
        }

        if (task.WorkflowDefinition == null)
        {
            return BadRequest(new { error = "Scheduled task does not contain a reusable workflow definition." });
        }

        try
        {
            var template = await _workflowTemplateService.CreateAsync(new CreateWorkflowTemplateRequest
            {
                Name = string.IsNullOrWhiteSpace(request?.Name) ? $"{task.Name} Template" : request!.Name,
                Description = string.IsNullOrWhiteSpace(request?.Description)
                    ? $"Generated from scheduled task {task.Name}"
                    : request!.Description,
                Definition = task.WorkflowDefinition,
                Parameters = request?.Parameters ?? []
            });

            return Ok(template);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating workflow template from scheduled task {TaskId}", taskId);
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("{id}/render")]
    public async Task<IActionResult> RenderTemplate(string id, [FromBody] RenderWorkflowTemplateRequest? request)
    {
        var rendered = await _workflowTemplateService.RenderAsync(
            id,
            request?.Parameters ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        if (rendered == null)
        {
            return NotFound(new { error = "Workflow template not found." });
        }

        return Ok(rendered);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteTemplate(string id)
    {
        await _workflowTemplateService.DeleteAsync(id);
        return NoContent();
    }
}

public class RenderWorkflowTemplateRequest
{
    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class CreateTemplateFromTaskRequest
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<WeatherWorkflowTemplateParameter> Parameters { get; set; } = new();
}
