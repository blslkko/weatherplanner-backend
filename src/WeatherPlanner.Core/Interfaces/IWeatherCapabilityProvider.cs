using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IWeatherCapabilityProvider
{
    IReadOnlyList<DataSourceCapabilityDescriptor> GetDataSourceCapabilities();
    WeatherElementCapabilityMatrix GetWeatherElementMatrix();
    RegionalForecastCapabilitySnapshot GetRegionalForecastCapability();
    WeatherElementCapabilityDescriptor? GetElementCapability(string element);
    IReadOnlyList<string> GetSupportedElementsForTimeType(string timeType);
    IReadOnlyList<string> GetSupportedRegionalElementsForTimeType(string timeType);
}
