using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.DataSources.RegionGeometry;

namespace WeatherPlanner.Tests;

public class RegionGeometryResolverTests
{
    [Fact]
    public void TryResolveShouldPreferExplicitSourceBeforeCatalogSource()
    {
        var resolver = CreateResolver();

        var success = resolver.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.BoundingBox,
            BoundingBox = new RegionalBoundingBox
            {
                MinLatitude = 30,
                MinLongitude = 120,
                MaxLatitude = 31,
                MaxLongitude = 121
            },
            Name = "上海市"
        }, out var geometry, out var errorMessage);

        Assert.True(success);
        Assert.Null(errorMessage);
        Assert.Equal("explicit_bbox", geometry.Strategy);
        Assert.Equal("explicit", geometry.Metadata["source"]);
    }

    [Fact]
    public void TryResolveShouldUseAdministrativeCatalogSourceForKnownAdministrativeRegion()
    {
        var resolver = CreateResolver();

        var success = resolver.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.Administrative,
            Name = "广东省"
        }, out var geometry, out var errorMessage);

        Assert.True(success);
        Assert.Null(errorMessage);
        Assert.Equal("administrative_catalog_bbox", geometry.Strategy);
        Assert.Equal("administrative_catalog", geometry.Metadata["source"]);
        Assert.Equal("guangdong", geometry.Metadata["administrativeCode"]);
    }

    [Fact]
    public void TryResolveShouldFallbackToCatalogSourceForRegionPack()
    {
        var resolver = CreateResolver();

        var success = resolver.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.RegionPack,
            RegionPackCode = "jingjinji",
            Name = "京津冀"
        }, out var geometry, out var errorMessage);

        Assert.True(success);
        Assert.Null(errorMessage);
        Assert.Equal("region_pack_members", geometry.Strategy);
        Assert.Equal("catalog", geometry.Metadata["source"]);
        Assert.True(geometry.Members.Count >= 3);
    }

    private static RegionGeometryResolver CreateResolver()
    {
        return new RegionGeometryResolver(
        [
            new ExplicitRegionGeometrySource(),
            new AdministrativeRegionGeometrySource(new CityCoordinatesService()),
            new CatalogRegionGeometrySource(new CityCoordinatesService())
        ]);
    }
}
