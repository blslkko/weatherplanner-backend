using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources.RegionGeometry;

namespace WeatherPlanner.Tests;

public class RegionGeometryCellAssignmentHelperTests
{
    [Fact]
    public void ApplyAssignmentsShouldPreferContainingMemberWindow()
    {
        var slice = new RegionalGridSlice
        {
            Element = "temperature",
            Cells =
            [
                new RegionalGridCell
                {
                    Latitude = 39.91,
                    Longitude = 116.40,
                    Value = 22.3
                }
            ]
        };

        RegionGeometryCellAssignmentHelper.ApplyAssignments(slice, new ResolvedRegionGeometry
        {
            Strategy = "administrative_catalog_bbox",
            Members =
            [
                new ResolvedRegionGeometryMember
                {
                    Name = "Dongcheng",
                    Code = "dongcheng",
                    MemberType = "district",
                    Latitude = 39.92,
                    Longitude = 116.42,
                    Window = new RegionalBoundingBox
                    {
                        MinLatitude = 39.85,
                        MaxLatitude = 39.95,
                        MinLongitude = 116.35,
                        MaxLongitude = 116.45
                    },
                    HasCoordinate = true,
                    HasWindow = true
                },
                new ResolvedRegionGeometryMember
                {
                    Name = "Chaoyang",
                    Code = "chaoyang",
                    Latitude = 39.92,
                    Longitude = 116.50,
                    Window = new RegionalBoundingBox
                    {
                        MinLatitude = 39.85,
                        MaxLatitude = 40.00,
                        MinLongitude = 116.45,
                        MaxLongitude = 116.60
                    },
                    HasCoordinate = true,
                    HasWindow = true
                }
            ]
        });

        var cell = Assert.Single(slice.Cells);
        Assert.Equal("Dongcheng", cell.SubregionName);
        Assert.Equal("dongcheng", cell.SubregionCode);
        Assert.Equal("member_window", cell.Metadata["regionGeometryAssignmentMethod"]);
        Assert.Equal("district", cell.Metadata["subregionMemberType"]);
    }

    [Fact]
    public void ApplyAssignmentsShouldFallbackToNearestMemberWhenNoWindowContainsCell()
    {
        var slice = new RegionalGridSlice
        {
            Element = "temperature",
            Cells =
            [
                new RegionalGridCell
                {
                    Latitude = 31.20,
                    Longitude = 121.45,
                    Value = 24.1
                }
            ]
        };

        RegionGeometryCellAssignmentHelper.ApplyAssignments(slice, new ResolvedRegionGeometry
        {
            Strategy = "region_pack_members",
            Members =
            [
                new ResolvedRegionGeometryMember
                {
                    Name = "Shanghai",
                    Code = "shanghai",
                    Latitude = 31.23,
                    Longitude = 121.47,
                    HasCoordinate = true
                },
                new ResolvedRegionGeometryMember
                {
                    Name = "Nanjing",
                    Code = "nanjing",
                    Latitude = 32.06,
                    Longitude = 118.79,
                    HasCoordinate = true
                }
            ]
        });

        var cell = Assert.Single(slice.Cells);
        Assert.Equal("Shanghai", cell.SubregionName);
        Assert.Equal("shanghai", cell.SubregionCode);
        Assert.Equal("nearest_member", cell.Metadata["regionGeometryAssignmentMethod"]);
    }
}
