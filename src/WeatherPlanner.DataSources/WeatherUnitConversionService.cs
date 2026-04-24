using System.Globalization;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources;

public interface IWeatherUnitConversionService
{
    WeatherQueryResult ConvertToCanonical(WeatherQueryResult source);
    WeatherQueryResult ConvertToDisplay(WeatherQueryResult source);
    string ResolveDisplayUnit(string element, WeatherTaskUnitPreferences? preferences = null);
    Dictionary<string, string> BuildColumnUnitMap(WeatherQueryResult result);
}

public sealed class WeatherUnitConversionService : IWeatherUnitConversionService
{
    public WeatherQueryResult ConvertToCanonical(WeatherQueryResult source)
    {
        var clone = Clone(source);

        foreach (var hour in clone.HourlyData)
        {
            hour.WindSpeed = ConvertWindValueToCanonical(hour.WindSpeed, source.SourceName);
            hour.WindGust = ConvertWindValueToCanonical(hour.WindGust, source.SourceName);
            hour.Visibility = ConvertVisibilityValueToCanonical(hour.Visibility, source.SourceName);
        }

        foreach (var day in clone.DailyData)
        {
            day.WindSpeedMax = ConvertWindValueToCanonical(day.WindSpeedMax, source.SourceName);
        }

        clone.UpdateCoverageMetadata();
        PreserveIntervalMetadata(source, clone);
        clone.Summary = BuildSummary(clone);
        return clone;
    }

    public WeatherQueryResult ConvertToDisplay(WeatherQueryResult source)
    {
        var clone = Clone(source);
        var preferences = clone.RequestedTask?.UnitPreferences;

        foreach (var hour in clone.HourlyData)
        {
            hour.Temperature = ConvertTemperature(hour.Temperature, ResolveDisplayUnit("temperature", preferences));
            hour.ApparentTemperature = ConvertTemperature(hour.ApparentTemperature, ResolveDisplayUnit("apparent_temperature", preferences));
            hour.DewPoint = ConvertTemperature(hour.DewPoint, ResolveDisplayUnit("dew_point", preferences));
            hour.HeatIndex = ConvertTemperature(hour.HeatIndex, ResolveDisplayUnit("heat_index", preferences));
            hour.WindChill = ConvertTemperature(hour.WindChill, ResolveDisplayUnit("wind_chill", preferences));
            hour.WindSpeed = ConvertWindValueFromCanonical(hour.WindSpeed, ResolveDisplayUnit("wind_speed", preferences));
            hour.WindGust = ConvertWindValueFromCanonical(hour.WindGust, ResolveDisplayUnit("wind_gust", preferences));
            hour.Pressure = ConvertPressure(hour.Pressure, ResolveDisplayUnit("pressure", preferences));
            hour.Visibility = ConvertVisibilityFromCanonical(hour.Visibility, ResolveDisplayUnit("visibility", preferences));
            hour.Precipitation = ConvertPrecipitation(hour.Precipitation, ResolveDisplayUnit("precipitation", preferences));
            hour.Evapotranspiration = ConvertPrecipitation(hour.Evapotranspiration, ResolveDisplayUnit("evapotranspiration", preferences));
        }

        foreach (var day in clone.DailyData)
        {
            day.TemperatureAvg = ConvertTemperature(day.TemperatureAvg, ResolveDisplayUnit("temperature", preferences));
            day.TemperatureMax = ConvertTemperature(day.TemperatureMax, ResolveDisplayUnit("temperature", preferences));
            day.TemperatureMin = ConvertTemperature(day.TemperatureMin, ResolveDisplayUnit("temperature", preferences));
            day.WindSpeedMax = ConvertWindValueFromCanonical(day.WindSpeedMax, ResolveDisplayUnit("wind_speed", preferences));
            day.TotalPrecipitation = ConvertPrecipitation(day.TotalPrecipitation, ResolveDisplayUnit("precipitation", preferences));
            day.Evapotranspiration = ConvertPrecipitation(day.Evapotranspiration, ResolveDisplayUnit("evapotranspiration", preferences));
        }

        clone.UpdateCoverageMetadata();
        PreserveIntervalMetadata(source, clone);
        clone.Summary = BuildSummary(clone);
        return clone;
    }

    public string ResolveDisplayUnit(string element, WeatherTaskUnitPreferences? preferences = null)
    {
        var normalized = NormalizeElement(element);
        if (preferences?.PreferredUnitByElement.TryGetValue(normalized, out var preferred) == true)
        {
            return preferred;
        }

        return normalized switch
        {
            "temperature" or "apparent_temperature" or "dew_point" or "heat_index" or "wind_chill" => "C",
            "wind_speed" or "wind_gust" => "m/s",
            "pressure" => "hPa",
            "visibility" => "m",
            "precipitation" or "evapotranspiration" => "mm",
            "humidity" or "cloud_cover" or "precipitation_probability" or "chance_of_snow" => "%",
            "uv_index" => "index",
            _ => string.Empty
        };
    }

