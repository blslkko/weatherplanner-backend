using System.Text.Json;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public class WeatherApiDataSource : IWeatherDataSource
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<WeatherApiDataSource> _logger;
    private readonly WeatherDataSourceConfig _config;
    private readonly string _apiKey;

    public WeatherApiDataSource(HttpClient httpClient, ILogger<WeatherApiDataSource> logger, WeatherDataSourceConfig config)
    {
        _httpClient = httpClient;
        _logger = logger;
        _config = config;
        _apiKey = config.ResolveApiKey() ?? string.Empty;
    }

    public string Name => "WeatherAPI";
    public int Priority => _config.Priority == 0 ? 10 : _config.Priority;
    public bool IsAvailable => !string.IsNullOrWhiteSpace(_apiKey);

    public bool SupportsTimeType(WeatherTimeType timeType) => timeType is WeatherTimeType.RealTime or WeatherTimeType.Forecast or WeatherTimeType.Historical;

    public bool SupportsTimeRange(DateTime startTime, DateTime endTime)
    {
        var todayUtc = DateTime.UtcNow.Date;
        if (endTime.Date < todayUtc)
        {
            var lowerBound = new DateTime(2010, 1, 1);
            return startTime.Date >= lowerBound
                && endTime.Date >= startTime.Date
                && (endTime.Date - startTime.Date).TotalDays <= 30;
        }

        if (startTime.Date < todayUtc)
        {
            return false;
        }

        return (endTime.Date - todayUtc).TotalDays <= 14;
    }

    public async Task<WeatherQueryResult> QueryAsync(WeatherQueryRequest request, CancellationToken cancellationToken = default)
    {
        if (!IsAvailable)
        {
            return WeatherQueryResult.Failure(Name, "WeatherAPI API key is not configured.");
        }

        try
        {
            return request.TimeType == WeatherTimeType.RealTime
                ? await QueryCurrentAsync(request, cancellationToken)
                : request.TimeType == WeatherTimeType.Historical
                    ? await QueryHistoryAsync(request, cancellationToken)
                    : await QueryForecastAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "WeatherAPI query failed for {Location}", request.LocationName);
            return WeatherQueryResult.Failure(Name, ex.Message);
        }
    }

    private async Task<WeatherQueryResult> QueryCurrentAsync(WeatherQueryRequest request, CancellationToken cancellationToken)
    {
        var query = Uri.EscapeDataString(string.IsNullOrWhiteSpace(request.LocationName)
            ? $"{request.Latitude},{request.Longitude}"
            : request.LocationName);
        var endpoint = GetEndpoint();
        var url = BuildUrl(
            endpoint,
            "current.json",
            new Dictionary<string, string?>
            {
                ["key"] = _apiKey,
                ["q"] = query,
                ["current_fields"] = JoinFields(_config.CurrentParameters)
            },
            _config.CurrentQueryParameters);

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var current = doc.RootElement.GetProperty("current");

        var result = CreateBaseResult(request);
        result.HourlyData.Add(new HourlyWeatherData
        {
            Time = DateTime.TryParse(current.GetProperty("last_updated").GetString(), out var updatedAt) ? updatedAt : DateTime.UtcNow,
            Temperature = GetDouble(current, "temp_c"),
            ApparentTemperature = GetDouble(current, "feelslike_c"),
            DewPoint = GetDouble(current, "dewpoint_c"),
            HeatIndex = GetDouble(current, "heatindex_c"),
            WindChill = GetDouble(current, "windchill_c"),
            Humidity = GetDouble(current, "humidity"),
            WindSpeed = GetDouble(current, "wind_kph"),
            WindDirection = GetDouble(current, "wind_degree"),
            WindGust = GetDouble(current, "gust_kph"),
            Pressure = GetDouble(current, "pressure_mb"),
            Precipitation = GetDouble(current, "precip_mm"),
            ChanceOfRain = GetDouble(current, "chance_of_rain"),
            ChanceOfSnow = GetDouble(current, "chance_of_snow"),
            CloudCover = GetDouble(current, "cloud"),
            Visibility = GetDouble(current, "vis_km"),
            UvIndex = GetDouble(current, "uv"),
            Evapotranspiration = GetDouble(current, "et0"),
            AirQuality = ParseAirQuality(current),
            Pollen = ParsePollen(current),
            WeatherCondition = current.GetProperty("condition").GetProperty("text").GetString()
        });

        result.UpdateCoverageMetadata();
        result.Summary = BuildSummary(result);
        return result;
    }

    private async Task<WeatherQueryResult> QueryForecastAsync(WeatherQueryRequest request, CancellationToken cancellationToken)
    {
        var query = Uri.EscapeDataString(string.IsNullOrWhiteSpace(request.LocationName)
            ? $"{request.Latitude},{request.Longitude}"
            : request.LocationName);
        var endpoint = GetEndpoint();
        var days = Math.Clamp((int)Math.Ceiling((request.EndTime.Date - DateTime.UtcNow.Date).TotalDays) + 1, 1, 14);
        var url = BuildUrl(
            endpoint,
            "forecast.json",
            new Dictionary<string, string?>
            {
                ["key"] = _apiKey,
                ["q"] = query,
                ["days"] = days.ToString(),
                ["hour_fields"] = JoinFields(_config.HourlyParameters),
                ["day_fields"] = JoinFields(_config.DailyParameters)
            },
            _config.ForecastQueryParameters);

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var forecastDays = doc.RootElement.GetProperty("forecast").GetProperty("forecastday");
        var result = CreateBaseResult(request);
        var effectiveEndTime = GetEffectiveEndTime(request.EndTime);

        foreach (var forecastDay in forecastDays.EnumerateArray())
        {
            var date = DateTime.Parse(forecastDay.GetProperty("date").GetString()!);
            if (date < request.StartTime.Date || date > request.EndTime.Date)
            {
                continue;
            }

            var day = forecastDay.GetProperty("day");
            result.DailyData.Add(new DailyWeatherData
            {
                Date = date,
                TemperatureMax = GetDouble(day, "maxtemp_c"),
                TemperatureMin = GetDouble(day, "mintemp_c"),
                TemperatureAvg = GetDouble(day, "avgtemp_c"),
                WindSpeedMax = GetDouble(day, "maxwind_kph"),
                TotalPrecipitation = GetDouble(day, "totalprecip_mm"),
                HumidityAvg = GetDouble(day, "avghumidity"),
                UvIndexMax = GetDouble(day, "uv"),
                PrecipitationProbability = GetDouble(day, "daily_chance_of_rain"),
                ChanceOfSnow = GetDouble(day, "daily_chance_of_snow"),
                Evapotranspiration = GetDouble(day, "et0"),
                AirQuality = ParseAirQuality(day),
                Pollen = ParsePollen(day),
                WeatherCondition = day.GetProperty("condition").GetProperty("text").GetString()
            });

            if (forecastDay.TryGetProperty("hour", out var hours))
            {
                foreach (var hour in hours.EnumerateArray())
                {
                    var time = DateTime.Parse(hour.GetProperty("time").GetString()!);
                    if (time < request.StartTime || time > effectiveEndTime)
                    {
                        continue;
                    }

                    result.HourlyData.Add(new HourlyWeatherData
                    {
                        Time = time,
                        Temperature = GetDouble(hour, "temp_c"),
                        ApparentTemperature = GetDouble(hour, "feelslike_c"),
                        DewPoint = GetDouble(hour, "dewpoint_c"),
                        HeatIndex = GetDouble(hour, "heatindex_c"),
                        WindChill = GetDouble(hour, "windchill_c"),
                        Humidity = GetDouble(hour, "humidity"),
                        WindSpeed = GetDouble(hour, "wind_kph"),
                        WindDirection = GetDouble(hour, "wind_degree"),
                        WindGust = GetDouble(hour, "gust_kph"),
                        Pressure = GetDouble(hour, "pressure_mb"),
                        Precipitation = GetDouble(hour, "precip_mm"),
                        ChanceOfRain = GetDouble(hour, "chance_of_rain"),
                        ChanceOfSnow = GetDouble(hour, "chance_of_snow"),
                        CloudCover = GetDouble(hour, "cloud"),
                        Visibility = GetDouble(hour, "vis_km"),
                        UvIndex = GetDouble(hour, "uv"),
                        Evapotranspiration = GetDouble(hour, "et0"),
                        AirQuality = ParseAirQuality(hour),
                        Pollen = ParsePollen(hour),
                        WeatherCondition = hour.TryGetProperty("condition", out var condition)
                            ? condition.GetProperty("text").GetString()
                            : null
                    });
                }
            }
        }

        result.UpdateCoverageMetadata();
        result.Summary = BuildSummary(result);
        return result;
    }

    private async Task<WeatherQueryResult> QueryHistoryAsync(WeatherQueryRequest request, CancellationToken cancellationToken)
    {
        var query = Uri.EscapeDataString(string.IsNullOrWhiteSpace(request.LocationName)
            ? $"{request.Latitude},{request.Longitude}"
            : request.LocationName);
        var endpoint = GetEndpoint();
        var url = BuildUrl(
            endpoint,
            "history.json",
            new Dictionary<string, string?>
            {
                ["key"] = _apiKey,
                ["q"] = query,
                ["dt"] = request.StartTime.ToString("yyyy-MM-dd"),
                ["end_dt"] = request.EndTime.ToString("yyyy-MM-dd"),
                ["hour_fields"] = JoinFields(_config.HourlyParameters),
                ["day_fields"] = JoinFields(_config.DailyParameters)
            },
            _config.HistoryQueryParameters);

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var forecastDays = doc.RootElement.GetProperty("forecast").GetProperty("forecastday");
        var result = CreateBaseResult(request);
        var effectiveEndTime = GetEffectiveEndTime(request.EndTime);

        foreach (var forecastDay in forecastDays.EnumerateArray())
        {
            var date = DateTime.Parse(forecastDay.GetProperty("date").GetString()!);
            if (date < request.StartTime.Date || date > request.EndTime.Date)
            {
                continue;
            }

            var day = forecastDay.GetProperty("day");
            result.DailyData.Add(new DailyWeatherData
            {
                Date = date,
                TemperatureMax = GetDouble(day, "maxtemp_c"),
                TemperatureMin = GetDouble(day, "mintemp_c"),
                TemperatureAvg = GetDouble(day, "avgtemp_c"),
                WindSpeedMax = GetDouble(day, "maxwind_kph"),
                TotalPrecipitation = GetDouble(day, "totalprecip_mm"),
                HumidityAvg = GetDouble(day, "avghumidity"),
                UvIndexMax = GetDouble(day, "uv"),
                PrecipitationProbability = GetDouble(day, "daily_chance_of_rain"),
                ChanceOfSnow = GetDouble(day, "daily_chance_of_snow"),
                Evapotranspiration = GetDouble(day, "et0"),
                AirQuality = ParseAirQuality(day),
                Pollen = ParsePollen(day),
                WeatherCondition = day.TryGetProperty("condition", out var condition)
                    ? condition.GetProperty("text").GetString()
                    : null
            });

            if (!forecastDay.TryGetProperty("hour", out var hours))
            {
                continue;
            }

            foreach (var hour in hours.EnumerateArray())
            {
                var time = DateTime.Parse(hour.GetProperty("time").GetString()!);
                if (time < request.StartTime || time > effectiveEndTime)
                {
                    continue;
                }

                result.HourlyData.Add(new HourlyWeatherData
                {
                    Time = time,
                    Temperature = GetDouble(hour, "temp_c"),
                    ApparentTemperature = GetDouble(hour, "feelslike_c"),
                    DewPoint = GetDouble(hour, "dewpoint_c"),
                    HeatIndex = GetDouble(hour, "heatindex_c"),
                    WindChill = GetDouble(hour, "windchill_c"),
                    Humidity = GetDouble(hour, "humidity"),
                    WindSpeed = GetDouble(hour, "wind_kph"),
                    WindDirection = GetDouble(hour, "wind_degree"),
                    WindGust = GetDouble(hour, "gust_kph"),
                    Pressure = GetDouble(hour, "pressure_mb"),
                    Precipitation = GetDouble(hour, "precip_mm"),
                    ChanceOfRain = GetDouble(hour, "chance_of_rain"),
                    ChanceOfSnow = GetDouble(hour, "chance_of_snow"),
                    CloudCover = GetDouble(hour, "cloud"),
                    Visibility = GetDouble(hour, "vis_km"),
                    UvIndex = GetDouble(hour, "uv"),
                    Evapotranspiration = GetDouble(hour, "et0"),
                    AirQuality = ParseAirQuality(hour),
                    Pollen = ParsePollen(hour),
                    WeatherCondition = hour.TryGetProperty("condition", out var hourCondition)
                        ? hourCondition.GetProperty("text").GetString()
                        : null
                });
            }
        }

        result.UpdateCoverageMetadata();
        result.Summary = BuildSummary(result);
        return result;
    }

    private string GetEndpoint()
    {
        return string.IsNullOrWhiteSpace(_config.Endpoint)
            ? "https://api.weatherapi.com/v1"
            : _config.Endpoint.TrimEnd('/');
    }

    private static string BuildUrl(
        string endpoint,
        string path,
        IDictionary<string, string?> requiredParameters,
        IDictionary<string, string> optionalParameters)
    {
        var parameters = new List<string>();

        foreach (var pair in requiredParameters)
        {
            if (string.IsNullOrWhiteSpace(pair.Value))
            {
                continue;
            }

            parameters.Add($"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}");
        }

        foreach (var pair in optionalParameters)
        {
            if (string.IsNullOrWhiteSpace(pair.Value))
            {
                continue;
            }

            parameters.Add($"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}");
        }

        return $"{endpoint}/{path}?{string.Join("&", parameters)}";
    }

    private static string? JoinFields(IEnumerable<string> fields)
    {
        var materialized = fields
            .Where(static field => !string.IsNullOrWhiteSpace(field))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return materialized.Length == 0 ? null : string.Join(',', materialized);
    }

    private static DateTime GetEffectiveEndTime(DateTime endTime)
    {
        return endTime.TimeOfDay == TimeSpan.Zero
            ? endTime.Date.AddDays(1).AddTicks(-1)
            : endTime;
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

    private static WeatherAirQualityData? ParseAirQuality(JsonElement element)
    {
        if (!element.TryGetProperty("air_quality", out var airQuality) || airQuality.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new WeatherAirQualityData
        {
            Co = GetDouble(airQuality, "co"),
            O3 = GetDouble(airQuality, "o3"),
            No2 = GetDouble(airQuality, "no2"),
            So2 = GetDouble(airQuality, "so2"),
            Pm2_5 = GetDouble(airQuality, "pm2_5"),
            Pm10 = GetDouble(airQuality, "pm10"),
            UsEpaIndex = GetInt(airQuality, "us-epa-index"),
            GbDefraIndex = GetInt(airQuality, "gb-defra-index")
        };
    }

    private static WeatherPollenData? ParsePollen(JsonElement element)
    {
        if (!element.TryGetProperty("pollen", out var pollen) || pollen.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new WeatherPollenData
        {
            Hazel = GetDouble(pollen, "hazel"),
            Alder = GetDouble(pollen, "alder"),
            Birch = GetDouble(pollen, "birch"),
            Oak = GetDouble(pollen, "oak"),
            Grass = GetDouble(pollen, "grass"),
            Mugwort = GetDouble(pollen, "mugwort"),
            Ragweed = GetDouble(pollen, "ragweed")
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
            return $"{result.LocationName}: {result.ReturnedPointCount}/{result.RequestedPointCount} daily records, {first.WeatherCondition}, {first.TemperatureMax:0.#}/{first.TemperatureMin:0.#}C";
        }

        return $"{result.LocationName}: no weather records returned.";
    }
}
