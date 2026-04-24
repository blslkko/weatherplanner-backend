using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public interface IWeatherQueryService
{
    WeatherTaskRequest BuildTaskRequest(
        IDictionary<string, object> parameters,
        IDictionary<string, object>? standardParameters = null,
        string? userQuery = null);

    Task<WeatherQueryResult> QueryAsync(
        WeatherTaskRequest taskRequest,
        CancellationToken cancellationToken = default);

    Task<WeatherQueryResult> QueryAsync(
        IDictionary<string, object> parameters,
        IDictionary<string, object>? standardParameters = null,
        CancellationToken cancellationToken = default);
}
