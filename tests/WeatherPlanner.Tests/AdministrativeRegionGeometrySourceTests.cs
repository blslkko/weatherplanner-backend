using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.DataSources.RegionGeometry;

namespace WeatherPlanner.Tests;

public class AdministrativeRegionGeometrySourceTests
{
    [Fact]
    public void TryResolveShouldUseAdministrativeCatalogForNamedAdministrativeRegion()
    {
        var source = new AdministrativeRegionGeometrySource(new CityCoordinatesService());

        var success = source.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.Administrative,
            Name = "广东省"
        }, out var geometry);

        Assert.True(success);
        Assert.Equal("administrative_catalog_bbox", geometry.Strategy);
        Assert.False(geometry.IsApproximate);
        Assert.Equal("guangdong", geometry.Metadata["administrativeCode"]);
        Assert.True(geometry.Members.Count >= 3);
        Assert.Contains(geometry.Members, static member => member.HasCoordinate);
        Assert.Contains(geometry.Members, static member => member.HasWindow);
    }
}
