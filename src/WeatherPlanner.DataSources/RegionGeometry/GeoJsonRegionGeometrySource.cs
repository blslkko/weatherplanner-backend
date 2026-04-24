using System.Text.Json;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources.RegionGeometry;

public sealed class GeoJsonRegionGeometrySource : IRegionGeometrySource
{
    private const double DefaultMemberHalfSpanDegrees = 0.4;
    private readonly RegionGeometryCatalogOptions _options;
    private readonly ILogger<GeoJsonRegionGeometrySource>? _logger;
    private readonly Lazy<IReadOnlyList<GeoJsonRegionRecord>> _records;

    public GeoJsonRegionGeometrySource(
        RegionGeometryCatalogOptions options,
        ILogger<GeoJsonRegionGeometrySource>? logger = null)
    {
        _options = options;
        _logger = logger;
        _records = new Lazy<IReadOnlyList<GeoJsonRegionRecord>>(LoadRecords, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public string Name => "geojson_catalog";

    public bool TryResolve(RegionSelector region, out ResolvedRegionGeometry geometry)
    {
        geometry = new ResolvedRegionGeometry();
        if (!_options.Enabled)
        {
            return false;
        }

        var records = _records.Value;
        if (records.Count == 0)
        {
            return false;
        }

        var matchKeys = BuildMatchKeys(region);
        var regionType = NormalizeRegionType(region.RegionType);
        var record = records.FirstOrDefault(item =>
            item.RegionType.Equals(regionType, StringComparison.OrdinalIgnoreCase)
            && item.MatchKeys.Any(matchKeys.Contains));

        if (record is null)
        {
            return false;
        }

        geometry = new ResolvedRegionGeometry
        {
            BoundingBox = record.BoundingBox,
            Strategy = "geojson_feature_bbox",
            IsApproximate = !region.RegionType.Equals(RegionTypes.BoundingBox, StringComparison.OrdinalIgnoreCase),
            Members = record.Members
                .Select(CloneMember)
                .ToList()
        };
        geometry.Metadata["boundarySource"] = "geojson_feature";
        geometry.Metadata["catalogFile"] = record.FileName;
        geometry.Metadata["catalogCode"] = record.Code;
        geometry.Metadata["geometryType"] = record.GeometryType;

        if (!string.IsNullOrWhiteSpace(record.RegionLevel))
        {
            geometry.Metadata["regionLevel"] = record.RegionLevel!;
        }

        if (record.RegionType.Equals(RegionTypes.Administrative, StringComparison.OrdinalIgnoreCase))
        {
            geometry.Metadata["administrativeCode"] = record.Code;
        }
        else if (record.RegionType.Equals(RegionTypes.RegionPack, StringComparison.OrdinalIgnoreCase))
        {
            geometry.Metadata["regionPackCode"] = record.Code;
        }

        return true;
    }

    private IReadOnlyList<GeoJsonRegionRecord> LoadRecords()
    {
        var rootPath = _options.ResolveRootPath();
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            return [];
        }

        var records = new List<GeoJsonRegionRecord>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var patterns = _options.FilePatterns.Count > 0 ? _options.FilePatterns : ["*.geojson"];

        foreach (var pattern in patterns)
        {
            foreach (var path in Directory.EnumerateFiles(rootPath, pattern, SearchOption.AllDirectories))
            {
                if (!seenPaths.Add(path))
                {
                    continue;
                }

                if (TryLoadRecord(path, out var record))
                {
                    records.Add(record);
                }
            }
        }

        return records;
    }

    private bool TryLoadRecord(string path, out GeoJsonRegionRecord record)
    {
        record = default!;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var feature = ResolveFeature(document.RootElement);
            if (!feature.HasValue)
            {
                return false;
            }

            var properties = feature.Value.GetProperty("properties");
            var geometry = feature.Value.GetProperty("geometry");
            var boundingBox = ComputeBoundingBox(geometry);
            if (boundingBox is null)
            {
                return false;
            }

            var code = GetString(properties, "code");
            var displayName = GetString(properties, "displayName")
                ?? GetString(properties, "name")
                ?? code;
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(displayName))
            {
                return false;
            }

            var regionType = NormalizeRegionType(
                GetString(properties, "regionType")
                ?? InferRegionTypeFromPath(path));
            var aliases = GetStringArray(properties, "aliases");
            var members = GetMembers(properties);
            var matchKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                code,
                displayName
            };

