using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Tests;

public class RegionPackCatalogTests
{
    [Fact]
    public void TryResolveShouldFindCatalogRecordByChineseAlias()
    {
        var success = RegionPackCatalog.TryResolve("查询长三角明天降水情况", out var record);

        Assert.True(success);
        Assert.NotNull(record);
        Assert.Equal("yangtze_delta", record!.Code);
        Assert.Equal("长三角", record.DisplayName);
        Assert.NotEmpty(record.Members);
    }

    [Fact]
    public void BuildMembersShouldProjectCatalogMembersIntoRegionSelectorMembers()
    {
        var record = Assert.Single(RegionPackCatalog.Records, static item => item.Code == "jingjinji");
        var members = RegionPackCatalog.BuildMembers(record);

        Assert.NotEmpty(members);
        Assert.Contains(members, static member => member.Name == "北京市");
        Assert.Contains(members, static member => member.Code == "beijing");
    }
}
