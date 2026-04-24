using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources.RegionGeometry;

public sealed class AdministrativeRegionGeometrySource : IRegionGeometrySource
{
    private const double DefaultMemberHalfSpanDegrees = 0.5;
    private readonly CityCoordinatesService _cityCoordinatesService;

    public AdministrativeRegionGeometrySource(CityCoordinatesService cityCoordinatesService)
    {
        _cityCoordinatesService = cityCoordinatesService;
    }

    public string Name => "administrative_catalog";

    public bool TryResolve(RegionSelector region, out ResolvedRegionGeometry geometry)
    {
        if (!region.RegionType.Equals(RegionTypes.Administrative, StringComparison.OrdinalIgnoreCase))
        {
            geometry = new ResolvedRegionGeometry();
            return false;
        }

        var record = AdministrativeRegionCatalog.GetByCode(region.AdminCode)
            ?? AdministrativeRegionCatalog.GetByCode(region.Name)
            ?? (AdministrativeRegionCatalog.TryResolve(region.Name, out var resolved) ? resolved : null);
        if (record is null)
        {
            geometry = new ResolvedRegionGeometry();
            return false;
        }

        geometry = new ResolvedRegionGeometry
        {
            BoundingBox = record.BoundingBox,
            Strategy = "administrative_catalog_bbox",
            IsApproximate = false,
            Members = AdministrativeRegionCatalog.BuildMembers(record)
                .Select(BuildMember)
                .ToList()
        };
        geometry.Metadata["administrativeCode"] = record.Code;
        geometry.Metadata["regionLevel"] = record.RegionLevel;
        return true;
    }

    private ResolvedRegionGeometryMember BuildMember(RegionMember member)
    {
        var resolved = new ResolvedRegionGeometryMember
        {
            Name = member.Name,
            Code = member.Code,
            MemberType = member.MemberType
        };

        var coords = _cityCoordinatesService.GetCoordinates(member.Name);
        if (coords is null)
        {
            return resolved;
        }

        resolved.Latitude = coords.Value.lat;
        resolved.Longitude = coords.Value.lon;
        resolved.Window = CreateMemberWindow(coords.Value.lat, coords.Value.lon);
        resolved.HasCoordinate = true;
        resolved.HasWindow = true;
        return resolved;
    }

    private static RegionalBoundingBox CreateMemberWindow(double latitude, double longitude)
    {
        return new RegionalBoundingBox
        {
            MinLatitude = latitude - DefaultMemberHalfSpanDegrees,
            MaxLatitude = latitude + DefaultMemberHalfSpanDegrees,
            MinLongitude = longitude - DefaultMemberHalfSpanDegrees,
            MaxLongitude = longitude + DefaultMemberHalfSpanDegrees
        };
    }
}
