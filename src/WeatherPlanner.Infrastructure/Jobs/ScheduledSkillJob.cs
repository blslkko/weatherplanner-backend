using Microsoft.Extensions.Logging;
using Quartz;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Jobs;

public class ScheduledSkillJob : IJob
{
    private readonly IScheduledWorkflowRunner _scheduledWorkflowRunner;
    private readonly ILogger<ScheduledSkillJob> _logger;

    public ScheduledSkillJob(
        IScheduledWorkflowRunner scheduledWorkflowRunner,
        ILogger<ScheduledSkillJob> logger)
    {
        _scheduledWorkflowRunner = scheduledWorkflowRunner;
        _logger = logger;
    }

    public async Task Execute(IJobExecutionContext context)
    {
        var skillName = context.JobDetail.JobDataMap.GetString("SkillName");
        var workflowQuery = context.JobDetail.JobDataMap.GetString("WorkflowQuery");
        var taskId = context.JobDetail.JobDataMap.GetString("TaskId");

        _logger.LogInformation("Executing scheduled workflow job: {SkillName}, Query: {WorkflowQuery}, TaskId: {TaskId}", skillName, workflowQuery, taskId);

        try
        {
            var task = new ScheduledTask
            {
                Id = taskId ?? Guid.NewGuid().ToString(),
                SkillName = skillName ?? string.Empty,
                WorkflowQuery = workflowQuery ?? string.Empty
            };

            await _scheduledWorkflowRunner.ExecuteAsync(task, context.NextFireTimeUtc?.UtcDateTime);

            _logger.LogInformation("Scheduled workflow job completed: {TaskId}", taskId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Scheduled workflow job failed: {TaskId}", taskId);
        }
    }
}
