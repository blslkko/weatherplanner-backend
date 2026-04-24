using WeatherPlanner.DataSources;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class WeatherSeriesProcessingServiceTests
{
    [Fact]
    public void ProcessShouldSliceHourlySeriesAtFixedTime()
    {
        var service = new WeatherSeriesProcessingService();
        var source = new WeatherQueryResult
        {
            Success = true,
            City = "北京",
            RequestedElements = ["temperature"],
            HourlyData = Enumerable.Range(0, 48)
                .Select(index => new HourlyWeatherData
                {
                    Time = new DateTime(2026, 3, 1).AddHours(index),
                    Temperature = index
                })
                .ToList(),
            StartTime = new DateTime(2026, 3, 1),
            EndTime = new DateTime(2026, 3, 2, 23, 0, 0)
        };

        var processed = service.Process(source, "查询过去2天气温，只取每天14时", "hourly");

        Assert.Equal("fixed_time_slice", processed.EffectiveGranularity);
        Assert.Equal("fixed_time_slice", processed.WeatherResult.RequestedInterval);
        Assert.Equal(2, processed.WeatherResult.HourlyData.Count);
        Assert.All(processed.WeatherResult.HourlyData, hour => Assert.Equal(14, hour.Time.Hour));
        Assert.Contains("fixed_time_slice:14:00", processed.AppliedTransformations);
        Assert.Contains("fixed-time slice records", processed.WeatherResult.Summary);
    }

    [Fact]
    public void ProcessShouldHonorRequestedTaskFixedTimeSliceForSingleTimePointQuery()
    {
        var service = new WeatherSeriesProcessingService();
        var source = new WeatherQueryResult
        {
            Success = true,
            City = "北京",
            LocationName = "北京市",
            RequestedElements = ["temperature"],
            RequestedTask = new WeatherTaskRequest
            {
                Processing = new WeatherTaskProcessingOptions
                {
                    Mode = "fixed_time_slice",
                    FixedTimeSlice = "14:00"
                }
            },
            HourlyData = Enumerable.Range(0, 24)
                .Select(index => new HourlyWeatherData
                {
                    Time = new DateTime(2026, 4, 19).AddHours(index),
                    Temperature = 20 + index
                })
                .ToList(),
            StartTime = new DateTime(2026, 4, 19),
            EndTime = new DateTime(2026, 4, 19, 23, 0, 0)
        };

        var processed = service.Process(source, "查询昨天14时北京的温度", "fixed_time_slice");

        Assert.Equal("fixed_time_slice", processed.EffectiveGranularity);
        Assert.Equal("fixed_time_slice", processed.WeatherResult.RequestedInterval);
        Assert.Single(processed.WeatherResult.HourlyData);
        Assert.Equal(new DateTime(2026, 4, 19, 14, 0, 0), processed.WeatherResult.HourlyData[0].Time);
        Assert.Equal(34d, processed.WeatherResult.HourlyData[0].Temperature);
        Assert.Equal(1, processed.WeatherResult.ReturnedPointCount);
        Assert.Contains("fixed_time_slice:14:00", processed.AppliedTransformations);
        Assert.Contains("2026-04-19 14:00", processed.WeatherResult.Summary);
    }

    [Fact]
    public void ProcessShouldResampleHourlySeriesToDaily()
    {
        var service = new WeatherSeriesProcessingService();
        var source = new WeatherQueryResult
        {
            Success = true,
            City = "北京",
            RequestedElements = ["temperature", "precipitation"],
            HourlyData = Enumerable.Range(0, 48)
                .Select(index => new HourlyWeatherData
                {
                    Time = new DateTime(2026, 3, 1).AddHours(index),
                    Temperature = 10 + (index % 24),
                    Precipitation = 1
                })
                .ToList(),
            StartTime = new DateTime(2026, 3, 1),
            EndTime = new DateTime(2026, 3, 2, 23, 0, 0)
        };

        var processed = service.Process(source, "查询过去2天气温并画图", "daily");

        Assert.Equal("daily", processed.EffectiveGranularity);
        Assert.Equal("daily", processed.WeatherResult.RequestedInterval);
        Assert.Equal(2, processed.WeatherResult.HourlyData.Count);
        Assert.Equal(2, processed.WeatherResult.DailyData.Count);
        Assert.Contains("resample_daily:mean", processed.AppliedTransformations);
        Assert.All(processed.WeatherResult.HourlyData, hour => Assert.Equal(1d, hour.Precipitation));
        Assert.All(processed.WeatherResult.DailyData, day =>
        {
            Assert.True(day.TemperatureAvg.HasValue);
            Assert.True(day.TemperatureMax.HasValue);
            Assert.True(day.TemperatureMin.HasValue);
        });
    }

    [Fact]
    public void ProcessShouldAggregateHourlySeriesToWeekly()
    {
        var service = new WeatherSeriesProcessingService();
        var source = new WeatherQueryResult
        {
            Success = true,
            City = "北京",
            RequestedElements = ["precipitation"],
            HourlyData = Enumerable.Range(0, 24 * 21)
                .Select(index => new HourlyWeatherData
                {
                    Time = new DateTime(2026, 3, 2).AddHours(index),
                    Precipitation = 1
                })
                .ToList(),
            StartTime = new DateTime(2026, 3, 2),
            EndTime = new DateTime(2026, 3, 22, 23, 0, 0)
        };

        var processed = service.Process(source, "查询过去3周降水，按周平均", "weekly");

        Assert.Equal("weekly", processed.EffectiveGranularity);
        Assert.Equal("weekly", processed.WeatherResult.RequestedInterval);
        Assert.Equal(3, processed.WeatherResult.HourlyData.Count);
        Assert.Contains("resample_weekly:mean", processed.AppliedTransformations);
        Assert.All(processed.WeatherResult.HourlyData, hour => Assert.Equal(1d, hour.Precipitation));
    }
}
