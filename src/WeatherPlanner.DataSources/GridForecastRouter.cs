using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public class GridForecastRouter
{
    private readonly IReadOnlyList<IGridForecastDataSource> _dataSources;

    public GridForecastRouter(IEnumerable<IGridForecastDataSource>? dataSources = null)
    {
        _dataSources = dataSources?
            .OrderBy(static source => source.Priority)
            .ToList()
            ?? [];
    }

    public async Task<RegionalGridDataBundle> QueryGridDataAsync(
        RegionalGridDataRequest request,
        CancellationToken cancellationToken = default)
    {
        foreach (var dataSource in _dataSources)
        {
            if (!dataSource.IsAvailable)
            {
                continue;
            }

            if (!Supports(dataSource, request))
            {
                continue;
            }

            var result = await dataSource.QueryGridDataAsync(request, cancellationToken);
            if (result.Success)
            {
                return result;
            }
        }

        return RegionalGridDataBundle.Failure("GridForecastRouter", "No grid forecast data source is configured for the current regional forecast request.");
    }

    private static bool Supports(IGridForecastDataSource dataSource, RegionalGridDataRequest request)
    {
        if (!dataSource.SupportedRegionTypes.Contains(request.Region.RegionType, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var timeType = request.TimeType.ToString();
        if (!dataSource.SupportedTimeTypes.Contains(timeType, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        return request.RequiredParameters.Count == 0
            || request.RequiredParameters.All(element => dataSource.SupportedElements.Contains(element, StringComparer.OrdinalIgnoreCase));
    }
}
