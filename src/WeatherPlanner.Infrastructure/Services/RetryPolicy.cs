using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;

namespace WeatherPlanner.Infrastructure.Services;

public class RetryPolicy : IRetryPolicy
{
    private readonly ILogger<RetryPolicy> _logger;

    public RetryPolicy(ILogger<RetryPolicy> logger)
    {
        _logger = logger;
    }

    public async Task<T> ExecuteAsync<T>(Func<Task<T>> action, int maxRetries = 3)
    {
        return await ExecuteAsync(_ => action(), maxRetries);
    }

    public async Task<T> ExecuteAsync<T>(Func<int, Task<T>> action, int maxRetries = 3)
    {
        for (int i = 0; i < maxRetries; i++)
        {
            try
            {
                return await action(i + 1);
            }
            catch (Exception ex) when (i < maxRetries - 1)
            {
                _logger.LogWarning(ex, "Attempt {Attempt} failed, retrying...", i + 1);
                var delay = TimeSpan.FromSeconds(Math.Pow(2, i));
                await Task.Delay(delay);
            }
        }

        return await action(maxRetries + 1);
    }
}
