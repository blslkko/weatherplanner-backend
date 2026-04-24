using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Tests;

internal sealed class FakeSchedulerService : ISchedulerService
{
    private readonly List<ScheduledTask> _tasks = [];
    private readonly List<ScheduledExecutionRecord> _executionRecords = [];

    public Task<IEnumerable<ScheduledTask>> GetAllTasksAsync() => Task.FromResult<IEnumerable<ScheduledTask>>(_tasks.ToList());

    public Task<ScheduledTask?> GetTaskByIdAsync(string id) =>
        Task.FromResult(_tasks.FirstOrDefault(task => string.Equals(task.Id, id, StringComparison.OrdinalIgnoreCase)));

    public Task<ScheduledTask> CreateTaskAsync(CreateTaskRequest request)
    {
        var task = new ScheduledTask
        {
            Name = request.Name,
            SkillName = request.SkillName,
            WorkflowQuery = request.WorkflowQuery,
            WorkflowDefinition = request.WorkflowDefinition,
            CronExpression = request.CronExpression,
            DefaultParams = request.DefaultParams,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _tasks.Add(task);
        return Task.FromResult(task);
    }

    public Task<ScheduledTask?> UpdateTaskAsync(string id, UpdateTaskRequest request)
    {
        var task = _tasks.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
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
        var task = _tasks.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (task == null)
        {
            return Task.FromResult<ScheduledTask?>(null);
        }

        var duplicatedTask = new ScheduledTask
        {
            Name = $"{task.Name} Copy",
            SkillName = task.SkillName,
            WorkflowQuery = task.WorkflowQuery,
            WorkflowDefinition = task.WorkflowDefinition,
            CronExpression = task.CronExpression,
            DefaultParams = task.DefaultParams.ToDictionary(static entry => entry.Key, static entry => entry.Value),
            IsActive = false,
            CreatedAt = DateTime.UtcNow
        };

        _tasks.Add(duplicatedTask);
        return Task.FromResult<ScheduledTask?>(duplicatedTask);
    }

    public Task DeleteTaskAsync(string id)
    {
        _tasks.RemoveAll(task => string.Equals(task.Id, id, StringComparison.OrdinalIgnoreCase));
        return Task.CompletedTask;
    }

    public Task PauseTaskAsync(string id)
    {
        var task = _tasks.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (task != null)
        {
            task.IsActive = false;
        }

        return Task.CompletedTask;
    }

    public Task ResumeTaskAsync(string id)
    {
        var task = _tasks.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (task != null)
        {
            task.IsActive = true;
        }

        return Task.CompletedTask;
    }

    public Task<IEnumerable<ScheduledExecutionRecord>> GetExecutionRecordsAsync(string taskId)
        => Task.FromResult<IEnumerable<ScheduledExecutionRecord>>(
            _executionRecords
                .Where(record => string.Equals(record.TaskId, taskId, StringComparison.OrdinalIgnoreCase))
                .ToList());

    public Task<ScheduledExecutionRecord?> GetExecutionRecordByIdAsync(string executionId)
        => Task.FromResult(
            _executionRecords.FirstOrDefault(record => string.Equals(record.ExecutionId, executionId, StringComparison.OrdinalIgnoreCase)));

    public Task MarkTaskExecutedAsync(string id, DateTime? nextRun, ScheduledExecutionRecord? executionRecord = null)
    {
        var task = _tasks.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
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
