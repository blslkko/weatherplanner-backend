using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Tests;

public class WeatherApiDataSourceTests
{
    [Fact]
    public void SupportsTimeRangeShouldAllowForecastWithin14Days()
    {
        var dataSource = CreateDataSource();
        var today = DateTime.UtcNow.Date;

        var supported = dataSource.SupportsTimeRange(today, today.AddDays(14));

        Assert.True(supported);
    }

    [Fact]
    public void SupportsTimeRangeShouldRejectForecastBeyond14Days()
    {
        var dataSource = CreateDataSource();
        var today = DateTime.UtcNow.Date;

        var supported = dataSource.SupportsTimeRange(today, today.AddDays(15));

        Assert.False(supported);
    }

    [Fact]
    public void SupportsTimeRangeShouldAllowHistoricalRangeWithin30Days()
    {
        var dataSource = CreateDataSource();
        var endDate = DateTime.UtcNow.Date.AddDays(-1);
        var startDate = endDate.AddDays(-7);

        var supported = dataSource.SupportsTimeRange(startDate, endDate);

        Assert.True(supported);
    }

    [Fact]
    public void SupportsTimeRangeShouldRejectHistoricalRangeBeyond30Days()
    {
        var dataSource = CreateDataSource();
        var endDate = DateTime.UtcNow.Date.AddDays(-1);
        var startDate = endDate.AddDays(-31);

        var supported = dataSource.SupportsTimeRange(startDate, endDate);

        Assert.False(supported);
    }

    [Fact]
    public async Task QueryCurrentAsyncShouldAppendBusinessFeatureParametersAndParseExtendedElements()
    {
        var handler = new RecordingHandler(
            """
            {
              "current": {
                "last_updated": "2026-04-18 09:30",
                "temp_c": 22.4,
                "feelslike_c": 24.1,
                "dewpoint_c": 16.2,
                "heatindex_c": 25.6,
                "windchill_c": 20.4,
                "wind_kph": 12.3,
                "wind_degree": 180,
                "gust_kph": 20.1,
                "humidity": 67,
                "pressure_mb": 1012.5,
                "precip_mm": 0.4,
                "chance_of_rain": 38,
                "chance_of_snow": 0,
                "cloud": 55,
                "vis_km": 8.5,
                "uv": 5.1,
                "air_quality": {
                  "co": 210.5,
                  "o3": 74.4,
                  "no2": 18.1,
                  "so2": 5.2,
                  "pm2_5": 12.6,
                  "pm10": 19.3,
                  "us-epa-index": 2,
                  "gb-defra-index": 3
                },
                "pollen": {
                  "grass": 35.0,
                  "ragweed": 2.0
                },
                "condition": {
                  "text": "Partly cloudy"
                }
              }
            }
            """);

        var dataSource = CreateDataSource(handler);
        var result = await dataSource.QueryAsync(new WeatherQueryRequest
        {
            City = "Shijiazhuang",
            LocationName = "Shijiazhuang",
            Latitude = 38.0428,
            Longitude = 114.5149,
            TimeType = WeatherTimeType.RealTime,
            StartTime = DateTime.UtcNow,
            EndTime = DateTime.UtcNow
        });

        Assert.True(result.Success);
        Assert.Contains("aqi=yes", handler.LastRequestUri, StringComparison.Ordinal);
        Assert.Contains("pollen=yes", handler.LastRequestUri, StringComparison.Ordinal);
        Assert.Contains("current_fields=", handler.LastRequestUri, StringComparison.Ordinal);

        var hour = Assert.Single(result.HourlyData);
        Assert.Equal(16.2, hour.DewPoint);
        Assert.Equal(25.6, hour.HeatIndex);
        Assert.Equal(20.4, hour.WindChill);
        Assert.Equal(38, hour.ChanceOfRain);
        Assert.NotNull(hour.AirQuality);
        Assert.Equal(2, hour.AirQuality!.UsEpaIndex);
        Assert.NotNull(hour.Pollen);
        Assert.Equal(35.0, hour.Pollen!.Grass);
        Assert.Contains("air_quality", result.ReturnedElements);
        Assert.Contains("pollen", result.ReturnedElements);
    }

    private static WeatherApiDataSource CreateDataSource(HttpMessageHandler? handler = null)
    {
        return new WeatherApiDataSource(
            new HttpClient(handler ?? new RecordingHandler("{}")),
            NullLogger<WeatherApiDataSource>.Instance,
            new WeatherDataSourceConfig
            {
                ApiKey = "test-key",
                PlanTier = "Business",
                SupportedTimeTypes = ["Forecast", "Historical", "RealTime"],
                CurrentParameters = ["temp_c", "feelslike_c", "dewpoint_c", "heatindex_c", "windchill_c", "wind_kph"],
                HourlyParameters = ["temp_c", "feelslike_c", "dewpoint_c", "heatindex_c", "windchill_c", "wind_kph", "et0"],
                DailyParameters = ["maxtemp_c", "mintemp_c", "avgtemp_c", "daily_chance_of_rain", "et0"],
                CurrentQueryParameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["aqi"] = "yes",
                    ["pollen"] = "yes"
                },
                ForecastQueryParameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["aqi"] = "yes",
                    ["pollen"] = "yes",
                    ["et0"] = "yes"
                },
                HistoryQueryParameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["aqi"] = "yes",
                    ["pollen"] = "yes",
                    ["et0"] = "yes"
                }
            });
    }

    private sealed class RecordingHandler(string payload) : HttpMessageHandler
    {
        public string LastRequestUri { get; private set; } = string.Empty;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri?.ToString() ?? string.Empty;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        }
    }
}
