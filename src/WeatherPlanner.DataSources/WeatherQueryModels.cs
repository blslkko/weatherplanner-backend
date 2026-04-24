using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public class WeatherQueryRequest
{
    public string City { get; set; } = string.Empty;
    public string LocationName { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public WeatherTimeType TimeType { get; set; } = WeatherTimeType.RealTime;
    public DateTime StartTime { get; set; } = DateTime.UtcNow;
    public DateTime EndTime { get; set; } = DateTime.UtcNow;
    public int Days { get; set; } = 1;
    public IReadOnlyList<string> RequiredParameters { get; set; } = Array.Empty<string>();
}

public class WeatherQueryResult
{
    public bool Success { get; set; }
    public string ResultType { get; set; } = "weather.query";
    public string SourceName { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string LocationName { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public WeatherTimeType TimeType { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public string TimeZone { get; set; } = TimeZoneInfo.Local.Id;
    public string RequestedInterval { get; set; } = "hourly";
    public int RequestedPointCount { get; set; }
    public int ReturnedPointCount { get; set; }
    public int CoverageHours { get; set; }
    public bool HasCompleteCoverage { get; set; }
    public WeatherTaskRequest? RequestedTask { get; set; }
    public IReadOnlyList<string> RequestedElements { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> ReturnedElements { get; set; } = Array.Empty<string>();
    public string? ErrorMessage { get; set; }
    public string? Summary { get; set; }
    public WeatherRangeMetadata RequestedRange { get; set; } = new();
    public WeatherRangeMetadata ReturnedRange { get; set; } = new();
    public List<HourlyWeatherData> HourlyData { get; set; } = new();
    public List<DailyWeatherData> DailyData { get; set; } = new();

    public static WeatherQueryResult Failure(string sourceName, string errorMessage)
    {
        return new WeatherQueryResult
        {
            Success = false,
            SourceName = sourceName,
            ErrorMessage = errorMessage
        };
    }

    public void UpdateCoverageMetadata()
    {
        RequestedRange = new WeatherRangeMetadata
        {
            StartTime = StartTime,
            EndTime = EndTime
        };

        if (HourlyData.Count > 0)
        {
            RequestedInterval = "hourly";
            RequestedPointCount = GetExpectedHourlyPointCount(StartTime, EndTime);
            ReturnedPointCount = HourlyData.Count;
            CoverageHours = ReturnedPointCount;
            ReturnedRange = new WeatherRangeMetadata
            {
                StartTime = HourlyData.MinBy(static item => item.Time)?.Time,
                EndTime = HourlyData.MaxBy(static item => item.Time)?.Time
            };
        }
        else if (DailyData.Count > 0)
        {
            RequestedInterval = "daily";
            RequestedPointCount = Math.Max((EndTime.Date - StartTime.Date).Days + 1, 1);
            ReturnedPointCount = DailyData.Count;
            CoverageHours = ReturnedPointCount * 24;
            ReturnedRange = new WeatherRangeMetadata
            {
                StartTime = DailyData.MinBy(static item => item.Date)?.Date,
                EndTime = DailyData.MaxBy(static item => item.Date)?.Date
            };
        }
        else
        {
            RequestedPointCount = 0;
            ReturnedPointCount = 0;
            CoverageHours = 0;
            ReturnedRange = new WeatherRangeMetadata();
        }

        HasCompleteCoverage = RequestedPointCount > 0 && ReturnedPointCount >= RequestedPointCount;
        ReturnedElements = InferReturnedElements();
    }

    private static int GetExpectedHourlyPointCount(DateTime startTime, DateTime endTime)
    {
        var effectiveEndTime = endTime.TimeOfDay == TimeSpan.Zero
            ? endTime.Date.AddDays(1).AddHours(-1)
            : endTime;

        return Math.Max((int)Math.Floor((effectiveEndTime - startTime).TotalHours) + 1, 1);
    }

    private IReadOnlyList<string> InferReturnedElements()
    {
        var elements = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (HourlyData.Any(static item => item.Temperature.HasValue)) elements.Add("temperature");
        if (HourlyData.Any(static item => item.ApparentTemperature.HasValue)) elements.Add("apparent_temperature");
        if (HourlyData.Any(static item => item.DewPoint.HasValue)) elements.Add("dew_point");
        if (HourlyData.Any(static item => item.HeatIndex.HasValue)) elements.Add("heat_index");
        if (HourlyData.Any(static item => item.WindChill.HasValue)) elements.Add("wind_chill");
        if (HourlyData.Any(static item => item.Humidity.HasValue)) elements.Add("humidity");
        if (HourlyData.Any(static item => item.WindSpeed.HasValue)) elements.Add("wind_speed");
        if (HourlyData.Any(static item => item.WindDirection.HasValue)) elements.Add("wind_direction");
        if (HourlyData.Any(static item => item.WindGust.HasValue)) elements.Add("wind_gust");
        if (HourlyData.Any(static item => item.Pressure.HasValue)) elements.Add("pressure");
        if (HourlyData.Any(static item => item.Precipitation.HasValue)) elements.Add("precipitation");
        if (HourlyData.Any(static item => item.ChanceOfRain.HasValue)) elements.Add("chance_of_rain");
        if (HourlyData.Any(static item => item.ChanceOfSnow.HasValue)) elements.Add("chance_of_snow");
        if (HourlyData.Any(static item => item.CloudCover.HasValue)) elements.Add("cloud_cover");
        if (HourlyData.Any(static item => item.Visibility.HasValue)) elements.Add("visibility");
        if (HourlyData.Any(static item => item.UvIndex.HasValue)) elements.Add("uv");
        if (HourlyData.Any(static item => item.Evapotranspiration.HasValue)) elements.Add("evapotranspiration");
        if (HourlyData.Any(static item => item.AirQuality is not null)) elements.Add("air_quality");
        if (HourlyData.Any(static item => item.Pollen is not null)) elements.Add("pollen");
        if (HourlyData.Any(static item => !string.IsNullOrWhiteSpace(item.WeatherCondition))) elements.Add("weather_condition");

        if (DailyData.Any(static item => item.TemperatureMax.HasValue || item.TemperatureMin.HasValue || item.TemperatureAvg.HasValue))
            elements.Add("temperature");
        if (DailyData.Any(static item => item.WindSpeedMax.HasValue)) elements.Add("wind_speed");
        if (DailyData.Any(static item => item.TotalPrecipitation.HasValue)) elements.Add("precipitation");
        if (DailyData.Any(static item => item.HumidityAvg.HasValue)) elements.Add("humidity");
        if (DailyData.Any(static item => item.UvIndexMax.HasValue)) elements.Add("uv");
        if (DailyData.Any(static item => item.PrecipitationProbability.HasValue)) elements.Add("precipitation_probability");
        if (DailyData.Any(static item => item.ChanceOfSnow.HasValue)) elements.Add("chance_of_snow");
        if (DailyData.Any(static item => item.Evapotranspiration.HasValue)) elements.Add("evapotranspiration");
        if (DailyData.Any(static item => item.AirQuality is not null)) elements.Add("air_quality");
        if (DailyData.Any(static item => item.Pollen is not null)) elements.Add("pollen");
        if (DailyData.Any(static item => !string.IsNullOrWhiteSpace(item.WeatherCondition))) elements.Add("weather_condition");

        return elements.OrderBy(static item => item, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

public class WeatherRangeMetadata
{
    public DateTime? StartTime { get; set; }
    public DateTime? EndTime { get; set; }
}

public class HourlyWeatherData
{
    public DateTime Time { get; set; }
    public double? Temperature { get; set; }
    public double? ApparentTemperature { get; set; }
    public double? DewPoint { get; set; }
    public double? HeatIndex { get; set; }
    public double? WindChill { get; set; }
    public double? Humidity { get; set; }
    public double? WindSpeed { get; set; }
    public double? WindDirection { get; set; }
    public double? WindGust { get; set; }
    public double? Pressure { get; set; }
    public double? Precipitation { get; set; }
    public double? ChanceOfRain { get; set; }
    public double? ChanceOfSnow { get; set; }
    public double? CloudCover { get; set; }
    public double? Visibility { get; set; }
    public double? UvIndex { get; set; }
    public double? Evapotranspiration { get; set; }
    public WeatherAirQualityData? AirQuality { get; set; }
    public WeatherPollenData? Pollen { get; set; }
    public string? WeatherCondition { get; set; }
}

public class DailyWeatherData
{
    public DateTime Date { get; set; }
    public double? TemperatureMax { get; set; }
    public double? TemperatureMin { get; set; }
    public double? TemperatureAvg { get; set; }
    public double? WindSpeedMax { get; set; }
    public double? TotalPrecipitation { get; set; }
    public double? HumidityAvg { get; set; }
    public double? UvIndexMax { get; set; }
    public double? PrecipitationProbability { get; set; }
    public double? ChanceOfSnow { get; set; }
    public double? Evapotranspiration { get; set; }
    public WeatherAirQualityData? AirQuality { get; set; }
    public WeatherPollenData? Pollen { get; set; }
    public string? WeatherCondition { get; set; }
}

public class WeatherAirQualityData
{
    public double? Co { get; set; }
    public double? O3 { get; set; }
    public double? No2 { get; set; }
    public double? So2 { get; set; }
    public double? Pm2_5 { get; set; }
    public double? Pm10 { get; set; }
    public int? UsEpaIndex { get; set; }
    public int? GbDefraIndex { get; set; }
}

public class WeatherPollenData
{
    public double? Hazel { get; set; }
    public double? Alder { get; set; }
    public double? Birch { get; set; }
    public double? Oak { get; set; }
    public double? Grass { get; set; }
    public double? Mugwort { get; set; }
    public double? Ragweed { get; set; }
}
