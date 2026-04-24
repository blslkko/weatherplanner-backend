using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IRegionalProcessingService
{
    Task<RegionalWeatherQueryResult> ProcessAsync(
        RegionalWeatherTaskRequest taskRequest,
        RegionalGridDataBundle gridData,
        CancellationToken cancellationToken = default);
}
