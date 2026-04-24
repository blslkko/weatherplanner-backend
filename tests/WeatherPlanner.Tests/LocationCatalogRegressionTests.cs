using WeatherPlanner.DataSources;

namespace WeatherPlanner.Tests;

public class LocationCatalogRegressionTests
{
    [Fact]
    public void ShouldResolveQinhuangdaoAirportAliasToCanonicalCity()
    {
        var canonical = LocationCatalog.ResolveCanonicalCityName("秦皇岛机场");

        Assert.Equal("秦皇岛市", canonical);
    }

    [Fact]
    public void ShouldFindAirportMentionInsideNaturalLanguageQuery()
    {
        var mentions = LocationCatalog.FindMentions("提供秦皇岛机场下周降水量的预测，并生成报告");

        var mention = Assert.Single(mentions);
        Assert.Equal("秦皇岛机场", mention.MatchedText);
        Assert.Equal("秦皇岛市", mention.CanonicalCityName);
    }

    [Fact]
    public void ShouldNotFallbackToBeijingForUnknownLocation()
    {
        var resolved = LocationCatalog.TryResolve("火星基地一号", out var record);

        Assert.False(resolved);
        Assert.Null(record);
    }
}
