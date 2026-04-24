namespace WeatherPlanner.DataSources.Grib2;

public interface IGrib2VariableMapper
{
    IReadOnlyDictionary<string, Grib2VariableDefinition> BuildDefinitions(IReadOnlyDictionary<string, string> configuredMapping);
}
