using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public interface IRegionalWeatherQueryService
{
    RegionalWeatherTaskRequest BuildTaskRequest(
        IDictionary<string, object> parameters,
        IDictionary<string, object>? standardParameters = null,
        string? userQuery = null);

    Task<RegionalWeatherQueryResult> QueryAsync(
        IDictionary<string, object> parameters,
        IDictionary<string, object>? standardParameters = null,
        CancellationToken cancellationToken = default);

    Task<RegionalWeatherQueryResult> QueryAsync(
        RegionalWeatherTaskRequest taskRequest,
        CancellationToken cancellationToken = default);
}
