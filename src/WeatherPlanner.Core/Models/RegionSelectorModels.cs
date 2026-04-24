namespace WeatherPlanner.Core.Models;

public static class RegionTypes
{
    public const string Administrative = "administrative";
    public const string RegionPack = "region_pack";
    public const string BoundingBox = "bbox";
    public const string Polygon = "polygon";
}

public class RegionSelector
{
    public string RegionType { get; set; } = RegionTypes.Administrative;
    public string? Name { get; set; }
    public string? AdminCode { get; set; }
    public string? RegionPackCode { get; set; }
    public string? Geometry { get; set; }
    public RegionalBoundingBox? BoundingBox { get; set; }
    public RegionalCoordinate? Center { get; set; }
    public double? RadiusKm { get; set; }
    public List<RegionMember> Members { get; set; } = [];
    public Dictionary<string, string> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class RegionalBoundingBox
{
    public double MinLatitude { get; set; }
    public double MinLongitude { get; set; }
    public double MaxLatitude { get; set; }
    public double MaxLongitude { get; set; }
}

public class RegionalCoordinate
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}

public class RegionMember
{
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? MemberType { get; set; }
}
