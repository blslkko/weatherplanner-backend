using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface ISchedulerService
{
    Task<IEnumerable<ScheduledTask>> GetAllTasksAsync();
    Task<ScheduledTask?> GetTaskByIdAsync(string id);
    Task<ScheduledTask> CreateTaskAsync(CreateTaskRequest request);
    Task<ScheduledTask?> UpdateTaskAsync(string id, UpdateTaskRequest request);
    Task<ScheduledTask?> DuplicateTaskAsync(string id);
    Task<IEnumerable<ScheduledExecutionRecord>> GetExecutionRecordsAsync(string taskId);
    Task<ScheduledExecutionRecord?> GetExecutionRecordByIdAsync(string executionId);
    Task DeleteTaskAsync(string id);
    Task PauseTaskAsync(string id);
    Task ResumeTaskAsync(string id);
    Task MarkTaskExecutedAsync(string id, DateTime? nextRun, ScheduledExecutionRecord? executionRecord = null);
}

public class CreateTaskRequest
{
    public string Name { get; set; } = string.Empty;
    public string SkillName { get; set; } = string.Empty;
    public string WorkflowQuery { get; set; } = string.Empty;
    public WeatherWorkflowDefinition? WorkflowDefinition { get; set; }
    public string CronExpression { get; set; } = string.Empty;
    public Dictionary<string, object> DefaultParams { get; set; } = new();
}

public class UpdateTaskRequest
{
    public string? Name { get; set; }
    public string? SkillName { get; set; }
    public string? WorkflowQuery { get; set; }
    public WeatherWorkflowDefinition? WorkflowDefinition { get; set; }
    public string? CronExpression { get; set; }
    public Dictionary<string, object>? DefaultParams { get; set; }
}
