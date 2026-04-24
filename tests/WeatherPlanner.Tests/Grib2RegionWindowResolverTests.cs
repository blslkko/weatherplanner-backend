using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.DataSources.Grib2;
using WeatherPlanner.DataSources.RegionGeometry;

namespace WeatherPlanner.Tests;

public class Grib2RegionWindowResolverTests
{
    [Fact]
    public void TryResolveShouldPreferExplicitBoundingBox()
    {
        var resolver = CreateResolver();

        var success = resolver.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.BoundingBox,
            BoundingBox = new RegionalBoundingBox
            {
                MinLatitude = 39,
                MinLongitude = 116,
                MaxLatitude = 41,
                MaxLongitude = 118
            }
        }, out var window, out var errorMessage);

        Assert.True(success);
        Assert.Null(errorMessage);
        Assert.False(window.IsApproximate);
        Assert.Equal("explicit_bbox", window.Strategy);
        Assert.Equal("explicit", window.Metadata["source"]);
    }

    [Fact]
    public void TryResolveShouldPreferAdministrativeCatalogForKnownAdministrativeRegion()
    {
        var resolver = CreateResolver();

        var success = resolver.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.Administrative,
            Name = "北京"
        }, out var window, out var errorMessage);

        Assert.True(success);
        Assert.Null(errorMessage);
        Assert.False(window.IsApproximate);
        Assert.Equal("administrative_catalog_bbox", window.Strategy);
        Assert.Equal("administrative_catalog", window.Metadata["source"]);
        Assert.Equal("beijing", window.Metadata["administrativeCode"]);
    }

    [Fact]
    public void TryResolveShouldCombineRegionPackMembers()
    {
        var resolver = CreateResolver();

        var success = resolver.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.RegionPack,
            Members =
            [
                new RegionMember { Name = "北京", Code = "bj" },
                new RegionMember { Name = "天津", Code = "tj" }
            ]
        }, out var window, out var errorMessage);

        Assert.True(success);
        Assert.Null(errorMessage);
        Assert.True(window.IsApproximate);
        Assert.Equal("region_pack_members", window.Strategy);
        Assert.Equal("catalog", window.Metadata["source"]);
        Assert.Equal(2, window.Members.Count);
    }

    [Fact]
    public void TryResolveShouldExpandCatalogBackedRegionPackCode()
    {
        var resolver = CreateResolver();

        var success = resolver.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.RegionPack,
            RegionPackCode = "yangtze_delta",
            Name = "长三角"
        }, out var window, out var errorMessage);

        Assert.True(success);
        Assert.Null(errorMessage);
        Assert.Equal("region_pack_members", window.Strategy);
        Assert.Equal("catalog", window.Metadata["source"]);
        Assert.True(window.Members.Count >= 3);
        Assert.Contains(window.Members, static member => member.Name == "上海市");
    }

    private static Grib2RegionWindowResolver CreateResolver()
    {
        return new Grib2RegionWindowResolver(
            new RegionGeometryResolver(
            [
                new ExplicitRegionGeometrySource(),
                new AdministrativeRegionGeometrySource(new CityCoordinatesService()),
                new CatalogRegionGeometrySource(new CityCoordinatesService())
            ]));
    }
}
