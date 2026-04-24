using System.Text.Json;
using Microsoft.Extensions.Logging;
using Quartz;
using Quartz.Impl;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Jobs;

namespace WeatherPlanner.Infrastructure.Services;

public class SchedulerService : ISchedulerService
{
    private readonly ILogger<SchedulerService> _logger;
    private readonly IScheduler _scheduler;
    private readonly ITaskStore? _taskStore;
    private readonly List<ScheduledTask> _tasks = new();
    private readonly List<ScheduledExecutionRecord> _executionRecords = new();
    private readonly object _lock = new();

    public SchedulerService(ILogger<SchedulerService> logger)
        : this(logger, null)
    {
    }

    public SchedulerService(ILogger<SchedulerService> logger, ITaskStore? taskStore)
    {
        _logger = logger;
        _taskStore = taskStore;

        var schedulerFactory = new StdSchedulerFactory();
        _scheduler = schedulerFactory.GetScheduler().Result;
        _scheduler.Start().GetAwaiter().GetResult();
        RestorePersistedTasksAsync().GetAwaiter().GetResult();
        _logger.LogInformation("Scheduler service started");
    }

    public async Task<IEnumerable<ScheduledTask>> GetAllTasksAsync()
    {
        if (_taskStore != null)
        {
            var tasks = await _taskStore.ListTasksAsync();
            lock (_lock)
            {
                _tasks.Clear();
                _tasks.AddRange(tasks);
                return _tasks.ToList();
            }
        }

        lock (_lock)
        {
            return _tasks.ToList();
        }
    }

