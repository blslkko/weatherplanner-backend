using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Tests;

public class AdministrativeRegionCatalogTests
{
    [Fact]
    public void TryResolveShouldFindAdministrativeRegionByChineseAlias()
    {
        var success = AdministrativeRegionCatalog.TryResolve("广东未来三天区域降水", out var record);

        Assert.True(success);
        Assert.NotNull(record);
        Assert.Equal("guangdong", record!.Code);
        Assert.Equal("广东省", record.DisplayName);
    }

    [Fact]
    public void BuildMembersShouldProjectAdministrativeSubregions()
    {
        var record = Assert.Single(AdministrativeRegionCatalog.Records, static item => item.Code == "beijing");
        var members = AdministrativeRegionCatalog.BuildMembers(record);

        Assert.NotEmpty(members);
        Assert.Contains(members, static member => member.Name == "东城区");
        Assert.Contains(members, static member => member.Code == "dongcheng");
    }
}
