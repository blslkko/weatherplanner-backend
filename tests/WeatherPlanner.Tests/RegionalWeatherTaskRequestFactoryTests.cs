using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Tests;

public class RegionalWeatherTaskRequestFactoryTests
{
    [Fact]
    public void FromParametersShouldPopulateAdministrativeCatalogMetadata()
    {
        var task = RegionalWeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["regionType"] = "administrative",
                ["regionName"] = "广东省"
            },
            userQuery: "查询广东省区域未来三天降水");

        Assert.Equal("administrative", task.Region.RegionType);
        Assert.Equal("guangdong", task.Region.AdminCode);
        Assert.NotEmpty(task.Region.Members);
        Assert.Contains(task.Region.Members, static member => member.Name == "广州市");
    }
}
