using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public class JsonFileTaskStore : ITaskStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly ConcurrentDictionary<string, ScheduledTask> _tasks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ScheduledExecutionRecord> _executionRecords = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _tasksDirectory;
    private readonly string _executionsDirectory;
    private readonly ILogger<JsonFileTaskStore> _logger;

    public JsonFileTaskStore(string schedulerRootDirectory, ILogger<JsonFileTaskStore> logger)
    {
        _tasksDirectory = Path.Combine(schedulerRootDirectory, "tasks");
        _executionsDirectory = Path.Combine(schedulerRootDirectory, "executions");
        _logger = logger;

        Directory.CreateDirectory(_tasksDirectory);
        Directory.CreateDirectory(_executionsDirectory);
    }

    public async Task<IReadOnlyList<ScheduledTask>> ListTasksAsync()
    {
        Directory.CreateDirectory(_tasksDirectory);
        var tasks = new List<ScheduledTask>();

        foreach (var path in Directory.EnumerateFiles(_tasksDirectory, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                await using var stream = File.OpenRead(path);
                var task = await JsonSerializer.DeserializeAsync<ScheduledTask>(stream, JsonOptions);
                if (task == null)
                {
                    continue;
                }

                _tasks[task.Id] = task;
                tasks.Add(task);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read scheduled task snapshot from {Path}", path);
            }
        }

        return tasks
            .OrderByDescending(static task => task.CreatedAt)
            .ToList();
    }

    public async Task<ScheduledTask?> GetTaskAsync(string taskId)
    {
        if (_tasks.TryGetValue(taskId, out var task))
        {
            return task;
        }

        var path = GetTaskPath(taskId);
        if (!File.Exists(path))
        {
            return null;
        }

        await using var stream = File.OpenRead(path);
        var persisted = await JsonSerializer.DeserializeAsync<ScheduledTask>(stream, JsonOptions);
        if (persisted == null)
        {
            return null;
        }

        _tasks[taskId] = persisted;
        return persisted;
    }

    public async Task SaveTaskAsync(ScheduledTask task)
    {
        _tasks[task.Id] = task;
        Directory.CreateDirectory(_tasksDirectory);

        var targetPath = GetTaskPath(task.Id);
        var tempPath = $"{targetPath}.tmp";
        var json = JsonSerializer.Serialize(task, JsonOptions);

        await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8);
        File.Move(tempPath, targetPath, overwrite: true);
        _logger.LogDebug("Scheduled task saved to disk: {TaskId}", task.Id);
    }

    public Task DeleteTaskAsync(string taskId)
    {
        _tasks.TryRemove(taskId, out _);

        var taskPath = GetTaskPath(taskId);
        if (File.Exists(taskPath))
        {
            File.Delete(taskPath);
        }

        var executionDirectory = GetTaskExecutionDirectory(taskId);
        if (Directory.Exists(executionDirectory))
        {
            Directory.Delete(executionDirectory, recursive: true);
        }

        foreach (var entry in _executionRecords.Where(pair => string.Equals(pair.Value.TaskId, taskId, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _executionRecords.TryRemove(entry.Key, out _);
        }

        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<ScheduledExecutionRecord>> ListExecutionRecordsAsync(string taskId, int limit = 50)
    {
        var executionDirectory = GetTaskExecutionDirectory(taskId);
        if (!Directory.Exists(executionDirectory))
        {
            return [];
        }

        var records = new List<ScheduledExecutionRecord>();
        foreach (var path in Directory.EnumerateFiles(executionDirectory, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                await using var stream = File.OpenRead(path);
                var record = await JsonSerializer.DeserializeAsync<ScheduledExecutionRecord>(stream, JsonOptions);
                if (record == null)
                {
                    continue;
                }

                _executionRecords[record.ExecutionId] = record;
                records.Add(record);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read scheduled execution record from {Path}", path);
            }
        }

        return records
            .OrderByDescending(static record => record.CompletedAt)
            .Take(limit)
            .ToList();
    }

    public async Task<ScheduledExecutionRecord?> GetExecutionRecordAsync(string executionId)
    {
        if (_executionRecords.TryGetValue(executionId, out var record))
        {
            return record;
        }

        foreach (var path in Directory.EnumerateFiles(_executionsDirectory, $"{executionId}.json", SearchOption.AllDirectories))
        {
            try
            {
                await using var stream = File.OpenRead(path);
                var persisted = await JsonSerializer.DeserializeAsync<ScheduledExecutionRecord>(stream, JsonOptions);
                if (persisted == null)
                {
                    continue;
                }

                _executionRecords[executionId] = persisted;
                return persisted;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read scheduled execution record from {Path}", path);
            }
        }

        return null;
    }

    public async Task AppendExecutionRecordAsync(ScheduledExecutionRecord record)
    {
        _executionRecords[record.ExecutionId] = record;

        var executionDirectory = GetTaskExecutionDirectory(record.TaskId);
        Directory.CreateDirectory(executionDirectory);

        var targetPath = GetExecutionPath(record.TaskId, record.ExecutionId);
        var tempPath = $"{targetPath}.tmp";
        var json = JsonSerializer.Serialize(record, JsonOptions);

        await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8);
        File.Move(tempPath, targetPath, overwrite: true);
        _logger.LogDebug("Scheduled execution record saved to disk: {ExecutionId}", record.ExecutionId);
    }

    private string GetTaskPath(string taskId) => Path.Combine(_tasksDirectory, $"{taskId}.json");

    private string GetTaskExecutionDirectory(string taskId) => Path.Combine(_executionsDirectory, taskId);

    private string GetExecutionPath(string taskId, string executionId) =>
        Path.Combine(GetTaskExecutionDirectory(taskId), $"{executionId}.json");
}
