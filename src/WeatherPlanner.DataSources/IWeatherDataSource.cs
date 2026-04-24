using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public interface IWeatherDataSource
{
    string Name { get; }
    int Priority { get; }
    bool IsAvailable { get; }
    bool SupportsTimeType(WeatherTimeType timeType);
    bool SupportsTimeRange(DateTime startTime, DateTime endTime);
    Task<WeatherQueryResult> QueryAsync(WeatherQueryRequest request, CancellationToken cancellationToken = default);
}
