using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.Plugins;

namespace WeatherPlanner.Tests;

public class RegionalWeatherPluginTests
{
    [Fact]
    public async Task ShouldReturnStructuredRegionalResult()
    {
        var service = new FakeRegionalWeatherQueryService();
        var plugin = new RegionalWeatherPlugin(service, NullLogger<RegionalWeatherPlugin>.Instance);

        var result = await plugin.ExecuteAsync(new WeatherPlanner.Core.Interfaces.PluginContext
        {
            UserQuery = "查询北京市区域未来3天温度时间序列",
            Parameters = new Dictionary<string, object>
            {
                ["regionType"] = "administrative",
                ["regionName"] = "北京市",
                ["regionalViewMode"] = "regional_timeseries",
                ["regionalProcessingMode"] = "regional_timeseries",
                ["timeType"] = "forecast",
                ["days"] = 3,
                ["requiredParameters"] = new[] { "temperature" }
            }
        });

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<RegionalWeatherQueryResult>(result.Data);
        Assert.Equal("北京市", payload.Region.Name);
        Assert.Equal("administrative", payload.Region.RegionType);
        Assert.Equal("regional_timeseries", payload.RequestedTask?.DeliveryMode);
        Assert.Equal("forecast", service.LastTaskRequest?.QueryMode);
        Assert.Single(payload.TimeSeries);
    }

    private sealed class FakeRegionalWeatherQueryService : IRegionalWeatherQueryService
    {
        public RegionalWeatherTaskRequest? LastTaskRequest { get; private set; }

        public RegionalWeatherTaskRequest BuildTaskRequest(
            IDictionary<string, object> parameters,
            IDictionary<string, object>? standardParameters = null,
            string? userQuery = null)
        {
            LastTaskRequest = RegionalWeatherTaskRequestFactory.FromParameters(parameters, standardParameters, userQuery);
            return LastTaskRequest;
        }

        public Task<RegionalWeatherQueryResult> QueryAsync(
            IDictionary<string, object> parameters,
            IDictionary<string, object>? standardParameters = null,
            CancellationToken cancellationToken = default)
        {
            return QueryAsync(BuildTaskRequest(parameters, standardParameters), cancellationToken);
        }

        public Task<RegionalWeatherQueryResult> QueryAsync(
            RegionalWeatherTaskRequest taskRequest,
            CancellationToken cancellationToken = default)
        {
            LastTaskRequest = taskRequest;

            return Task.FromResult(new RegionalWeatherQueryResult
            {
                Success = true,
                SourceName = "FakeRegionalSource",
                Region = taskRequest.Region,
                TimeType = WeatherTimeType.Forecast,
                StartTime = taskRequest.TimeRange.StartTime ?? new DateTime(2026, 4, 21),
                EndTime = taskRequest.TimeRange.EndTime ?? new DateTime(2026, 4, 23),
                RequestedInterval = taskRequest.Granularity,
                RequestedTask = taskRequest,
                RequestedElements = taskRequest.Elements.ToArray(),
                ReturnedElements = taskRequest.Elements.ToArray(),
                TimeSeries =
                [
                    new RegionalSeriesPoint
                    {
                        Time = new DateTime(2026, 4, 21, 0, 0, 0),
                        Values = new Dictionary<string, double?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["temperature"] = 23.5
                        }
                    }
                ],
                Summary = "北京市区域预报时间序列已生成。"
            });
        }
    }
}
