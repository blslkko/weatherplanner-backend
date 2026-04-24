using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IRegionalWeatherDataSource
{
    string Name { get; }
    int Priority { get; }
    bool IsAvailable { get; }
    IReadOnlyCollection<string> SupportedRegionTypes { get; }
    IReadOnlyCollection<string> SupportedTimeTypes { get; }
    IReadOnlyCollection<string> SupportedElements { get; }
    bool Supports(RegionalWeatherQueryRequest request);
    Task<RegionalWeatherQueryResult> QueryAsync(RegionalWeatherQueryRequest request, CancellationToken cancellationToken = default);
}
