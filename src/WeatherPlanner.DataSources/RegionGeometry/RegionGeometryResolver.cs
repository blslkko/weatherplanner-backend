using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources.RegionGeometry;

public sealed class RegionGeometryResolver
{
    private readonly IReadOnlyList<IRegionGeometrySource> _sources;

    public RegionGeometryResolver(IEnumerable<IRegionGeometrySource> sources)
    {
        _sources = sources.ToArray();
    }

    public bool TryResolve(RegionSelector region, out ResolvedRegionGeometry geometry, out string? errorMessage)
    {
        foreach (var source in _sources)
        {
            if (!source.TryResolve(region, out geometry))
            {
                continue;
            }

            geometry.Metadata["source"] = source.Name;
            errorMessage = null;
            return true;
        }

        geometry = new ResolvedRegionGeometry();
        errorMessage = region.RegionType.Equals(RegionTypes.BoundingBox, StringComparison.OrdinalIgnoreCase)
            ? "Regional bbox query requires an explicit bounding box."
            : $"Region geometry for '{region.Name ?? region.RegionType}' could not be resolved to a grid window yet.";
        return false;
    }
}
