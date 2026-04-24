namespace WeatherPlanner.Core.Models;

public class WeatherDataSourcePrioritiesConfiguration
{
    public Dictionary<string, Dictionary<string, int>> TimeTypePriorities { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
