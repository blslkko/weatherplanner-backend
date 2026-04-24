using System.Text.Json;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public class OpenMeteoDataSource : IWeatherDataSource
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<OpenMeteoDataSource> _logger;
    private readonly WeatherDataSourceConfig _config;

    public OpenMeteoDataSource(HttpClient httpClient, ILogger<OpenMeteoDataSource> logger, WeatherDataSourceConfig config)
    {
        _httpClient = httpClient;
        _logger = logger;
        _config = config;
    }

    public string Name => "Open-Meteo";
    public int Priority => _config.Priority == 0 ? 20 : _config.Priority;
    public bool IsAvailable => true;

    public bool SupportsTimeType(WeatherTimeType timeType) => true;

    public bool SupportsTimeRange(DateTime startTime, DateTime endTime)
    {
        if (endTime.Date <= DateTime.UtcNow.Date)
        {
            return true;
        }

        return (endTime.Date - DateTime.UtcNow.Date).TotalDays <= 16;
    }

    public async Task<WeatherQueryResult> QueryAsync(WeatherQueryRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return request.TimeType switch
            {
                WeatherTimeType.RealTime => await QueryCurrentAsync(request, cancellationToken),
                WeatherTimeType.Forecast => await QueryForecastAsync(request, cancellationToken),
                WeatherTimeType.Historical => await QueryHistoricalAsync(request, cancellationToken),
                _ => WeatherQueryResult.Failure(Name, $"Unsupported time type {request.TimeType}")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open-Meteo query failed for {Location}", request.LocationName);
            return WeatherQueryResult.Failure(Name, ex.Message);
        }
    }

    private async Task<WeatherQueryResult> QueryCurrentAsync(WeatherQueryRequest request, CancellationToken cancellationToken)
    {
        var endpoint = string.IsNullOrWhiteSpace(_config.Endpoint) ? "https://api.open-meteo.com/v1" : _config.Endpoint.TrimEnd('/');
        var url = $"{endpoint}/forecast?latitude={request.Latitude:F4}&longitude={request.Longitude:F4}&current=temperature_2m,relative_humidity_2m,weather_code,wind_speed_10m&timezone=auto&wind_speed_unit=kmh";

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var current = doc.RootElement.GetProperty("current");

        var result = CreateBaseResult(request);
        result.HourlyData.Add(new HourlyWeatherData
        {
            Time = DateTime.Parse(current.GetProperty("time").GetString()!),
            Temperature = GetDouble(current, "temperature_2m"),
            Humidity = GetDouble(current, "relative_humidity_2m"),
            WindSpeed = GetDouble(current, "wind_speed_10m"),
            WeatherCondition = MapWeatherCode(GetInt(current, "weather_code"))
        });

        result.UpdateCoverageMetadata();
        result.Summary = BuildSummary(result);
        return result;
    }

    private async Task<WeatherQueryResult> QueryForecastAsync(WeatherQueryRequest request, CancellationToken cancellationToken)
    {
        var endpoint = string.IsNullOrWhiteSpace(_config.Endpoint) ? "https://api.open-meteo.com/v1" : _config.Endpoint.TrimEnd('/');
        var days = Math.Clamp((int)(request.EndTime.Date - DateTime.UtcNow.Date).TotalDays + 1, 1, 16);
        var url = $"{endpoint}/forecast?latitude={request.Latitude:F4}&longitude={request.Longitude:F4}&hourly=temperature_2m,relative_humidity_2m,wind_speed_10m,wind_direction_10m,precipitation,cloud_cover,visibility,weather_code&daily=temperature_2m_max,temperature_2m_min,weather_code,precipitation_sum&timezone=auto&wind_speed_unit=kmh&forecast_days={days}";

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        var result = CreateBaseResult(request);
        var effectiveEndTime = GetEffectiveEndTime(request.EndTime);
        if (doc.RootElement.TryGetProperty("hourly", out var hourly))
        {
            ParseHourlyData(hourly, result, request.StartTime, effectiveEndTime);
        }

        ParseDailyData(doc.RootElement.GetProperty("daily"), result, request.StartTime.Date, request.EndTime.Date);
        result.UpdateCoverageMetadata();
        result.Summary = BuildSummary(result);
        return result;
    }

    private async Task<WeatherQueryResult> QueryHistoricalAsync(WeatherQueryRequest request, CancellationToken cancellationToken)
    {
        const string archiveEndpoint = "https://archive-api.open-meteo.com/v1/archive";
        var url = $"{archiveEndpoint}?latitude={request.Latitude:F4}&longitude={request.Longitude:F4}&daily=temperature_2m_max,temperature_2m_min,weather_code,precipitation_sum&hourly=temperature_2m,relative_humidity_2m,wind_speed_10m,wind_direction_10m,precipitation,cloud_cover,visibility,uv_index,weather_code&start_date={request.StartTime:yyyy-MM-dd}&end_date={request.EndTime:yyyy-MM-dd}&timezone=auto&wind_speed_unit=kmh";

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        var result = CreateBaseResult(request);
        var effectiveEndTime = GetEffectiveEndTime(request.EndTime);

        if (doc.RootElement.TryGetProperty("hourly", out var hourly))
        {
            ParseHourlyData(hourly, result, request.StartTime, effectiveEndTime);
        }

        if (doc.RootElement.TryGetProperty("daily", out var daily))
        {
            ParseDailyData(daily, result, request.StartTime.Date, request.EndTime.Date);
        }

        result.UpdateCoverageMetadata();
        result.Summary = BuildSummary(result);
        return result;
    }

    private WeatherQueryResult CreateBaseResult(WeatherQueryRequest request)
    {
        return new WeatherQueryResult
        {
            Success = true,
            SourceName = Name,
            City = request.City,
            LocationName = request.LocationName,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            TimeType = request.TimeType,
            StartTime = request.StartTime,
            EndTime = request.EndTime
        };
    }

    private static void ParseHourlyData(JsonElement hourly, WeatherQueryResult result, DateTime startTime, DateTime endTime)
    {
        var times = hourly.GetProperty("time").EnumerateArray().Select(x => DateTime.Parse(x.GetString()!)).ToList();
        var temperatures = GetDoubleList(hourly, "temperature_2m");
        var humidities = GetDoubleList(hourly, "relative_humidity_2m");
        var windSpeeds = GetDoubleList(hourly, "wind_speed_10m");
        var windDirections = GetDoubleList(hourly, "wind_direction_10m");
        var precipitations = GetDoubleList(hourly, "precipitation");
        var cloudCovers = GetDoubleList(hourly, "cloud_cover");
        var visibilities = GetDoubleList(hourly, "visibility");
        var weatherCodes = GetIntList(hourly, "weather_code");

        for (var i = 0; i < times.Count; i++)
        {
            if (times[i] < startTime || times[i] > endTime)
            {
                continue;
            }

            result.HourlyData.Add(new HourlyWeatherData
            {
                Time = times[i],
                Temperature = GetFromList(temperatures, i),
                Humidity = GetFromList(humidities, i),
                WindSpeed = GetFromList(windSpeeds, i),
                WindDirection = GetFromList(windDirections, i),
                Precipitation = GetFromList(precipitations, i),
                CloudCover = GetFromList(cloudCovers, i),
                Visibility = GetFromList(visibilities, i),
                WeatherCondition = MapWeatherCode(GetFromList(weatherCodes, i))
            });
        }
    }

    private static void ParseDailyData(JsonElement daily, WeatherQueryResult result, DateTime startDate, DateTime endDate)
    {
        var dates = daily.GetProperty("time").EnumerateArray().Select(x => DateTime.Parse(x.GetString()!)).ToList();
        var maxTemps = GetDoubleList(daily, "temperature_2m_max");
        var minTemps = GetDoubleList(daily, "temperature_2m_min");
        var weatherCodes = GetIntList(daily, "weather_code");
        var precipitations = GetDoubleList(daily, "precipitation_sum");

        for (var i = 0; i < dates.Count; i++)
        {
            if (dates[i] < startDate || dates[i] > endDate)
            {
                continue;
            }

            result.DailyData.Add(new DailyWeatherData
            {
                Date = dates[i],
                TemperatureMax = GetFromList(maxTemps, i),
                TemperatureMin = GetFromList(minTemps, i),
                TotalPrecipitation = GetFromList(precipitations, i),
                WeatherCondition = MapWeatherCode(GetFromList(weatherCodes, i))
            });
        }
    }

    private static List<double?> GetDoubleList(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property)
            ? property.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.Number ? value.GetDouble() : (double?)null).ToList()
            : new List<double?>();
    }

    private static List<int?> GetIntList(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property)
            ? property.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.Number ? value.GetInt32() : (int?)null).ToList()
            : new List<int?>();
    }

    private static double? GetDouble(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.Number
            ? property.GetDouble()
            : null;
    }

    private static int? GetInt(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.Number
            ? property.GetInt32()
            : null;
    }

    private static T? GetFromList<T>(IReadOnlyList<T?> values, int index) where T : struct
    {
        return index < values.Count ? values[index] : null;
    }

    private static string MapWeatherCode(int? code)
    {
        return code switch
        {
            0 => "Clear sky",
            1 => "Mainly clear",
            2 => "Partly cloudy",
            3 => "Overcast",
            45 or 48 => "Fog",
            51 or 53 or 55 => "Drizzle",
            61 or 63 or 65 => "Rain",
            71 or 73 or 75 => "Snow",
            80 or 81 or 82 => "Rain showers",
            95 => "Thunderstorm",
            _ => "Unknown"
        };
    }

    private static string BuildSummary(WeatherQueryResult result)
    {
        if (result.HourlyData.Count > 0)
        {
            var first = result.HourlyData[0];
            return $"{result.LocationName}: {result.ReturnedPointCount}/{result.RequestedPointCount} hourly records, {first.WeatherCondition}, {first.Temperature:0.#}C";
        }

        if (result.DailyData.Count > 0)
        {
            var first = result.DailyData[0];
            return $"{result.LocationName}: {result.ReturnedPointCount}/{result.RequestedPointCount} daily records from {result.SourceName}, {first.WeatherCondition}, {first.TemperatureMax:0.#}/{first.TemperatureMin:0.#}C";
        }

        return $"{result.LocationName}: no weather records returned.";
    }

    private static DateTime GetEffectiveEndTime(DateTime endTime)
    {
        return endTime.TimeOfDay == TimeSpan.Zero
            ? endTime.Date.AddDays(1).AddTicks(-1)
            : endTime;
    }
}