    public Task<IEnumerable<ScheduledExecutionRecord>> GetExecutionRecordsAsync(string taskId)
    {
        if (_taskStore != null)
        {
            return Task.FromResult<IEnumerable<ScheduledExecutionRecord>>(
                _taskStore.ListExecutionRecordsAsync(taskId).GetAwaiter().GetResult());
        }

        lock (_lock)
        {
            return Task.FromResult<IEnumerable<ScheduledExecutionRecord>>(
                _executionRecords
                    .Where(record => string.Equals(record.TaskId, taskId, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(static record => record.CompletedAt)
                    .ToList());
        }
    }

    public Task<ScheduledExecutionRecord?> GetExecutionRecordByIdAsync(string executionId)
    {
        if (_taskStore != null)
        {
            return _taskStore.GetExecutionRecordAsync(executionId);
        }

        lock (_lock)
        {
            return Task.FromResult(_executionRecords.FirstOrDefault(record =>
                string.Equals(record.ExecutionId, executionId, StringComparison.OrdinalIgnoreCase)));
        }
    }

    public Task<ScheduledTask?> GetTaskByIdAsync(string id)
    {
        if (_taskStore != null)
        {
            return _taskStore.GetTaskAsync(id);
        }

        lock (_lock)
        {
            return Task.FromResult(_tasks.FirstOrDefault(task => task.Id == id));
        }
    }

    public async Task<ScheduledTask> CreateTaskAsync(CreateTaskRequest request)
    {
        var workflowQuery = request.WorkflowQuery;
        if (string.IsNullOrWhiteSpace(workflowQuery) && request.WorkflowDefinition != null)
        {
            workflowQuery = WeatherWorkflowQueryBuilder.BuildQuery(request.WorkflowDefinition);
        }

        if (string.IsNullOrWhiteSpace(request.SkillName) && string.IsNullOrWhiteSpace(workflowQuery))
        {
            throw new InvalidOperationException("Either SkillName, WorkflowQuery, or WorkflowDefinition is required.");
        }

        var task = new ScheduledTask
        {
            Name = request.Name,
            SkillName = request.SkillName,
            WorkflowQuery = workflowQuery,
            WorkflowDefinition = request.WorkflowDefinition,
            CronExpression = request.CronExpression,
            DefaultParams = request.DefaultParams,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        await ScheduleTaskInQuartzAsync(task);

        lock (_lock)
        {
            UpsertTaskInCache(task);
        }

        await PersistTaskAsync(task);

        _logger.LogInformation("Created scheduled task: {Name} with cron: {Cron}", task.Name, task.CronExpression);
        return task;
    }

    public async Task<ScheduledTask?> UpdateTaskAsync(string id, UpdateTaskRequest request)
    {
        ScheduledTask? task;
        if (_taskStore != null)
        {
            task = await _taskStore.GetTaskAsync(id);
        }
        else
        {
            lock (_lock)
            {
                task = _tasks.FirstOrDefault(existing => string.Equals(existing.Id, id, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (task == null)
        {
            return null;
        }

        ApplyTaskUpdates(task, request);

        if (string.IsNullOrWhiteSpace(task.WorkflowQuery) && task.WorkflowDefinition != null)
        {
            task.WorkflowQuery = WeatherWorkflowQueryBuilder.BuildQuery(task.WorkflowDefinition);
        }

        if (task.IsActive)
        {
            await ScheduleTaskInQuartzAsync(task);
        }
        else
        {
            await DeleteQuartzJobIfExistsAsync(task.Id);
            task.NextRun = null;
        }

        lock (_lock)
        {
            UpsertTaskInCache(task);
        }

        await PersistTaskAsync(task);

        _logger.LogInformation("Updated scheduled task: {Id}", id);
        return task;
    }

    public async Task<ScheduledTask?> DuplicateTaskAsync(string id)
    {
        var sourceTask = await GetTaskByIdAsync(id);
        if (sourceTask == null)
        {
            return null;
        }

        var duplicateName = BuildDuplicateTaskName(await GetAllTasksAsync(), sourceTask.Name);
        var duplicatedTask = await CreateTaskAsync(new CreateTaskRequest
        {
            Name = duplicateName,
            SkillName = sourceTask.SkillName,
            WorkflowQuery = sourceTask.WorkflowQuery,
            WorkflowDefinition = DeepClone(sourceTask.WorkflowDefinition),
            CronExpression = sourceTask.CronExpression,
            DefaultParams = sourceTask.DefaultParams.ToDictionary(
                static entry => entry.Key,
                static entry => entry.Value)
        });

        // Duplicated tasks start paused so copying a delivery plan does not silently
        // create a second active schedule before the user has reviewed it.
        await PauseTaskAsync(duplicatedTask.Id);

        _logger.LogInformation("Duplicated scheduled task {SourceTaskId} as {DuplicatedTaskId}", sourceTask.Id, duplicatedTask.Id);
        return await GetTaskByIdAsync(duplicatedTask.Id) ?? duplicatedTask;
    }

    public async Task DeleteTaskAsync(string id)
    {
        await DeleteQuartzJobIfExistsAsync(id);

        if (_taskStore != null)
        {
            await _taskStore.DeleteTaskAsync(id);
        }

        lock (_lock)
        {
            _tasks.RemoveAll(t => t.Id == id);
            _executionRecords.RemoveAll(record => string.Equals(record.TaskId, id, StringComparison.OrdinalIgnoreCase));
        }

        _logger.LogInformation("Deleted scheduled task: {Id}", id);
    }

    public async Task PauseTaskAsync(string id)
    {
        var jobKey = new JobKey(id, "WeatherPlannerJobs");
        if (await _scheduler.CheckExists(jobKey))
        {
            await _scheduler.PauseJob(jobKey);
        }

        lock (_lock)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == id);
            if (task != null)
            {
                task.IsActive = false;
                task.NextRun = null;
            }
        }

        if (_taskStore != null)
        {
            var task = await _taskStore.GetTaskAsync(id);
            if (task != null)
            {
                task.IsActive = false;
                task.NextRun = null;
                await _taskStore.SaveTaskAsync(task);
            }
        }

        _logger.LogInformation("Paused scheduled task: {Id}", id);
    }

    public async Task ResumeTaskAsync(string id)
    {
        var jobKey = new JobKey(id, "WeatherPlannerJobs");
        DateTime? nextRun = null;
        ScheduledTask? taskToResume = null;

        if (_taskStore != null)
        {
            taskToResume = await _taskStore.GetTaskAsync(id);
        }
        else
        {
            lock (_lock)
            {
                taskToResume = _tasks.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (taskToResume == null)
        {
            return;
        }

        if (!await _scheduler.CheckExists(jobKey))
        {
            await ScheduleTaskInQuartzAsync(taskToResume);
        }

        if (await _scheduler.CheckExists(jobKey))
        {
            await _scheduler.ResumeJob(jobKey);
            var trigger = await _scheduler.GetTrigger(new TriggerKey($"{id}-trigger", "WeatherPlannerTriggers"));
            nextRun = trigger?.GetNextFireTimeUtc()?.UtcDateTime;
        }

        lock (_lock)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == id);
            if (task != null)
            {
                task.IsActive = true;
                task.NextRun = nextRun;
            }
        }

        if (_taskStore != null)
        {
            var task = await _taskStore.GetTaskAsync(id);
            if (task != null)
            {
                task.IsActive = true;
                task.NextRun = nextRun;
                await _taskStore.SaveTaskAsync(task);
            }
        }

        _logger.LogInformation("Resumed scheduled task: {Id}", id);
    }

    public async Task MarkTaskExecutedAsync(string id, DateTime? nextRun, ScheduledExecutionRecord? executionRecord = null)
    {
        lock (_lock)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == id);
            if (task != null)
            {
                task.LastRun = DateTime.UtcNow;
                task.NextRun = nextRun;
            }

            if (executionRecord != null)
            {
                _executionRecords.Add(executionRecord);
            }
        }

        if (_taskStore != null)
        {
            var task = await _taskStore.GetTaskAsync(id);
            if (task != null)
            {
                task.LastRun = DateTime.UtcNow;
                task.NextRun = nextRun;
                await _taskStore.SaveTaskAsync(task);
            }

            if (executionRecord != null)
            {
                await _taskStore.AppendExecutionRecordAsync(executionRecord);
            }
        }

        _logger.LogInformation("Updated scheduled task execution state: {Id}", id);
    }

    private async Task RestorePersistedTasksAsync()
    {
        if (_taskStore == null)
        {
            return;
        }

        IReadOnlyList<ScheduledTask> tasks;
        try
        {
            tasks = await _taskStore.ListTasksAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to restore persisted scheduled tasks");
            return;
        }

        lock (_lock)
        {
            _tasks.Clear();
            _tasks.AddRange(tasks);
        }

        foreach (var task in tasks.Where(static task => task.IsActive))
        {
            try
            {
                await ScheduleTaskInQuartzAsync(task);
                await PersistTaskAsync(task);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to restore Quartz job for scheduled task {TaskId}", task.Id);
            }
        }
    }

    private async Task ScheduleTaskInQuartzAsync(ScheduledTask task)
    {
        var jobKey = new JobKey(task.Id, "WeatherPlannerJobs");
        if (await _scheduler.CheckExists(jobKey))
        {
            await _scheduler.DeleteJob(jobKey);
        }

        var job = JobBuilder.Create<ScheduledSkillJob>()
            .WithIdentity(jobKey)
            .UsingJobData("SkillName", task.SkillName)
            .UsingJobData("WorkflowQuery", task.WorkflowQuery)
            .UsingJobData("TaskId", task.Id)
            .Build();

        var trigger = TriggerBuilder.Create()
            .WithIdentity($"{task.Id}-trigger", "WeatherPlannerTriggers")
            .WithCronSchedule(task.CronExpression)
            .Build();

        await _scheduler.ScheduleJob(job, trigger);

        var triggerKey = new TriggerKey($"{task.Id}-trigger", "WeatherPlannerTriggers");
        var nextFireTime = (await _scheduler.GetTrigger(triggerKey))?.GetNextFireTimeUtc();
        task.NextRun = nextFireTime?.UtcDateTime;
    }

    private async Task DeleteQuartzJobIfExistsAsync(string taskId)
    {
        var jobKey = new JobKey(taskId, "WeatherPlannerJobs");
        if (await _scheduler.CheckExists(jobKey))
        {
            await _scheduler.DeleteJob(jobKey);
        }
    }

    private static void ApplyTaskUpdates(ScheduledTask task, UpdateTaskRequest request)
    {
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
    }

    private async Task PersistTaskAsync(ScheduledTask task)
    {
        if (_taskStore == null)
        {
            return;
        }

        await _taskStore.SaveTaskAsync(task);
    }

    private static string BuildDuplicateTaskName(IEnumerable<ScheduledTask> tasks, string sourceName)
    {
        const string duplicateSuffix = " Copy";
        var existingNames = new HashSet<string>(
            tasks.Select(static task => task.Name),
            StringComparer.OrdinalIgnoreCase);

        var candidate = $"{sourceName}{duplicateSuffix}";
        if (!existingNames.Contains(candidate))
        {
            return candidate;
        }

        var copyIndex = 2;
        while (existingNames.Contains($"{candidate} {copyIndex}"))
        {
            copyIndex++;
        }

        return $"{candidate} {copyIndex}";
    }

    private static T? DeepClone<T>(T? value)
    {
        if (value == null)
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value));
    }

    private void UpsertTaskInCache(ScheduledTask task)
    {
        var existingIndex = _tasks.FindIndex(existing => string.Equals(existing.Id, task.Id, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            _tasks[existingIndex] = task;
            return;
        }

        _tasks.Add(task);
    }
}
