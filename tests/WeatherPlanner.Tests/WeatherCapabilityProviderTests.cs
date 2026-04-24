using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class WeatherCapabilityProviderTests
{
    [Fact]
    public void GetDataSourceCapabilitiesShouldPreferTimeTypeSpecificElementsWhenConfigured()
    {
        var provider = new WeatherCapabilityProvider(new WeatherDataSourcesConfiguration
        {
            Sources =
            [
                new WeatherDataSourceConfig
                {
                    Name = "WeatherAPI",
                    Enabled = true,
                    SupportedTimeTypes = ["Forecast", "Historical", "RealTime"],
                    SupportedElements = ["temperature", "humidity", "pressure"],
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["temperature", "humidity", "pressure"],
                        ["Historical"] = ["temperature", "humidity"],
                        ["RealTime"] = ["temperature", "pressure"]
                    }
                }
            ]
        });

        var weatherApi = Assert.Single(provider.GetDataSourceCapabilities());
        Assert.Contains("pressure", weatherApi.SupportedElementsByTimeType["Forecast"]);
        Assert.DoesNotContain("pressure", weatherApi.SupportedElementsByTimeType["Historical"]);
    }

    [Fact]
    public void GetSupportedElementsForTimeTypeShouldReturnPubliclyDeclaredElementsOnly()
    {
        var provider = new WeatherCapabilityProvider(new WeatherDataSourcesConfiguration
        {
            Sources =
            [
                new WeatherDataSourceConfig
                {
                    Name = "WeatherAPI",
                    Enabled = true,
                    SupportedTimeTypes = ["Forecast"],
                    SupportedElements = ["temperature", "chance_of_rain", "pressure"],
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["temperature", "chance_of_rain", "pressure"]
                    }
                }
            ]
        });

        var forecastElements = provider.GetSupportedElementsForTimeType("Forecast");

        Assert.Contains("temperature", forecastElements);
        Assert.Contains("pressure", forecastElements);
        Assert.DoesNotContain("chance_of_rain", forecastElements);
    }

    [Fact]
    public void GetRegionalForecastCapabilityShouldAggregateEnabledRegionalSources()
    {
        var provider = new WeatherCapabilityProvider(new WeatherDataSourcesConfiguration
        {
            Sources =
            [
                new WeatherDataSourceConfig
                {
                    Name = "GRIB2",
                    Enabled = true,
                    SupportedTimeTypes = ["Forecast", "Historical"],
                    SupportedRegionTypes = [RegionTypes.Administrative, RegionTypes.RegionPack, RegionTypes.BoundingBox],
                    SupportedElements = ["temperature", "wind_speed", "precipitation"],
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["temperature", "wind_speed", "precipitation"],
                        ["Historical"] = ["temperature"]
                    }
                }
            ]
        });

        var regional = provider.GetRegionalForecastCapability();

        Assert.True(regional.Enabled);
        Assert.Contains("GRIB2", regional.SupportedSources);
        Assert.Contains(RegionTypes.Administrative, regional.SupportedRegionTypes);
        Assert.Contains(RegionTypes.RegionPack, regional.SupportedRegionTypes);
        Assert.Contains("temperature", regional.SupportedElementsByTimeType["Forecast"]);
        Assert.Contains("regional_snapshot", regional.SupportedDeliveryModes);
        Assert.Contains(regional.Limitations, static item => item.Contains("forecast-only", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("temperature", provider.GetSupportedRegionalElementsForTimeType("Forecast"));
    }
}
