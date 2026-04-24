namespace WeatherPlanner.Core.Models;

public sealed class ResolvedRegionGeometry
{
    public RegionalBoundingBox BoundingBox { get; set; } = new();
    public string Strategy { get; set; } = "explicit_bbox";
    public bool IsApproximate { get; set; }
    public List<ResolvedRegionGeometryMember> Members { get; set; } = [];
    public Dictionary<string, string> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ResolvedRegionGeometryMember
{
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? MemberType { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public RegionalBoundingBox Window { get; set; } = new();
    public bool HasCoordinate { get; set; }
    public bool HasWindow { get; set; }
}