    public Dictionary<string, string> BuildColumnUnitMap(WeatherQueryResult result)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var requested = result.RequestedElements.Count > 0 ? result.RequestedElements : result.ReturnedElements;
        foreach (var rawElement in requested)
        {
            var element = NormalizeElement(rawElement);
            var unit = ResolveDisplayUnit(element, result.RequestedTask?.UnitPreferences);
            if (string.IsNullOrWhiteSpace(unit))
            {
                continue;
            }

            switch (element)
            {
                case "temperature":
                    map["temperature"] = unit;
                    map["temperature_avg"] = unit;
                    map["temperature_max"] = unit;
                    map["temperature_min"] = unit;
                    break;
                case "apparent_temperature":
                    map["apparent_temperature"] = unit;
                    map["apparent_temperature_avg"] = unit;
                    map["apparent_temperature_max"] = unit;
                    map["apparent_temperature_min"] = unit;
                    break;
                case "dew_point":
                    map["dew_point"] = unit;
                    map["dew_point_avg"] = unit;
                    map["dew_point_max"] = unit;
                    map["dew_point_min"] = unit;
                    break;
                case "heat_index":
                    map["heat_index"] = unit;
                    map["heat_index_avg"] = unit;
                    map["heat_index_max"] = unit;
                    map["heat_index_min"] = unit;
                    break;
                case "wind_chill":
                    map["wind_chill"] = unit;
                    map["wind_chill_avg"] = unit;
                    map["wind_chill_max"] = unit;
                    map["wind_chill_min"] = unit;
                    break;
                case "humidity":
                    map["humidity"] = unit;
                    map["humidity_avg"] = unit;
                    map["humidity_max"] = unit;
                    map["humidity_min"] = unit;
                    break;
                case "wind_speed":
                    map["wind_speed"] = unit;
                    map["wind_speed_avg"] = unit;
                    map["wind_speed_max"] = unit;
                    map["wind_speed_min"] = unit;
                    break;
                case "wind_gust":
                    map["wind_gust"] = unit;
                    map["wind_gust_avg"] = unit;
                    map["wind_gust_max"] = unit;
                    map["wind_gust_min"] = unit;
                    break;
                case "pressure":
                    map["pressure"] = unit;
                    map["pressure_avg"] = unit;
                    map["pressure_max"] = unit;
                    map["pressure_min"] = unit;
                    break;
                case "visibility":
                    map["visibility"] = unit;
                    map["visibility_avg"] = unit;
                    map["visibility_max"] = unit;
                    map["visibility_min"] = unit;
                    break;
                case "precipitation":
                    map["precipitation"] = unit;
                    map["precipitation_total"] = unit;
                    map["precipitation_max"] = unit;
                    break;
                case "evapotranspiration":
                    map["evapotranspiration"] = unit;
                    map["evapotranspiration_total"] = unit;
                    map["evapotranspiration_max"] = unit;
                    break;
                case "cloud_cover":
                    map["cloud_cover"] = unit;
                    map["cloud_cover_avg"] = unit;
                    map["cloud_cover_max"] = unit;
                    map["cloud_cover_min"] = unit;
                    break;
                case "uv_index":
                    map["uv_index"] = unit;
                    map["uv_index_avg"] = unit;
                    map["uv_index_max"] = unit;
                    map["uv_index_min"] = unit;
                    break;
                case "precipitation_probability":
                case "chance_of_snow":
                    map[element] = unit;
                    map[$"{element}_avg"] = unit;
                    map[$"{element}_max"] = unit;
                    map[$"{element}_min"] = unit;
                    break;
                default:
                    map[element] = unit;
                    break;
            }
        }