            foreach (var alias in aliases.Where(static item => !string.IsNullOrWhiteSpace(item)))
            {
                matchKeys.Add(alias);
            }

            record = new GeoJsonRegionRecord(
                Code: code,
                DisplayName: displayName,
                RegionType: regionType,
                RegionLevel: GetString(properties, "regionLevel"),
                GeometryType: GetString(geometry, "type") ?? "Unknown",
                BoundingBox: boundingBox,
                Members: members,
                MatchKeys: matchKeys,
                FileName: Path.GetFileName(path));
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load region geometry catalog file {Path}", path);
            return false;
        }
    }

    private static JsonElement? ResolveFeature(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var type = GetString(root, "type");
        if (string.Equals(type, "Feature", StringComparison.OrdinalIgnoreCase))
        {
            return root;
        }

        if (string.Equals(type, "FeatureCollection", StringComparison.OrdinalIgnoreCase)
            && root.TryGetProperty("features", out var features)
            && features.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in features.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    return item;
                }
            }
        }

        return null;
    }

    private static RegionalBoundingBox? ComputeBoundingBox(JsonElement geometry)
    {
        if (!geometry.TryGetProperty("coordinates", out var coordinates))
        {
            return null;
        }

        double? minLat = null;
        double? maxLat = null;
        double? minLon = null;
        double? maxLon = null;
        AccumulateCoordinates(coordinates, ref minLat, ref maxLat, ref minLon, ref maxLon);

        return minLat.HasValue && maxLat.HasValue && minLon.HasValue && maxLon.HasValue
            ? new RegionalBoundingBox
            {
                MinLatitude = minLat.Value,
                MaxLatitude = maxLat.Value,
                MinLongitude = minLon.Value,
                MaxLongitude = maxLon.Value
            }
            : null;
    }

    private static void AccumulateCoordinates(
        JsonElement element,
        ref double? minLat,
        ref double? maxLat,
        ref double? minLon,
        ref double? maxLon)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var items = element.EnumerateArray().ToArray();
        if (items.Length >= 2
            && items[0].ValueKind == JsonValueKind.Number
            && items[1].ValueKind == JsonValueKind.Number)
        {
            var lon = items[0].GetDouble();
            var lat = items[1].GetDouble();
            minLat = !minLat.HasValue ? lat : Math.Min(minLat.Value, lat);
            maxLat = !maxLat.HasValue ? lat : Math.Max(maxLat.Value, lat);
            minLon = !minLon.HasValue ? lon : Math.Min(minLon.Value, lon);
            maxLon = !maxLon.HasValue ? lon : Math.Max(maxLon.Value, lon);
            return;
        }

        foreach (var item in items)
        {
            AccumulateCoordinates(item, ref minLat, ref maxLat, ref minLon, ref maxLon);
        }
    }

    private static List<ResolvedRegionGeometryMember> GetMembers(JsonElement properties)
    {
        if (!properties.TryGetProperty("members", out var membersElement)
            || membersElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var members = new List<ResolvedRegionGeometryMember>();
        foreach (var memberElement in membersElement.EnumerateArray())
        {
            if (memberElement.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = GetString(memberElement, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var latitude = GetDouble(memberElement, "latitude");
            var longitude = GetDouble(memberElement, "longitude");
            var memberBoundingBox = GetBoundingBox(memberElement, "boundingBox");
            if (memberBoundingBox is null && latitude.HasValue && longitude.HasValue)
            {
                memberBoundingBox = CreateMemberWindow(latitude.Value, longitude.Value);
            }

            members.Add(new ResolvedRegionGeometryMember
            {
                Name = name,
                Code = GetString(memberElement, "code"),
                MemberType = GetString(memberElement, "memberType"),
                Latitude = latitude ?? GetCenterLatitude(memberBoundingBox),
                Longitude = longitude ?? GetCenterLongitude(memberBoundingBox),
                Window = memberBoundingBox ?? new RegionalBoundingBox(),
                HasCoordinate = latitude.HasValue || longitude.HasValue || memberBoundingBox is not null,
                HasWindow = memberBoundingBox is not null
            });
        }

        return members;
    }

    private static RegionalBoundingBox? GetBoundingBox(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var bboxElement) || bboxElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var minLatitude = GetDouble(bboxElement, "minLatitude");
        var maxLatitude = GetDouble(bboxElement, "maxLatitude");
        var minLongitude = GetDouble(bboxElement, "minLongitude");
        var maxLongitude = GetDouble(bboxElement, "maxLongitude");
        if (!minLatitude.HasValue || !maxLatitude.HasValue || !minLongitude.HasValue || !maxLongitude.HasValue)
        {
            return null;
        }

        return new RegionalBoundingBox
        {
            MinLatitude = minLatitude.Value,
            MaxLatitude = maxLatitude.Value,
            MinLongitude = minLongitude.Value,
            MaxLongitude = maxLongitude.Value
        };
    }

    private static double? GetDouble(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.Number
            ? property.GetDouble()
            : null;
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
    }

    private static IReadOnlyList<string> GetStringArray(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return property.EnumerateArray()
            .Where(static item => item.ValueKind == JsonValueKind.String)
            .Select(static item => item.GetString())
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Cast<string>()
            .ToArray();
    }

    private static string NormalizeRegionType(string regionType)
    {
        return regionType.Equals(RegionTypes.RegionPack, StringComparison.OrdinalIgnoreCase)
            ? RegionTypes.RegionPack
            : regionType.Equals(RegionTypes.Administrative, StringComparison.OrdinalIgnoreCase)
                ? RegionTypes.Administrative
                : regionType;
    }

    private static HashSet<string> BuildMatchKeys(RegionSelector region)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(region.Name))
        {
            keys.Add(region.Name);
        }

        if (!string.IsNullOrWhiteSpace(region.AdminCode))
        {
            keys.Add(region.AdminCode);
        }

        if (!string.IsNullOrWhiteSpace(region.RegionPackCode))
        {
            keys.Add(region.RegionPackCode);
        }

        return keys;
    }

    private static string InferRegionTypeFromPath(string path)
    {
        var normalized = path.Replace('\\', '/');
        if (normalized.Contains("/region_pack/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/region-pack/", StringComparison.OrdinalIgnoreCase))
        {
            return RegionTypes.RegionPack;
        }

        return RegionTypes.Administrative;
    }

    private static double GetCenterLatitude(RegionalBoundingBox? boundingBox)
    {
        return boundingBox is null ? 0 : (boundingBox.MinLatitude + boundingBox.MaxLatitude) / 2.0;
    }

    private static double GetCenterLongitude(RegionalBoundingBox? boundingBox)
    {
        return boundingBox is null ? 0 : (boundingBox.MinLongitude + boundingBox.MaxLongitude) / 2.0;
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

    private static ResolvedRegionGeometryMember CloneMember(ResolvedRegionGeometryMember member)
    {
        return new ResolvedRegionGeometryMember
        {
            Name = member.Name,
            Code = member.Code,
            MemberType = member.MemberType,
            Latitude = member.Latitude,
            Longitude = member.Longitude,
            Window = new RegionalBoundingBox
            {
                MinLatitude = member.Window.MinLatitude,
                MaxLatitude = member.Window.MaxLatitude,
                MinLongitude = member.Window.MinLongitude,
                MaxLongitude = member.Window.MaxLongitude
            },
            HasCoordinate = member.HasCoordinate,
            HasWindow = member.HasWindow
        };
    }

    private sealed record GeoJsonRegionRecord(
        string Code,
        string DisplayName,
        string RegionType,
        string? RegionLevel,
        string GeometryType,
        RegionalBoundingBox BoundingBox,
        IReadOnlyList<ResolvedRegionGeometryMember> Members,
        IReadOnlySet<string> MatchKeys,
        string FileName);
}
