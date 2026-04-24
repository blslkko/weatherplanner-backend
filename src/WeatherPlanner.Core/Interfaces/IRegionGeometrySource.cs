using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IRegionGeometrySource
{
    string Name { get; }

    bool TryResolve(RegionSelector region, out ResolvedRegionGeometry geometry);
}
