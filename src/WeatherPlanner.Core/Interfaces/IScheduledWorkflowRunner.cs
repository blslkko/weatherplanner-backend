using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IScheduledWorkflowRunner
{
    Task<ExecutionResult> ExecuteAsync(ScheduledTask task, DateTime? nextRun = null);
}
