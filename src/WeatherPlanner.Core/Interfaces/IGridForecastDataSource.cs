using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IGridForecastDataSource : IRegionalWeatherDataSource
{
    Task<RegionalGridDataBundle> QueryGridDataAsync(RegionalGridDataRequest request, CancellationToken cancellationToken = default);
}
