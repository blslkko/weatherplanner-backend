using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IPlannerService
{
    Task<PlanningResult> PlanAsync(string userQuery, Models.ChatHistory history);
    Task<Models.ExecutionResult> ExecuteAsync(PlanningResult plan, WeatherPlanner.Core.Models.ExecutionContext context);
}

public interface IRetryPolicy
{
    Task<T> ExecuteAsync<T>(Func<Task<T>> action, int maxRetries = 3);
    Task<T> ExecuteAsync<T>(Func<int, Task<T>> action, int maxRetries = 3);
}
