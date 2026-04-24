using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.Infrastructure.Services;
using WeatherPlanner.Plugins;

namespace WeatherPlanner.Tests;

public class WeatherPluginTests
{
    [Fact]
    public async Task ShouldMergeStandardParametersAndReturnStructuredResult()
    {
        var service = new FakeWeatherQueryService();
        var plugin = new WeatherPlugin(service, new WeatherSeriesProcessingService(), new WeatherUnitConversionService(), NullLogger<WeatherPlugin>.Instance);

        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["days"] = 3
            },
            StandardParameters = new Dictionary<string, object>
            {
                ["city"] = "北京",
                ["timeType"] = "forecast"
            }
        });

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);

        var payload = Assert.IsType<WeatherQueryResult>(result.Data);
        Assert.Equal("Beijing", payload.LocationName);
        Assert.NotNull(payload.RequestedTask);
        Assert.Equal("北京", payload.RequestedTask!.Target.City);
        Assert.Equal("forecast", payload.RequestedTask.QueryMode);
        Assert.Equal(3, service.LastParameters["days"]);
        Assert.Equal("北京", service.LastStandardParameters["city"]);
        Assert.NotNull(service.LastTaskRequest);
        Assert.Equal("北京", service.LastTaskRequest!.Target.City);
        Assert.Equal("forecast", service.LastTaskRequest.QueryMode);
    }

    [Fact]
    public async Task ShouldReturnFriendlyFailureForUnknownCity()
    {
        var plugin = new WeatherPlugin(
            new ErrorWeatherQueryService("City '未知城市' not found in coordinate database."),
            new WeatherSeriesProcessingService(),
            new WeatherUnitConversionService(),
            NullLogger<WeatherPlugin>.Instance);

        var result = await plugin.ExecuteAsync(new PluginContext
        {
            Parameters = new Dictionary<string, object>
            {
                ["city"] = "未知城市"
            }
        });

        Assert.False(result.IsSuccess);
        Assert.Contains("未知城市", result.Error);
    }

    [Fact]
    public async Task ShouldApplyRequestedDailyAggregationBeforeReturningStructuredResult()
    {
        var plugin = new WeatherPlugin(
            new ProcessingWeatherQueryService(),
            new WeatherSeriesProcessingService(),
            new WeatherUnitConversionService(),
            NullLogger<WeatherPlugin>.Instance);

        var result = await plugin.ExecuteAsync(new PluginContext
        {
            UserQuery = "请按日平均重新整理当前结果。",
            WeatherTask = new WeatherTaskRequest
            {
                Target = new WeatherTaskTarget
                {
                    City = "北京",
                    LocationName = "北京市"
                },
                TimeRange = new WeatherTaskTimeRange
                {
                    StartTime = new DateTime(2026, 3, 1),
                    EndTime = new DateTime(2026, 3, 2, 23, 0, 0)
                },
                QueryMode = "historical",
                Granularity = "daily",
                Elements = ["temperature"],
                Processing = new WeatherTaskProcessingOptions
                {
                    Mode = "aggregate_daily",
                    RequestedAggregation = "mean"
                }
            }
        });

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherQueryResult>(result.Data);
        Assert.Equal(2, payload.HourlyData.Count);
        Assert.Equal(
            [new DateTime(2026, 3, 1), new DateTime(2026, 3, 2)],
            payload.HourlyData.Select(static hour => hour.Time).ToArray());
        Assert.Equal("daily", payload.RequestedInterval);
        Assert.Equal(2, payload.ReturnedPointCount);
        Assert.Equal("aggregate_daily", payload.RequestedTask?.Processing.Mode);
    }

    [Fact]
    public async Task ShouldApplySingleTimePointFixedTimeSliceBeforeReturningStructuredResult()
    {
        var plugin = new WeatherPlugin(
            new ProcessingWeatherQueryService(),
            new WeatherSeriesProcessingService(),
            new WeatherUnitConversionService(),
            NullLogger<WeatherPlugin>.Instance);

        var result = await plugin.ExecuteAsync(new PluginContext
        {
            UserQuery = "查询昨天14时北京的温度",
            WeatherTask = new WeatherTaskRequest
            {
                Target = new WeatherTaskTarget
                {
                    City = "北京",
                    LocationName = "北京市"
                },
                TimeRange = new WeatherTaskTimeRange
                {
                    StartTime = new DateTime(2026, 3, 1),
                    EndTime = new DateTime(2026, 3, 1, 23, 0, 0),
                    Mode = "single_time_point",
                    RelativePreset = "yesterday"
                },
                QueryMode = "historical",
                Granularity = "hourly",
                Elements = ["temperature"],
                Processing = new WeatherTaskProcessingOptions
                {
                    Mode = "fixed_time_slice",
                    FixedTimeSlice = "14:00"
                }
            }
        });

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherQueryResult>(result.Data);
        Assert.Single(payload.HourlyData);
        Assert.Equal(new DateTime(2026, 3, 1, 14, 0, 0), payload.HourlyData[0].Time);
        Assert.Equal("fixed_time_slice", payload.RequestedInterval);
        Assert.Equal(1, payload.ReturnedPointCount);
        Assert.Equal("fixed_time_slice", payload.RequestedTask?.Processing.Mode);
        Assert.Equal("14:00", payload.RequestedTask?.Processing.FixedTimeSlice);
    }

    [Fact]
    public async Task ShouldConvertWindSpeedToDefaultMetersPerSecondForDisplay()
    {
        var plugin = new WeatherPlugin(
            new WindSpeedWeatherQueryService(),
            new WeatherSeriesProcessingService(),
            new WeatherUnitConversionService(),
            NullLogger<WeatherPlugin>.Instance);

        var result = await plugin.ExecuteAsync(new PluginContext
        {
            WeatherTask = new WeatherTaskRequest
            {
                Target = new WeatherTaskTarget { City = "上海", LocationName = "上海市" },
                TimeRange = new WeatherTaskTimeRange
                {
                    StartTime = new DateTime(2026, 4, 21),
                    EndTime = new DateTime(2026, 4, 21, 23, 0, 0)
                },
                QueryMode = "forecast",
                Granularity = "hourly",
                Elements = ["wind_speed"]
            }
        });

        Assert.True(result.IsSuccess);
        var payload = Assert.IsType<WeatherQueryResult>(result.Data);
        Assert.Single(payload.HourlyData);
        Assert.NotNull(payload.HourlyData[0].WindSpeed);
        Assert.InRange(payload.HourlyData[0].WindSpeed!.Value, 9.99d, 10.01d);
        Assert.Contains("m/s", payload.Summary);
    }

    private sealed class FakeWeatherQueryService : IWeatherQueryService
    {
        public IDictionary<string, object> LastParameters { get; private set; } = new Dictionary<string, object>();
        public IDictionary<string, object> LastStandardParameters { get; private set; } = new Dictionary<string, object>();
        public WeatherTaskRequest? LastTaskRequest { get; private set; }

        public WeatherTaskRequest BuildTaskRequest(IDictionary<string, object> parameters, IDictionary<string, object>? standardParameters = null, string? userQuery = null)
        {
            LastParameters = new Dictionary<string, object>(parameters);
            LastStandardParameters = standardParameters == null
                ? new Dictionary<string, object>()
                : new Dictionary<string, object>(standardParameters);

            LastTaskRequest = WeatherTaskRequestFactory.FromParameters(parameters, standardParameters, userQuery);
            return LastTaskRequest;
        }

        public Task<WeatherQueryResult> QueryAsync(IDictionary<string, object> parameters, IDictionary<string, object>? standardParameters = null, CancellationToken cancellationToken = default)
        {
            var taskRequest = BuildTaskRequest(parameters, standardParameters);
            return QueryAsync(taskRequest, cancellationToken);
        }

        public Task<WeatherQueryResult> QueryAsync(WeatherTaskRequest taskRequest, CancellationToken cancellationToken = default)
        {
            LastTaskRequest = taskRequest;

            return Task.FromResult(new WeatherQueryResult
            {
                Success = true,
                SourceName = "Open-Meteo",
                City = "北京",
                LocationName = "Beijing",
                TimeType = WeatherTimeType.Forecast,
                StartTime = taskRequest.TimeRange.StartTime ?? DateTime.UtcNow.Date,
                EndTime = taskRequest.TimeRange.EndTime ?? DateTime.UtcNow.Date.AddDays(2),
                RequestedTask = taskRequest,
                RequestedElements = taskRequest.Elements.ToArray(),
                Summary = "Beijing 3 day forecast"
            });
        }
    }

    private sealed class ErrorWeatherQueryService : IWeatherQueryService
    {
        private readonly string _error;

        public ErrorWeatherQueryService(string error)
        {
            _error = error;
        }

        public WeatherTaskRequest BuildTaskRequest(IDictionary<string, object> parameters, IDictionary<string, object>? standardParameters = null, string? userQuery = null)
        {
            return WeatherTaskRequestFactory.FromParameters(parameters, standardParameters, userQuery);
        }

        public Task<WeatherQueryResult> QueryAsync(IDictionary<string, object> parameters, IDictionary<string, object>? standardParameters = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(WeatherQueryResult.Failure("Resolver", _error));
        }

        public Task<WeatherQueryResult> QueryAsync(WeatherTaskRequest taskRequest, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(WeatherQueryResult.Failure("Resolver", _error));
        }
    }

    private sealed class ProcessingWeatherQueryService : IWeatherQueryService
    {
        public WeatherTaskRequest BuildTaskRequest(IDictionary<string, object> parameters, IDictionary<string, object>? standardParameters = null, string? userQuery = null)
        {
            return WeatherTaskRequestFactory.FromParameters(parameters, standardParameters, userQuery);
        }

        public Task<WeatherQueryResult> QueryAsync(IDictionary<string, object> parameters, IDictionary<string, object>? standardParameters = null, CancellationToken cancellationToken = default)
        {
            return QueryAsync(BuildTaskRequest(parameters, standardParameters), cancellationToken);
        }

        public Task<WeatherQueryResult> QueryAsync(WeatherTaskRequest taskRequest, CancellationToken cancellationToken = default)
        {
            var startTime = taskRequest.TimeRange.StartTime ?? new DateTime(2026, 3, 1);
            var endTime = taskRequest.TimeRange.EndTime ?? startTime.AddHours(47);
            var totalHours = Math.Max((int)Math.Floor((endTime - startTime).TotalHours) + 1, 1);

            var hourlyData = Enumerable.Range(0, totalHours)
                .Select(offset => new HourlyWeatherData
                {
                    Time = startTime.AddHours(offset),
                    Temperature = offset
                })
                .ToList();

            var result = new WeatherQueryResult
            {
                Success = true,
                SourceName = "Open-Meteo",
                City = "北京",
                LocationName = "北京市",
                TimeType = WeatherTimeType.Historical,
                StartTime = startTime,
                EndTime = endTime,
                RequestedTask = taskRequest,
                RequestedElements = ["temperature"],
                Summary = "Beijing historical temperatures",
                HourlyData = hourlyData
            };

            result.UpdateCoverageMetadata();
            return Task.FromResult(result);
        }
    }

    private sealed class WindSpeedWeatherQueryService : IWeatherQueryService
    {
        public WeatherTaskRequest BuildTaskRequest(IDictionary<string, object> parameters, IDictionary<string, object>? standardParameters = null, string? userQuery = null)
        {
            return WeatherTaskRequestFactory.FromParameters(parameters, standardParameters, userQuery);
        }

        public Task<WeatherQueryResult> QueryAsync(IDictionary<string, object> parameters, IDictionary<string, object>? standardParameters = null, CancellationToken cancellationToken = default)
        {
            return QueryAsync(BuildTaskRequest(parameters, standardParameters), cancellationToken);
        }

        public Task<WeatherQueryResult> QueryAsync(WeatherTaskRequest taskRequest, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new WeatherQueryResult
            {
                Success = true,
                SourceName = "Open-Meteo",
                City = "上海",
                LocationName = "上海市",
                TimeType = WeatherTimeType.Forecast,
                StartTime = taskRequest.TimeRange.StartTime ?? new DateTime(2026, 4, 21),
                EndTime = taskRequest.TimeRange.EndTime ?? new DateTime(2026, 4, 21, 23, 0, 0),
                RequestedTask = taskRequest,
                RequestedElements = taskRequest.Elements.ToArray(),
                HourlyData =
                [
                    new HourlyWeatherData
                    {
                        Time = new DateTime(2026, 4, 21, 10, 0, 0),
                        WindSpeed = 10
                    }
                ]
            });
        }
    }
}
