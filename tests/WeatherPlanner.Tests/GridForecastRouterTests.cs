using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Tests;

public class GridForecastRouterTests
{
    [Fact]
    public async Task QueryGridDataAsyncShouldPreferLowerPriorityMatchingSource()
    {
        var router = new GridForecastRouter(
        [
            new FakeGridForecastDataSource("slow", priority: 20, supportedRegionTypes: [RegionTypes.Administrative]),
            new FakeGridForecastDataSource("fast", priority: 10, supportedRegionTypes: [RegionTypes.Administrative])
        ]);

        var result = await router.QueryGridDataAsync(new RegionalGridDataRequest
        {
            Region = new RegionSelector
            {
                RegionType = RegionTypes.Administrative,
                Name = "北京市"
            },
            TimeType = WeatherTimeType.Forecast,
            StartTime = new DateTime(2026, 4, 21),
            EndTime = new DateTime(2026, 4, 21, 3, 0, 0),
            RequestedInterval = "hourly",
            RequiredParameters = ["temperature"]
        });

        Assert.True(result.Success);
        Assert.Equal("fast", result.SourceName);
    }

    private sealed class FakeGridForecastDataSource : IGridForecastDataSource
    {
        public FakeGridForecastDataSource(string name, int priority, IReadOnlyCollection<string> supportedRegionTypes)
        {
            Name = name;
            Priority = priority;
            SupportedRegionTypes = supportedRegionTypes;
        }

        public string Name { get; }
        public int Priority { get; }
        public bool IsAvailable => true;
        public IReadOnlyCollection<string> SupportedRegionTypes { get; }
        public IReadOnlyCollection<string> SupportedTimeTypes => ["Forecast"];
        public IReadOnlyCollection<string> SupportedElements => ["temperature"];

        public bool Supports(RegionalWeatherQueryRequest request) => true;

        public Task<RegionalWeatherQueryResult> QueryAsync(RegionalWeatherQueryRequest request, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<RegionalGridDataBundle> QueryGridDataAsync(RegionalGridDataRequest request, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new RegionalGridDataBundle
            {
                Success = true,
                SourceName = Name,
                Region = request.Region,
                TimeType = request.TimeType,
                StartTime = request.StartTime,
                EndTime = request.EndTime,
                RequestedInterval = request.RequestedInterval,
                RequestedElements = request.RequiredParameters,
                GridSlices =
                [
                    new RegionalGridSlice
                    {
                        ValidTime = request.StartTime,
                        Element = "temperature"
                    }
                ]
            });
        }
    }
}
