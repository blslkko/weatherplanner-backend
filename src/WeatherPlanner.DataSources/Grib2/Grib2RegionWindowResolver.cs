using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources.RegionGeometry;

namespace WeatherPlanner.DataSources.Grib2;

public sealed class Grib2RegionWindowResolver
{
    private readonly RegionGeometryResolver _regionGeometryResolver;

    public Grib2RegionWindowResolver(RegionGeometryResolver regionGeometryResolver)
    {
        _regionGeometryResolver = regionGeometryResolver;
    }

    public bool TryResolve(RegionSelector region, out ResolvedRegionGeometry window, out string? errorMessage)
    {
        return _regionGeometryResolver.TryResolve(region, out window, out errorMessage);
    }
}
