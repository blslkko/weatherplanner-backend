using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public class RegionalWeatherQueryService : IRegionalWeatherQueryService
{
    private readonly GridForecastRouter _router;
    private readonly IRegionalProcessingService _regionalProcessingService;

    public RegionalWeatherQueryService(
        GridForecastRouter router,
        IRegionalProcessingService regionalProcessingService)
    {
        _router = router;
        _regionalProcessingService = regionalProcessingService;
    }

    public RegionalWeatherTaskRequest BuildTaskRequest(
        IDictionary<string, object> parameters,
        IDictionary<string, object>? standardParameters = null,
        string? userQuery = null)
    {
        return RegionalWeatherTaskRequestFactory.FromParameters(parameters, standardParameters, userQuery);
    }

    public Task<RegionalWeatherQueryResult> QueryAsync(
        IDictionary<string, object> parameters,
        IDictionary<string, object>? standardParameters = null,
        CancellationToken cancellationToken = default)
    {
        var taskRequest = BuildTaskRequest(parameters, standardParameters);
        return QueryAsync(taskRequest, cancellationToken);
    }

    public async Task<RegionalWeatherQueryResult> QueryAsync(
        RegionalWeatherTaskRequest taskRequest,
        CancellationToken cancellationToken = default)
    {
        var request = new RegionalGridDataRequest
        {
            Region = taskRequest.Region,
            TimeType = ParseTimeType(taskRequest.QueryMode),
            StartTime = taskRequest.TimeRange.StartTime ?? DateTime.UtcNow,
            EndTime = taskRequest.TimeRange.EndTime ?? DateTime.UtcNow,
            TimeZone = taskRequest.TimeRange.TimeZone,
            RequestedInterval = taskRequest.Granularity,
            RequiredParameters = taskRequest.Elements,
            RequestedTask = taskRequest
        };

        var gridData = await _router.QueryGridDataAsync(request, cancellationToken);
        return await _regionalProcessingService.ProcessAsync(taskRequest, gridData, cancellationToken);
    }

    private static WeatherTimeType ParseTimeType(string? queryMode)
    {
        if (string.IsNullOrWhiteSpace(queryMode))
        {
            return WeatherTimeType.Forecast;
        }

        return queryMode.ToLowerInvariant() switch
        {
            "historical" or "history" => WeatherTimeType.Historical,
            "realtime" => WeatherTimeType.RealTime,
            _ => WeatherTimeType.Forecast
        };
    }
}
