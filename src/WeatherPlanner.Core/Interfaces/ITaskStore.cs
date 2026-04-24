using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface ITaskStore
{
    Task<IReadOnlyList<ScheduledTask>> ListTasksAsync();
    Task<ScheduledTask?> GetTaskAsync(string taskId);
    Task SaveTaskAsync(ScheduledTask task);
    Task DeleteTaskAsync(string taskId);
    Task<IReadOnlyList<ScheduledExecutionRecord>> ListExecutionRecordsAsync(string taskId, int limit = 50);
    Task<ScheduledExecutionRecord?> GetExecutionRecordAsync(string executionId);
    Task AppendExecutionRecordAsync(ScheduledExecutionRecord record);
}