        return map;
    }

    private static string BuildSummary(WeatherQueryResult result)
    {
        var primaryElement = result.RequestedElements.FirstOrDefault()
            ?? result.ReturnedElements.FirstOrDefault()
            ?? "temperature";
        var unit = new WeatherUnitConversionService().ResolveDisplayUnit(primaryElement, result.RequestedTask?.UnitPreferences);
        var sampleLabel = BuildSampleLabel(result, primaryElement, unit);

        if (result.HourlyData.Count == 1)
        {
            var point = result.HourlyData[0];
            return $"{result.City}: {point.Time:yyyy-MM-dd HH:mm}, {sampleLabel}";
        }

        if (result.HourlyData.Count > 0)
        {
            var condition = result.HourlyData.FirstOrDefault(static item => !string.IsNullOrWhiteSpace(item.WeatherCondition))?.WeatherCondition;
            var suffix = string.IsNullOrWhiteSpace(condition) ? sampleLabel : $"{condition}, {sampleLabel}";
            return $"{result.City}: {result.ReturnedPointCount}/{Math.Max(result.RequestedPointCount, result.ReturnedPointCount)} hourly records, {suffix}";
        }

        if (result.DailyData.Count > 0)
        {
            return $"{result.City}: {result.ReturnedPointCount}/{Math.Max(result.RequestedPointCount, result.ReturnedPointCount)} daily records, {sampleLabel}";
        }

        return result.Summary ?? $"{result.City}: no weather data returned";
    }

    private static string BuildSampleLabel(WeatherQueryResult result, string element, string unit)
    {
        var value = result.HourlyData.Count > 0
            ? GetHourlyMetricValue(result.HourlyData[0], element)
            : result.DailyData.Count > 0
                ? GetDailyMetricValue(result.DailyData[0], element)
                : null;

        if (!value.HasValue)
        {
            return string.IsNullOrWhiteSpace(unit) ? element : $"{element} ({unit})";
        }

        return string.IsNullOrWhiteSpace(unit)
            ? $"{element} {value.Value.ToString("0.0", CultureInfo.InvariantCulture)}"
            : $"{element} {value.Value.ToString("0.0", CultureInfo.InvariantCulture)}{unit}";
    }

    private static double? ConvertWindValueToCanonical(double? value, string sourceName)
    {
        if (!value.HasValue)
        {
            return null;
        }

        if (sourceName.Contains("Open-Meteo", StringComparison.OrdinalIgnoreCase) ||
            sourceName.Contains("WeatherAPI", StringComparison.OrdinalIgnoreCase))
        {
            return value.Value / 3.6d;
        }

        return value;
    }

    private static double? ConvertWindValueFromCanonical(double? value, string unit)
    {
        if (!value.HasValue)
        {
            return null;
        }

        return unit.ToLowerInvariant() switch
        {
            "m/s" => value.Value,
            "km/h" => value.Value * 3.6d,
            "mph" => value.Value * 2.2369362920544d,
            "kt" => value.Value * 1.9438444924406d,
            _ => value.Value
        };
    }

    private static double? ConvertVisibilityValueToCanonical(double? value, string sourceName)
    {
        if (!value.HasValue)
        {
            return null;
        }

        if (sourceName.Contains("WeatherAPI", StringComparison.OrdinalIgnoreCase))
        {
            return value.Value * 1000d;
        }

        return value;
    }

    private static double? ConvertVisibilityFromCanonical(double? value, string unit)
    {
        if (!value.HasValue)
        {
            return null;
        }

        return unit.ToLowerInvariant() switch
        {
            "m" => value.Value,
            "km" => value.Value / 1000d,
            "mi" => value.Value / 1609.344d,
            _ => value.Value
        };
    }

    private static double? ConvertPressure(double? value, string unit)
    {
        if (!value.HasValue)
        {
            return null;
        }

        return unit.ToLowerInvariant() switch
        {
            "hpa" => value.Value,
            "kpa" => value.Value / 10d,
            "mmhg" => value.Value * 0.750061683d,
            _ => value.Value
        };
    }

    private static double? ConvertTemperature(double? value, string unit)
    {
        if (!value.HasValue)
        {
            return null;
        }

        return unit.ToUpperInvariant() switch
        {
            "C" => value.Value,
            "F" => value.Value * 9d / 5d + 32d,
            _ => value.Value
        };
    }

    private static double? ConvertPrecipitation(double? value, string unit)
    {
        if (!value.HasValue)
        {
            return null;
        }

        return unit.ToLowerInvariant() switch
        {
            "mm" => value.Value,
            "cm" => value.Value / 10d,
            "in" => value.Value / 25.4d,
            _ => value.Value
        };
    }

    private static string NormalizeElement(string element)
    {
        return element.ToLowerInvariant() switch
        {
            "uv" => "uv_index",
            _ => element.ToLowerInvariant()
        };
    }

    private static double? GetHourlyMetricValue(HourlyWeatherData hour, string element)
    {
        return NormalizeElement(element) switch
        {
            "temperature" => hour.Temperature,
            "apparent_temperature" => hour.ApparentTemperature,
            "dew_point" => hour.DewPoint,
            "heat_index" => hour.HeatIndex,
            "wind_chill" => hour.WindChill,
            "humidity" => hour.Humidity,
            "wind_speed" => hour.WindSpeed,
            "wind_gust" => hour.WindGust,
            "pressure" => hour.Pressure,
            "precipitation" => hour.Precipitation,
            "cloud_cover" => hour.CloudCover,
            "visibility" => hour.Visibility,
            "uv_index" => hour.UvIndex,
            "evapotranspiration" => hour.Evapotranspiration,
            _ => null
        };
    }

    private static double? GetDailyMetricValue(DailyWeatherData day, string element)
    {
        return NormalizeElement(element) switch
        {
            "temperature" => day.TemperatureAvg ?? day.TemperatureMax ?? day.TemperatureMin,
            "wind_speed" => day.WindSpeedMax,
            "humidity" => day.HumidityAvg,
            "precipitation" => day.TotalPrecipitation,
            "uv_index" => day.UvIndexMax,
            "evapotranspiration" => day.Evapotranspiration,
            _ => null
        };
    }

    private static WeatherQueryResult Clone(WeatherQueryResult source)
    {
        return new WeatherQueryResult
        {
            Success = source.Success,
            ResultType = source.ResultType,
            SourceName = source.SourceName,
            City = source.City,
            LocationName = source.LocationName,
            Latitude = source.Latitude,
            Longitude = source.Longitude,
            TimeType = source.TimeType,
            StartTime = source.StartTime,
            EndTime = source.EndTime,
            TimeZone = source.TimeZone,
            RequestedInterval = source.RequestedInterval,
            RequestedPointCount = source.RequestedPointCount,
            ReturnedPointCount = source.ReturnedPointCount,
            CoverageHours = source.CoverageHours,
            HasCompleteCoverage = source.HasCompleteCoverage,
            RequestedTask = source.RequestedTask,
            RequestedElements = source.RequestedElements.ToArray(),
            ReturnedElements = source.ReturnedElements.ToArray(),
            ErrorMessage = source.ErrorMessage,
            Summary = source.Summary,
            RequestedRange = new WeatherRangeMetadata
            {
                StartTime = source.RequestedRange.StartTime,
                EndTime = source.RequestedRange.EndTime
            },
            ReturnedRange = new WeatherRangeMetadata
            {
                StartTime = source.ReturnedRange.StartTime,
                EndTime = source.ReturnedRange.EndTime
            },
            HourlyData = source.HourlyData.Select(static item => new HourlyWeatherData
            {
                Time = item.Time,
                Temperature = item.Temperature,
                ApparentTemperature = item.ApparentTemperature,
                DewPoint = item.DewPoint,
                HeatIndex = item.HeatIndex,
                WindChill = item.WindChill,
                Humidity = item.Humidity,
                WindSpeed = item.WindSpeed,
                WindDirection = item.WindDirection,
                WindGust = item.WindGust,
                Pressure = item.Pressure,
                Precipitation = item.Precipitation,
                ChanceOfRain = item.ChanceOfRain,
                ChanceOfSnow = item.ChanceOfSnow,
                CloudCover = item.CloudCover,
                Visibility = item.Visibility,
                UvIndex = item.UvIndex,
                Evapotranspiration = item.Evapotranspiration,
                AirQuality = item.AirQuality,
                Pollen = item.Pollen,
                WeatherCondition = item.WeatherCondition
            }).ToList(),
            DailyData = source.DailyData.Select(static item => new DailyWeatherData
            {
                Date = item.Date,
                TemperatureMax = item.TemperatureMax,
                TemperatureMin = item.TemperatureMin,
                TemperatureAvg = item.TemperatureAvg,
                WindSpeedMax = item.WindSpeedMax,
                TotalPrecipitation = item.TotalPrecipitation,
                HumidityAvg = item.HumidityAvg,
                UvIndexMax = item.UvIndexMax,
                PrecipitationProbability = item.PrecipitationProbability,
                ChanceOfSnow = item.ChanceOfSnow,
                Evapotranspiration = item.Evapotranspiration,
                AirQuality = item.AirQuality,
                Pollen = item.Pollen,
                WeatherCondition = item.WeatherCondition
            }).ToList()
        };
    }

    private static void PreserveIntervalMetadata(WeatherQueryResult source, WeatherQueryResult clone)
    {
        clone.RequestedInterval = source.RequestedInterval;
        clone.RequestedPointCount = source.RequestedPointCount;
        clone.ReturnedPointCount = source.ReturnedPointCount;
        clone.CoverageHours = source.CoverageHours;
        clone.HasCompleteCoverage = source.HasCompleteCoverage;
        clone.RequestedRange = new WeatherRangeMetadata
        {
            StartTime = source.RequestedRange.StartTime,
            EndTime = source.RequestedRange.EndTime
        };
        clone.ReturnedRange = new WeatherRangeMetadata
        {
            StartTime = source.ReturnedRange.StartTime,
            EndTime = source.ReturnedRange.EndTime
        };
    }
}
