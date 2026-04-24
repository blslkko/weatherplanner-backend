using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public class ScheduledWorkflowRunner : IScheduledWorkflowRunner
{
    private readonly IPlannerService _plannerService;
    private readonly ISkillLoader _skillLoader;
    private readonly ISchedulerService _schedulerService;
    private readonly IResultDeliveryService _resultDeliveryService;
    private readonly ILogger<ScheduledWorkflowRunner> _logger;

    public ScheduledWorkflowRunner(
        IPlannerService plannerService,
        ISkillLoader skillLoader,
        ISchedulerService schedulerService,
        IResultDeliveryService resultDeliveryService,
        ILogger<ScheduledWorkflowRunner> logger)
    {
        _plannerService = plannerService;
        _skillLoader = skillLoader;
        _schedulerService = schedulerService;
        _resultDeliveryService = resultDeliveryService;
        _logger = logger;
    }

    public async Task<ExecutionResult> ExecuteAsync(ScheduledTask task, DateTime? nextRun = null)
    {
        _logger.LogInformation(
            "Executing scheduled workflow task: {TaskId}, Query: {WorkflowQuery}, Skill: {SkillName}",
            task.Id,
            task.WorkflowQuery,
            task.SkillName);

        var startedAt = DateTime.UtcNow;

        try
        {
            var query = task.WorkflowQuery;
            if (string.IsNullOrWhiteSpace(query))
            {
                var skill = await _skillLoader.GetSkillByNameAsync(task.SkillName);
                if (skill == null)
                {
                    var missingSkillResult = CreateFailedResult(startedAt, $"Skill not found: {task.SkillName}");
                    await PersistExecutionRecordAsync(task, missingSkillResult, null, nextRun);
                    return missingSkillResult;
                }

                query = $"Execute {task.SkillName} with default parameters";
            }

            var executionContext = new WeatherPlanner.Core.Models.ExecutionContext
            {
                CurrentSkillName = task.SkillName
            };

            var plan = await _plannerService.PlanAsync(query, new ChatHistory());
            if (!plan.IsSuccess)
            {
                var failedPlanResult = CreateFailedResult(startedAt, plan.Error ?? "Planning failed.");
                await PersistExecutionRecordAsync(task, failedPlanResult, plan, nextRun);
                return failedPlanResult;
            }

            var result = await _plannerService.ExecuteAsync(plan, executionContext);
            result.ExecutionId = string.IsNullOrWhiteSpace(result.ExecutionId) ? Guid.NewGuid().ToString("N") : result.ExecutionId;
            result.StartedAt = result.StartedAt == default ? startedAt : result.StartedAt;
            result.CompletedAt = result.CompletedAt == default ? DateTime.UtcNow : result.CompletedAt;

            await PersistExecutionRecordAsync(task, result, plan, nextRun);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Scheduled workflow execution failed: {TaskId}", task.Id);
            var exceptionResult = CreateFailedResult(startedAt, ex.Message);
            await PersistExecutionRecordAsync(task, exceptionResult, null, nextRun);
            return exceptionResult;
        }
    }

    private async Task PersistExecutionRecordAsync(ScheduledTask task, ExecutionResult result, PlanningResult? plan, DateTime? nextRun)
    {
        var artifacts = _resultDeliveryService.EnrichArtifacts(result.StepResults.SelectMany(static step => step.Artifacts).ToList());
        var visualizations = _resultDeliveryService.CollectVisualizations(result.StepResults.SelectMany(static step => step.Visualizations).ToList());
        var deliveryDecision = _resultDeliveryService.BuildDeliveryDecision(plan, result, artifacts);
        var recommendedVisualizations = _resultDeliveryService.BuildRecommendedVisualizations(plan, result, deliveryDecision, visualizations);
        if (recommendedVisualizations.Count > 0)
        {
            visualizations = [.. visualizations, .. recommendedVisualizations];
        }

        var delivery = _resultDeliveryService.BuildDeliverySummary(plan, result, artifacts, deliveryDecision);
        var bundle = _resultDeliveryService.BuildArtifactBundle(artifacts, $"{task.Name} execution bundle");
        var record = _resultDeliveryService.BuildScheduledExecutionRecord(task, result, artifacts, delivery, deliveryDecision, bundle, visualizations);
        await _schedulerService.MarkTaskExecutedAsync(task.Id, nextRun, record);
    }

    private static ExecutionResult CreateFailedResult(DateTime startedAt, string error)
    {
        return new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString("N"),
            StartedAt = startedAt,
            CompletedAt = DateTime.UtcNow,
            IsSuccess = false,
            Error = error
        };
    }
}
