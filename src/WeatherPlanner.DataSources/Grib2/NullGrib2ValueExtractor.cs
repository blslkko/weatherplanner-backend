using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources.Grib2;

public sealed class NullGrib2ValueExtractor : IGrib2ValueExtractor
{
    public Task<IReadOnlyList<RegionalGridSlice>> ExtractSlicesAsync(
        IReadOnlyList<Grib2LeadFileInventory> files,
        RegionalGridDataRequest request,
        IReadOnlyDictionary<string, Grib2VariableDefinition> variableDefinitions,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<RegionalGridSlice>>([]);
    }
}
