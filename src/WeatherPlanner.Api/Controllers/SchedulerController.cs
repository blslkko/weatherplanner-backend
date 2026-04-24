using Microsoft.AspNetCore.Mvc;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SchedulerController : ControllerBase
{
    private readonly ISchedulerService _schedulerService;
    private readonly IWorkflowTemplateService _workflowTemplateService;
    private readonly IResultDeliveryService _resultDeliveryService;
    private readonly ILogger<SchedulerController> _logger;

    public SchedulerController(
        ISchedulerService schedulerService,
        IWorkflowTemplateService workflowTemplateService,
        IResultDeliveryService resultDeliveryService,
        ILogger<SchedulerController> logger)
    {
        _schedulerService = schedulerService;
        _workflowTemplateService = workflowTemplateService;
        _resultDeliveryService = resultDeliveryService;
        _logger = logger;
    }

    [HttpGet("list")]
    public async Task<IActionResult> ListTasks()
    {
        var tasks = await _schedulerService.GetAllTasksAsync();
        var taskSummaries = new List<ScheduledTaskSummary>();
        foreach (var task in tasks)
        {
            var latestRecord = await GetLatestExecutionRecordAsync(task.Id);
            taskSummaries.Add(_resultDeliveryService.BuildScheduledTaskSummary(task, latestRecord));
        }

        return Ok(new
        {
            tasks,
            summaries = taskSummaries
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetTaskDetail(string id)
    {
        var task = await _schedulerService.GetTaskByIdAsync(id);
        if (task == null)
        {
            return NotFound(new { error = "Scheduled task not found." });
        }

        var executionRecords = (await _schedulerService.GetExecutionRecordsAsync(task.Id))
            .OrderByDescending(static record => record.CompletedAt)
            .ToList();
        var latestRecord = executionRecords.FirstOrDefault();
        var summary = _resultDeliveryService.BuildScheduledTaskSummary(task, latestRecord);

        return Ok(new
        {
            message = BuildTaskDetailMessage(summary),
            task,
            summary,
            latestExecution = summary.LatestExecution,
            recentExecutions = executionRecords.Take(10)
        });
    }

    [HttpGet("{id}/executions")]
    public async Task<IActionResult> ListExecutionRecords(string id)
    {
        var records = await _schedulerService.GetExecutionRecordsAsync(id);
        return Ok(records);
    }

    [HttpGet("{id}/latest-execution")]
    public async Task<IActionResult> GetLatestExecution(string id)
    {
        var task = await _schedulerService.GetTaskByIdAsync(id);
        if (task == null)
        {
            return NotFound(new { error = "Scheduled task not found." });
        }

        var latestRecord = await GetLatestExecutionRecordAsync(task.Id);
        var summary = _resultDeliveryService.BuildScheduledTaskSummary(task, latestRecord);

        return Ok(new
        {
            message = BuildTaskDetailMessage(summary),
            taskId = task.Id,
            taskName = task.Name,
            latestExecution = summary.LatestExecution
        });
    }

    [HttpGet("executions/{executionId}")]
    public async Task<IActionResult> GetExecutionRecord(string executionId)
    {
        var record = await _schedulerService.GetExecutionRecordByIdAsync(executionId);
        return record == null
            ? NotFound(new { error = "Scheduled execution record not found." })
            : Ok(record);
    }

    [HttpPost("create")]
    public async Task<IActionResult> CreateTask([FromBody] CreateTaskRequest request)
    {
        try
        {
            var task = await _schedulerService.CreateTaskAsync(request);
            return Ok(task);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating scheduled task");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("create-workflow")]
    public async Task<IActionResult> CreateWorkflowTask([FromBody] CreateWorkflowTaskRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { error = "Name is required." });
        }

        if (string.IsNullOrWhiteSpace(request.WorkflowQuery)
            && request.WorkflowDefinition == null
            && string.IsNullOrWhiteSpace(request.WorkflowTemplateId))
        {
            return BadRequest(new { error = "WorkflowQuery, WorkflowDefinition, or WorkflowTemplateId is required." });
        }

        if (string.IsNullOrWhiteSpace(request.CronExpression))
        {
            return BadRequest(new { error = "CronExpression is required." });
        }

        try
        {
            WeatherWorkflowDefinition? workflowDefinition = request.WorkflowDefinition;
            if (workflowDefinition == null && !string.IsNullOrWhiteSpace(request.WorkflowTemplateId))
            {
                var rendered = await _workflowTemplateService.RenderAsync(request.WorkflowTemplateId, request.TemplateParameters);
                if (rendered == null)
                {
                    return BadRequest(new { error = "Workflow template not found." });
                }

                if (!rendered.IsValid)
                {
                    return BadRequest(new
                    {
                        error = "Workflow template parameters are incomplete.",
                        missingParameters = rendered.MissingParameters
                    });
                }

                workflowDefinition = rendered.Definition;
                if (string.IsNullOrWhiteSpace(request.WorkflowQuery))
                {
                    request.WorkflowQuery = rendered.Query;
                }
            }

            var task = await _schedulerService.CreateTaskAsync(new CreateTaskRequest
            {
                Name = request.Name,
                WorkflowQuery = request.WorkflowQuery,
                WorkflowDefinition = workflowDefinition,
                CronExpression = request.CronExpression,
                DefaultParams = request.DefaultParams
            });

            return Ok(task);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating scheduled workflow task");
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateTask(string id, [FromBody] UpdateTaskRequest request)
    {
        try
        {
            var updatedTask = await _schedulerService.UpdateTaskAsync(id, request);
            return updatedTask == null
                ? NotFound(new { error = "Scheduled task not found." })
                : Ok(updatedTask);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating scheduled task {TaskId}", id);
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("{id}/duplicate")]
    public async Task<IActionResult> DuplicateTask(string id)
    {
        try
        {
            var duplicatedTask = await _schedulerService.DuplicateTaskAsync(id);
            return duplicatedTask == null
                ? NotFound(new { error = "Scheduled task not found." })
                : Ok(duplicatedTask);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error duplicating scheduled task {TaskId}", id);
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteTask(string id)
    {
        await _schedulerService.DeleteTaskAsync(id);
        return NoContent();
    }

    [HttpPost("{id}/pause")]
    public async Task<IActionResult> PauseTask(string id)
    {
        await _schedulerService.PauseTaskAsync(id);
        return Ok();
    }

    [HttpPost("{id}/resume")]
    public async Task<IActionResult> ResumeTask(string id)
    {
        await _schedulerService.ResumeTaskAsync(id);
        return Ok();
    }

    [HttpPost("{id}/run-now")]
    public async Task<IActionResult> RunTaskNow(
        string id,
        [FromBody] RunScheduledTaskRequest? request,
        [FromServices] IScheduledWorkflowRunner scheduledWorkflowRunner)
    {
        var task = await _schedulerService.GetTaskByIdAsync(id);
        if (task == null)
        {
            return NotFound(new { error = "Scheduled task not found." });
        }

        var executionResult = await scheduledWorkflowRunner.ExecuteAsync(task, task.NextRun);
        var latestRecord = await GetLatestExecutionRecordAsync(task.Id);
        var artifacts = latestRecord?.ArtifactBundle == null
            ? []
            : latestRecord.ArtifactBundle.PrimaryArtifact == null
                ? latestRecord.ArtifactBundle.SecondaryArtifacts
                : [latestRecord.ArtifactBundle.PrimaryArtifact, .. latestRecord.ArtifactBundle.SecondaryArtifacts];
        var visualizations = latestRecord?.Visualizations ?? [];
        var scheduledTaskSummary = _resultDeliveryService.BuildScheduledTaskSummary(task, latestRecord);
        var message = BuildRunNowMessage(task, scheduledTaskSummary);

        if (!string.IsNullOrWhiteSpace(request?.OutputFilePath))
        {
            var payload = new
            {
                message,
                task,
                executionResult,
                execution = latestRecord,
                delivery = latestRecord?.DeliverySummary,
                artifacts,
                artifactBundle = latestRecord?.ArtifactBundle,
                visualizations,
                scheduledTaskSummary,
                executedAt = DateTimeOffset.Now
            };

            var directory = Path.GetDirectoryName(request.OutputFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await System.IO.File.WriteAllTextAsync(
                request.OutputFilePath,
                System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true
                }));
        }

        return Ok(new
        {
            message,
            task,
            executionResult,
            execution = latestRecord,
            delivery = latestRecord?.DeliverySummary,
            artifacts,
            artifactBundle = latestRecord?.ArtifactBundle,
            visualizations,
            scheduledTaskSummary,
            outputFilePath = request?.OutputFilePath ?? string.Empty
        });
    }

    private async Task<ScheduledExecutionRecord?> GetLatestExecutionRecordAsync(string taskId)
    {
        return (await _schedulerService.GetExecutionRecordsAsync(taskId))
            .OrderByDescending(static record => record.CompletedAt)
            .FirstOrDefault();
    }

    private static string BuildRunNowMessage(ScheduledTask task, ScheduledTaskSummary scheduledTaskSummary)
    {
        var latestExecution = scheduledTaskSummary.LatestExecution;
        if (latestExecution == null)
        {
            return $"已触发任务“{task.Name}”，但还没有可用的执行摘要。";
        }

        if (string.Equals(latestExecution.Status, "completed", StringComparison.OrdinalIgnoreCase))
        {
            var primaryArtifactText = string.IsNullOrWhiteSpace(latestExecution.PrimaryArtifactLabel)
                ? string.Empty
                : $" 主产物是“{latestExecution.PrimaryArtifactLabel}”。";
            return $"任务“{task.Name}”已执行完成。{latestExecution.Summary}{primaryArtifactText}";
        }

        var failedStepText = string.IsNullOrWhiteSpace(latestExecution.FailedStepDescription)
            ? string.Empty
            : $" 失败步骤：{latestExecution.FailedStepDescription}。";
        var suggestionText = string.IsNullOrWhiteSpace(latestExecution.SuggestedAction)
            ? string.Empty
            : $" {latestExecution.SuggestedAction}";
        return $"任务“{task.Name}”执行失败。{latestExecution.Error ?? latestExecution.Summary}{failedStepText}{suggestionText}";
    }

    private static string BuildTaskDetailMessage(ScheduledTaskSummary summary)
    {
        if (summary.LatestExecution == null)
        {
            var nextRunText = summary.NextRunLocalTime == null
                ? "当前还没有安排下次执行时间。"
                : $"下次执行时间是 {summary.NextRunLocalTime:yyyy-MM-dd HH:mm:ss}。";
            return $"任务“{summary.Name}”尚未执行。{nextRunText}";
        }

        if (string.Equals(summary.LatestExecution.Status, "completed", StringComparison.OrdinalIgnoreCase))
        {
            var primaryArtifactText = string.IsNullOrWhiteSpace(summary.LatestExecution.PrimaryArtifactLabel)
                ? string.Empty
                : $" 最近一次主产物是“{summary.LatestExecution.PrimaryArtifactLabel}”。";
            return $"任务“{summary.Name}”最近一次执行成功。{summary.LatestExecution.Summary}{primaryArtifactText}";
        }

        var failedStepText = string.IsNullOrWhiteSpace(summary.LatestExecution.FailedStepDescription)
            ? string.Empty
            : $" 失败步骤：{summary.LatestExecution.FailedStepDescription}。";
        var suggestionText = string.IsNullOrWhiteSpace(summary.LatestExecution.SuggestedAction)
            ? string.Empty
            : $" {summary.LatestExecution.SuggestedAction}";
        return $"任务“{summary.Name}”最近一次执行失败。{summary.LatestExecution.Error ?? summary.LatestExecution.Summary}{failedStepText}{suggestionText}";
    }
}

public class CreateWorkflowTaskRequest
{
    public string Name { get; set; } = string.Empty;
    public string WorkflowQuery { get; set; } = string.Empty;
    public WeatherWorkflowDefinition? WorkflowDefinition { get; set; }
    public string WorkflowTemplateId { get; set; } = string.Empty;
    public Dictionary<string, string> TemplateParameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string CronExpression { get; set; } = string.Empty;
    public Dictionary<string, object> DefaultParams { get; set; } = new();
}

public class RunScheduledTaskRequest
{
    public string OutputFilePath { get; set; } = string.Empty;
}
