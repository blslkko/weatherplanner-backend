using System.Text;
using Microsoft.Extensions.Configuration;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Tests;

public class ConfigurationBindingTests
{
    [Fact]
    public void ShouldBindWeatherDataSourceConfigurationAndResolveEnvironmentValues()
    {
        Environment.SetEnvironmentVariable("TEST_WEATHER_KEY", "resolved-key");

        var json = """
        {
          "WeatherDataSources": {
            "Sources": [
              {
                "Name": "WeatherAPI",
                "Enabled": true,
                "Priority": 10,
                "PlanTier": "Business",
                "ApiKey": "${TEST_WEATHER_KEY}",
                "SupportedTimeTypes": [ "Forecast", "Historical", "RealTime" ],
                "SupportedElements": [ "temperature", "air_quality", "pollen", "evapotranspiration" ],
                "CurrentQueryParameters": {
                  "aqi": "yes",
                  "pollen": "yes"
                }
              },
              {
                "Name": "GRIB2",
                "Enabled": true,
                "Priority": 30,
                "PlanTier": "Offline",
                "SupportedTimeTypes": [ "Forecast", "Historical" ],
                "SupportedRegionTypes": [ "administrative", "region_pack", "bbox" ],
                "RootPath": "H:\\WeatherKernelPlugin\\Data\\Grib2",
                "ExtractorRuntimePath": "H:\\WeatherPlanner\\.venv-grib2\\Scripts\\python.exe",
                "SupportedElementsByTimeType": {
                  "Forecast": [ "temperature", "wind_speed" ]
                }
              }
            ]
          },
          "WeatherDataSourcePriorities": {
            "TimeTypePriorities": {
              "Forecast": {
                "WeatherAPI": 10
              }
            }
          }
        }
        """;

        var configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json)))
            .Build();

        var sources = new WeatherDataSourcesConfiguration();
        configuration.GetSection("WeatherDataSources").Bind(sources);

        var priorities = new WeatherDataSourcePrioritiesConfiguration();
        configuration.GetSection("WeatherDataSourcePriorities").Bind(priorities);

        Assert.Equal(2, sources.Sources.Count);
        Assert.Equal("resolved-key", sources.Sources[0].ResolveApiKey());
        Assert.Equal("Business", sources.Sources[0].PlanTier);
        Assert.Contains("air_quality", sources.Sources[0].SupportedElements);
        Assert.Equal("yes", sources.Sources[0].CurrentQueryParameters["aqi"]);
        Assert.Equal("GRIB2", sources.Sources[1].Name);
        Assert.Contains("administrative", sources.Sources[1].SupportedRegionTypes);
        Assert.Equal(@"H:\WeatherKernelPlugin\Data\Grib2", sources.Sources[1].RootPath);
        Assert.Equal(@"H:\WeatherPlanner\.venv-grib2\Scripts\python.exe", sources.Sources[1].ExtractorRuntimePath);
        Assert.Contains("temperature", sources.Sources[1].SupportedElementsByTimeType["Forecast"]);
        Assert.Equal(10, priorities.TimeTypePriorities["Forecast"]["WeatherAPI"]);
    }
}
