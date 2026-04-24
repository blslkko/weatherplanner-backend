using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources.RegionGeometry;

public sealed class CatalogRegionGeometrySource : IRegionGeometrySource
{
    private const double DefaultAdministrativeHalfSpanDegrees = 0.75;
    private const double DefaultRegionPackMemberHalfSpanDegrees = 0.5;
    private readonly CityCoordinatesService _cityCoordinatesService;

    public CatalogRegionGeometrySource(CityCoordinatesService cityCoordinatesService)
    {
        _cityCoordinatesService = cityCoordinatesService;
    }

    public string Name => "catalog";

    public bool TryResolve(RegionSelector region, out ResolvedRegionGeometry geometry)
    {
        if (region.RegionType.Equals(RegionTypes.Administrative, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(region.Name)
            && TryResolveAdministrative(region.Name, out geometry))
        {
            geometry.Metadata["fallback"] = "location_catalog";
            return true;
        }

        var resolvedMembers = ResolveMembers(region);
        if (resolvedMembers.Count > 0)
        {
            geometry = new ResolvedRegionGeometry
            {
                BoundingBox = CombineBounds(resolvedMembers),
                Strategy = region.RegionType.Equals(RegionTypes.RegionPack, StringComparison.OrdinalIgnoreCase)
                    ? "region_pack_members"
                    : "member_union",
                IsApproximate = true,
                Members = resolvedMembers
            };
            return true;
        }

        if (!string.IsNullOrWhiteSpace(region.Name)
            && TryResolveAdministrative(region.Name, out geometry))
        {
            geometry.Metadata["fallback"] = "location_catalog";
            return true;
        }

        geometry = new ResolvedRegionGeometry();
        return false;
    }

    private bool TryResolveAdministrative(string regionName, out ResolvedRegionGeometry geometry)
    {
        var coords = _cityCoordinatesService.GetCoordinates(regionName);
        if (coords is not null)
        {
            geometry = new ResolvedRegionGeometry
            {
                BoundingBox = CreateBoundingBox(coords.Value.lat, coords.Value.lon, DegreesToKilometers(DefaultAdministrativeHalfSpanDegrees)),
                Strategy = "administrative_city_window",
                IsApproximate = true
            };
            return true;
        }

        geometry = new ResolvedRegionGeometry();
        return false;
    }

    private List<ResolvedRegionGeometryMember> ResolveMembers(RegionSelector region)
    {
        var members = new List<ResolvedRegionGeometryMember>();
        var sourceMembers = region.Members;

        if (sourceMembers.Count == 0
            && region.RegionType.Equals(RegionTypes.RegionPack, StringComparison.OrdinalIgnoreCase))
        {
            var regionPack = RegionPackCatalog.GetByCode(region.RegionPackCode)
                ?? RegionPackCatalog.GetByCode(region.Name)
                ?? (RegionPackCatalog.TryResolve(region.Name, out var resolvedPack) ? resolvedPack : null);
            if (regionPack is not null)
            {
                sourceMembers = RegionPackCatalog.BuildMembers(regionPack).ToList();
            }
        }

        foreach (var member in sourceMembers)
        {
            if (TryResolveMember(member.Name, member.Code, member.MemberType, out var resolved))
            {
                members.Add(resolved);
            }
        }

        if (members.Count > 0 || string.IsNullOrWhiteSpace(region.Name))
        {
            return members;
        }

        foreach (var mention in _cityCoordinatesService.FindMentions(region.Name))
        {
            if (TryResolveMember(mention.CanonicalCityName, null, null, out var resolved)
                && !members.Any(existing => string.Equals(existing.Name, resolved.Name, StringComparison.OrdinalIgnoreCase)))
            {
                members.Add(resolved);
            }
        }

        return members;
    }

    private bool TryResolveMember(string? name, string? code, string? memberType, out ResolvedRegionGeometryMember member)
    {
        member = new ResolvedRegionGeometryMember();
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var coords = _cityCoordinatesService.GetCoordinates(name);
        if (coords is null)
        {
            return false;
        }

        member = new ResolvedRegionGeometryMember
        {
            Name = coords.Value.name,
            Code = code,
            MemberType = memberType,
            Latitude = coords.Value.lat,
            Longitude = coords.Value.lon,
            Window = CreateBoundingBox(coords.Value.lat, coords.Value.lon, DegreesToKilometers(DefaultRegionPackMemberHalfSpanDegrees)),
            HasCoordinate = true,
            HasWindow = true
        };
        return true;
    }

    private static RegionalBoundingBox CombineBounds(IEnumerable<ResolvedRegionGeometryMember> members)
    {
        var boxes = members.Select(static member => member.Window).ToArray();
        return new RegionalBoundingBox
        {
            MinLatitude = boxes.Min(static box => box.MinLatitude),
            MinLongitude = boxes.Min(static box => box.MinLongitude),
            MaxLatitude = boxes.Max(static box => box.MaxLatitude),
            MaxLongitude = boxes.Max(static box => box.MaxLongitude)
        };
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

    private static double DegreesToKilometers(double degrees)
    {
        return degrees * 111.0;
    }
}
