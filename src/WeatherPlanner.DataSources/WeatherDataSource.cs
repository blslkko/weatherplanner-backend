using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace WeatherPlanner.DataSources;

public class WeatherDataSource
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<WeatherDataSource>? _logger;

    public WeatherDataSource(HttpClient? httpClient = null, ILogger<WeatherDataSource>? logger = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _logger = logger;
    }

    public async Task<WeatherData?> GetCurrentWeatherAsync(double latitude, double longitude)
    {
        try
        {
            var url = $"https://api.open-meteo.com/v1/forecast?latitude={latitude}&longitude={longitude}&current=temperature_2m,relative_humidity_2m,weather_code,wind_speed_10m";

            _logger?.LogInformation("Fetching weather from Open-Meteo: {Url}", url);

            var response = await _httpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var current = root.GetProperty("current");

            return new WeatherData
            {
                Temperature = current.GetProperty("temperature_2m").GetDouble(),
                Humidity = current.GetProperty("relative_humidity_2m").GetInt32(),
                WeatherCode = current.GetProperty("weather_code").GetInt32(),
                WindSpeed = current.GetProperty("wind_speed_10m").GetDouble(),
                Time = current.GetProperty("time").GetDateTime(),
                Latitude = latitude,
                Longitude = longitude
            };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to fetch weather data: {Message}", ex.Message);
            return null;
        }
    }

    public async Task<WeatherData?> GetForecastAsync(double latitude, double longitude, int days = 7)
    {
        try
        {
            var url = $"https://api.open-meteo.com/v1/forecast?latitude={latitude}&longitude={longitude}&daily=temperature_2m_max,temperature_2m_min,weather_code,precipitation_sum&timezone=auto&forecast_days={days}";

            _logger?.LogInformation("Fetching forecast from Open-Meteo");

            var response = await _httpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var daily = root.GetProperty("daily");

            var forecasts = new List<DailyForecast>();
            var dates = daily.GetProperty("time").EnumerateArray();
            var maxTemps = daily.GetProperty("temperature_2m_max").EnumerateArray();
            var minTemps = daily.GetProperty("temperature_2m_min").EnumerateArray();
            var codes = daily.GetProperty("weather_code").EnumerateArray();
            var precip = daily.GetProperty("precipitation_sum").EnumerateArray();

            while (dates.MoveNext() && maxTemps.MoveNext() && minTemps.MoveNext() && codes.MoveNext() && precip.MoveNext())
            {
                forecasts.Add(new DailyForecast
                {
                    Date = dates.Current.GetDateTime(),
                    MaxTemperature = maxTemps.Current.GetDouble(),
                    MinTemperature = minTemps.Current.GetDouble(),
                    WeatherCode = codes.Current.GetInt32(),
                    PrecipitationSum = precip.Current.GetDouble()
                });
            }

            return new WeatherData
            {
                Latitude = latitude,
                Longitude = longitude,
                Forecasts = forecasts
            };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to fetch forecast data");
            return null;
        }
    }

    public static string GetWeatherDescription(int code)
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
}

public class WeatherData
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double Temperature { get; set; }
    public int Humidity { get; set; }
    public int WeatherCode { get; set; }
    public double WindSpeed { get; set; }
    public DateTime Time { get; set; }
    public string? CityName { get; set; }
    public List<DailyForecast>? Forecasts { get; set; }
}

public class DailyForecast
{
    public DateTime Date { get; set; }
    public double MaxTemperature { get; set; }
    public double MinTemperature { get; set; }
    public int WeatherCode { get; set; }
    public double PrecipitationSum { get; set; }
}
