using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public class WeatherDataSourceRouter
{
    private readonly IReadOnlyList<IWeatherDataSource> _dataSources;
    private readonly WeatherDataSourcePrioritiesConfiguration _priorities;
    private readonly ILogger<WeatherDataSourceRouter> _logger;

    public WeatherDataSourceRouter(
        IEnumerable<IWeatherDataSource> dataSources,
        WeatherDataSourcePrioritiesConfiguration priorities,
        ILogger<WeatherDataSourceRouter> logger)
    {
        _dataSources = dataSources.ToList();
        _priorities = priorities;
        _logger = logger;
    }

    public async Task<WeatherQueryResult> QueryWithFailoverAsync(WeatherQueryRequest request, CancellationToken cancellationToken = default)
    {
        var candidates = _dataSources
            .Where(source => source.IsAvailable)
            .Where(source => source.SupportsTimeType(request.TimeType))
            .Where(source => source.SupportsTimeRange(request.StartTime, request.EndTime))
            .OrderBy(source => GetPriority(request.TimeType, source))
            .ToList();

        if (candidates.Count == 0)
        {
            return WeatherQueryResult.Failure(
                "Router",
                $"No data source supports {request.TimeType} for the requested time range ({request.StartTime:yyyy-MM-dd} to {request.EndTime:yyyy-MM-dd}).");
        }

        foreach (var candidate in candidates)
        {
            _logger.LogInformation("Trying weather data source {Source} for {Location}", candidate.Name, request.LocationName);
            var result = await candidate.QueryAsync(request, cancellationToken);
            if (result.Success)
            {
                return result;
            }

            _logger.LogWarning("Weather data source {Source} failed: {Error}", candidate.Name, result.ErrorMessage);
        }

        return WeatherQueryResult.Failure("Router", $"All configured weather data sources failed for {request.LocationName}.");
    }

    private int GetPriority(WeatherTimeType timeType, IWeatherDataSource source)
    {
        var timeTypeName = timeType.ToString();
        if (_priorities.TimeTypePriorities.TryGetValue(timeTypeName, out var timeTypePriorities) &&
            timeTypePriorities.TryGetValue(source.Name, out var priority))
        {
            return priority;
        }

        return source.Priority;
    }
}
