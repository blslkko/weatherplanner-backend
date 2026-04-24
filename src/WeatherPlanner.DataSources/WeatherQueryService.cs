using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public class WeatherQueryService : IWeatherQueryService
{
    private readonly WeatherDataSourceRouter _router;
    private readonly CityCoordinatesService _cityCoordinatesService;
    private readonly IWeatherUnitConversionService _weatherUnitConversionService;

    public WeatherQueryService(
        WeatherDataSourceRouter router,
        CityCoordinatesService cityCoordinatesService,
        IWeatherUnitConversionService weatherUnitConversionService)
    {
        _router = router;
        _cityCoordinatesService = cityCoordinatesService;
        _weatherUnitConversionService = weatherUnitConversionService;
    }

    public WeatherTaskRequest BuildTaskRequest(
        IDictionary<string, object> parameters,
        IDictionary<string, object>? standardParameters = null,
        string? userQuery = null)
    {
        return WeatherTaskRequestFactory.FromParameters(parameters, standardParameters, userQuery);
    }

    public Task<WeatherQueryResult> QueryAsync(
        IDictionary<string, object> parameters,
        IDictionary<string, object>? standardParameters = null,
        CancellationToken cancellationToken = default)
    {
        var taskRequest = BuildTaskRequest(parameters, standardParameters);
        return QueryAsync(taskRequest, cancellationToken);
    }

    public async Task<WeatherQueryResult> QueryAsync(
        WeatherTaskRequest taskRequest,
        CancellationToken cancellationToken = default)
    {
        var city = taskRequest.Target.City;
        if (!string.IsNullOrWhiteSpace(city))
        {
            city = _cityCoordinatesService.ResolveCanonicalCityName(city) ?? city;
        }

        var locationName = taskRequest.Target.LocationName ?? city;
        var latitude = taskRequest.Target.Latitude;
        var longitude = taskRequest.Target.Longitude;

        if (string.IsNullOrWhiteSpace(city) && (latitude == null || longitude == null))
        {
            return WeatherQueryResult.Failure("Resolver", "No city or coordinates could be resolved from the request.");
        }

        if (latitude == null || longitude == null)
        {
            var coords = _cityCoordinatesService.GetCoordinates(city!);
            if (coords == null)
            {
                return WeatherQueryResult.Failure("Resolver", $"City '{city}' not found in coordinate database.");
            }

            latitude = coords.Value.lat;
            longitude = coords.Value.lon;
            locationName = coords.Value.name;
            city = coords.Value.name;
        }

        var resolvedName = locationName ?? city ?? $"{latitude!.Value:0.####},{longitude!.Value:0.####}";
        var request = new WeatherQueryRequest
        {
            City = city ?? resolvedName,
            LocationName = resolvedName,
            Latitude = latitude!.Value,
            Longitude = longitude!.Value,
            TimeType = ParseTimeType(taskRequest.QueryMode),
            StartTime = taskRequest.TimeRange.StartTime ?? DateTime.Now,
            EndTime = taskRequest.TimeRange.EndTime ?? DateTime.Now,
            Days = taskRequest.Days,
            RequiredParameters = taskRequest.Elements
        };

        var result = _weatherUnitConversionService.ConvertToCanonical(
            await _router.QueryWithFailoverAsync(request, cancellationToken));
        result.RequestedTask = taskRequest;
        result.RequestedElements = taskRequest.Elements.ToArray();
        result.UpdateCoverageMetadata();
        return result;
    }

    private static WeatherTimeType ParseTimeType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return WeatherTimeType.RealTime;
        }

        return value.ToLowerInvariant() switch
        {
            "forecast" or "预报" => WeatherTimeType.Forecast,
            "historical" or "history" or "历史" => WeatherTimeType.Historical,
            _ => WeatherTimeType.RealTime
        };
    }
}
