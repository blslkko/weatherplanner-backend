using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources.Grib2;

public interface IGrib2ValueExtractor
{
    Task<IReadOnlyList<RegionalGridSlice>> ExtractSlicesAsync(
        IReadOnlyList<Grib2LeadFileInventory> files,
        RegionalGridDataRequest request,
        IReadOnlyDictionary<string, Grib2VariableDefinition> variableDefinitions,
        CancellationToken cancellationToken = default);
}
