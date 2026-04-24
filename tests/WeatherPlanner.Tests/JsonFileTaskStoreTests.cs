using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class JsonFileTaskStoreTests : IDisposable
{
    private readonly string _rootDirectory = Path.Combine(Path.GetTempPath(), "weatherplanner-taskstore-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveAndGetTaskAsyncShouldRoundTripTaskFromDisk()
    {
        Directory.CreateDirectory(_rootDirectory);
        var store = CreateStore();
        var task = CreateTask("task-roundtrip");

        await store.SaveTaskAsync(task);

        var restored = await store.GetTaskAsync(task.Id);

        Assert.NotNull(restored);
        Assert.Equal(task.Id, restored!.Id);
        Assert.Equal(task.WorkflowQuery, restored.WorkflowQuery);
        Assert.Equal(task.CronExpression, restored.CronExpression);
    }

    [Fact]
    public async Task AppendExecutionRecordAsyncShouldPersistRecordPerTask()
    {
        Directory.CreateDirectory(_rootDirectory);
        var store = CreateStore();
        var task = CreateTask("task-execution");
        var record = new ScheduledExecutionRecord
        {
            ExecutionId = "exec-001",
            TaskId = task.Id,
            Status = "completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            DeliverySummary = new DeliverySummary
            {
                Title = "Task delivery"
            }
        };

        await store.SaveTaskAsync(task);
        await store.AppendExecutionRecordAsync(record);

        var records = await store.ListExecutionRecordsAsync(task.Id);
        var restored = await store.GetExecutionRecordAsync(record.ExecutionId);

        Assert.Single(records);
        Assert.Equal(record.ExecutionId, records[0].ExecutionId);
        Assert.NotNull(restored);
        Assert.Equal(task.Id, restored!.TaskId);
        Assert.Equal("Task delivery", restored.DeliverySummary?.Title);
    }

    [Fact]
    public async Task DeleteTaskAsyncShouldRemoveTaskAndExecutionSnapshots()
    {
        Directory.CreateDirectory(_rootDirectory);
        var store = CreateStore();
        var task = CreateTask("task-delete");
        var record = new ScheduledExecutionRecord
        {
            ExecutionId = "exec-delete",
            TaskId = task.Id,
            Status = "completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-2),
            CompletedAt = DateTime.UtcNow
        };

        await store.SaveTaskAsync(task);
        await store.AppendExecutionRecordAsync(record);
        await store.DeleteTaskAsync(task.Id);

        var restoredTask = await store.GetTaskAsync(task.Id);
        var records = await store.ListExecutionRecordsAsync(task.Id);
        var restoredRecord = await store.GetExecutionRecordAsync(record.ExecutionId);

        Assert.Null(restoredTask);
        Assert.Empty(records);
        Assert.Null(restoredRecord);
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDirectory))
        {
            Directory.Delete(_rootDirectory, recursive: true);
        }
    }

    private JsonFileTaskStore CreateStore() =>
        new(_rootDirectory, NullLogger<JsonFileTaskStore>.Instance);

    private static ScheduledTask CreateTask(string taskId)
    {
        return new ScheduledTask
        {
            Id = taskId,
            Name = "Daily weather task",
            WorkflowQuery = "查询北京明日天气并导出",
            CronExpression = "0 0 20 * * ?",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
    }
}
