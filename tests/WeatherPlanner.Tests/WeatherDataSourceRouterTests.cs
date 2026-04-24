using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Tests;

public class WeatherDataSourceRouterTests
{
    [Fact]
    public async Task ShouldFailOverToSecondarySourceForRealtimeQueries()
    {
        var router = new WeatherDataSourceRouter(
            [
                new FakeDataSource("WeatherAPI", 10, WeatherTimeType.RealTime, shouldFail: true),
                new FakeDataSource("Open-Meteo", 20, WeatherTimeType.RealTime, shouldFail: false)
            ],
            new WeatherDataSourcePrioritiesConfiguration
            {
                TimeTypePriorities = new Dictionary<string, Dictionary<string, int>>
                {
                    ["RealTime"] = new()
                    {
                        ["WeatherAPI"] = 10,
                        ["Open-Meteo"] = 20
                    }
                }
            },
            NullLogger<WeatherDataSourceRouter>.Instance);

        var result = await router.QueryWithFailoverAsync(new WeatherQueryRequest
        {
            City = "北京",
            LocationName = "Beijing",
            Latitude = 39.9,
            Longitude = 116.4,
            TimeType = WeatherTimeType.RealTime,
            StartTime = DateTime.UtcNow,
            EndTime = DateTime.UtcNow
        });

        Assert.True(result.Success);
        Assert.Equal("Open-Meteo", result.SourceName);
    }

    [Fact]
    public async Task ShouldPreferOpenMeteoForHistoricalQueries()
    {
        var router = new WeatherDataSourceRouter(
            [
                new FakeDataSource("WeatherAPI", 10, WeatherTimeType.RealTime, shouldFail: false),
                new FakeDataSource("Open-Meteo", 20, WeatherTimeType.Historical, shouldFail: false)
            ],
            new WeatherDataSourcePrioritiesConfiguration
            {
                TimeTypePriorities = new Dictionary<string, Dictionary<string, int>>
                {
                    ["Historical"] = new()
                    {
                        ["Open-Meteo"] = 10
                    }
                }
            },
            NullLogger<WeatherDataSourceRouter>.Instance);

        var result = await router.QueryWithFailoverAsync(new WeatherQueryRequest
        {
            City = "上海",
            LocationName = "Shanghai",
            Latitude = 31.2,
            Longitude = 121.4,
            TimeType = WeatherTimeType.Historical,
            StartTime = DateTime.UtcNow.AddDays(-7),
            EndTime = DateTime.UtcNow.AddDays(-1)
        });

        Assert.True(result.Success);
        Assert.Equal("Open-Meteo", result.SourceName);
    }

    private sealed class FakeDataSource : IWeatherDataSource
    {
        private readonly WeatherTimeType _supportedTimeType;
        private readonly bool _shouldFail;

        public FakeDataSource(string name, int priority, WeatherTimeType supportedTimeType, bool shouldFail)
        {
            Name = name;
            Priority = priority;
            _supportedTimeType = supportedTimeType;
            _shouldFail = shouldFail;
        }

        public string Name { get; }
        public int Priority { get; }
        public bool IsAvailable => true;
        public bool SupportsTimeType(WeatherTimeType timeType) => timeType == _supportedTimeType;
        public bool SupportsTimeRange(DateTime startTime, DateTime endTime) => true;

        public Task<WeatherQueryResult> QueryAsync(WeatherQueryRequest request, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_shouldFail
                ? WeatherQueryResult.Failure(Name, "forced failure")
                : new WeatherQueryResult
                {
                    Success = true,
                    SourceName = Name,
                    LocationName = request.LocationName,
                    City = request.City,
                    TimeType = request.TimeType
                });
        }
    }
}
