using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources.RegionGeometry;

public sealed class ExplicitRegionGeometrySource : IRegionGeometrySource
{
    public string Name => "explicit";

    public bool TryResolve(RegionSelector region, out ResolvedRegionGeometry geometry)
    {
        if (region.BoundingBox is not null)
        {
            geometry = new ResolvedRegionGeometry
            {
                BoundingBox = Normalize(region.BoundingBox),
                Strategy = "explicit_bbox",
                IsApproximate = false
            };
            return true;
        }

        if (region.Center is not null && region.RadiusKm.HasValue && region.RadiusKm.Value > 0)
        {
            geometry = new ResolvedRegionGeometry
            {
                BoundingBox = Normalize(CreateBoundingBox(region.Center.Latitude, region.Center.Longitude, region.RadiusKm.Value)),
                Strategy = "center_radius",
                IsApproximate = false
            };
            return true;
        }

        geometry = new ResolvedRegionGeometry();
        return false;
    }

    private static RegionalBoundingBox CreateBoundingBox(double latitude, double longitude, double radiusKm)
    {
        var latDelta = radiusKm / 111.0;
        var lonDelta = radiusKm / Math.Max(1.0, 111.0 * Math.Cos(latitude * Math.PI / 180.0));

        return new RegionalBoundingBox
        {
            MinLatitude = latitude - latDelta,
            MaxLatitude = latitude + latDelta,
            MinLongitude = longitude - lonDelta,
            MaxLongitude = longitude + lonDelta
        };
    }

    private static RegionalBoundingBox Normalize(RegionalBoundingBox bbox)
    {
        return new RegionalBoundingBox
        {
            MinLatitude = Math.Max(-90, Math.Min(bbox.MinLatitude, bbox.MaxLatitude)),
            MaxLatitude = Math.Min(90, Math.Max(bbox.MinLatitude, bbox.MaxLatitude)),
            MinLongitude = Math.Max(-180, Math.Min(bbox.MinLongitude, bbox.MaxLongitude)),
            MaxLongitude = Math.Min(180, Math.Max(bbox.MinLongitude, bbox.MaxLongitude))
        };
    }
}
