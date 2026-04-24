using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Tests;

public class WeatherTaskRequestFactoryTests
{
    [Fact]
    public void ShouldBuildHourlyForecastTaskFromCityAndRelativeDate()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>
            {
                ["days"] = 1
            },
            new Dictionary<string, object>
            {
                ["city"] = "上海",
                ["timeType"] = "forecast"
            },
            "查询明日上海天气");

        Assert.Equal("上海", task.Target.City);
        Assert.Equal("forecast", task.QueryMode);
        Assert.Equal("hourly", task.Granularity);
        Assert.True(task.TimeRange.StartTime.HasValue);
        Assert.True(task.TimeRange.EndTime.HasValue);
        Assert.Contains("temperature", task.Elements);
    }

    [Fact]
    public void ShouldBuildCoordinateTaskFromNaturalLanguage()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询经度119.60°E,纬度39.93°N地点明日的天气");

        Assert.Equal(39.93, task.Target.Latitude);
        Assert.Equal(119.60, task.Target.Longitude);
        Assert.Equal("forecast", task.QueryMode);
        Assert.True(task.TimeRange.StartTime.HasValue);
        Assert.True(task.TimeRange.EndTime.HasValue);
    }

    [Fact]
    public void ShouldResolveLastWeekToPreviousFullWeek()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询北京上周天气");

        Assert.Equal("historical", task.QueryMode);
        Assert.Equal("calendar_period", task.TimeRange.Mode);
        Assert.Equal("last_week", task.TimeRange.RelativePreset);
        Assert.True(task.TimeRange.StartTime.HasValue);
        Assert.True(task.TimeRange.EndTime.HasValue);
        Assert.Equal(DayOfWeek.Monday, task.TimeRange.StartTime.Value.DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, task.TimeRange.EndTime.Value.DayOfWeek);
    }

    [Fact]
    public void ShouldTreatYesterdayQueryAsHistorical()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询北京昨天的天气情况");

        Assert.Equal("historical", task.QueryMode);
        Assert.True(task.TimeRange.StartTime.HasValue);
        Assert.True(task.TimeRange.EndTime.HasValue);
        Assert.Equal(task.TimeRange.StartTime.Value.Date, task.TimeRange.EndTime.Value.Date);
        Assert.Equal(DateTime.Now.Date.AddDays(-1), task.TimeRange.StartTime.Value.Date);
    }

    [Fact]
    public void ShouldTreatFutureSpecificDateAsForecast()
    {
        var futureDate = DateTime.Now.Date.AddDays(30);
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            $"查询北京{futureDate.Month}月{futureDate.Day}日的天气，并生成报告");

        Assert.Equal("forecast", task.QueryMode);
        Assert.True(task.TimeRange.StartTime.HasValue);
        Assert.True(task.TimeRange.EndTime.HasValue);
        Assert.Equal(task.TimeRange.StartTime.Value.Date, task.TimeRange.EndTime.Value.Date);
    }

    [Fact]
    public void ShouldBuildCoordinateTaskFromChineseDirectionalCoordinates()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询东经119.07、北纬39.67这个位置明天的天气");

        Assert.Equal(39.67, task.Target.Latitude);
        Assert.Equal(119.07, task.Target.Longitude);
        Assert.Equal("forecast", task.QueryMode);
        Assert.True(task.TimeRange.StartTime.HasValue);
        Assert.Equal(DateTime.Now.Date.AddDays(1), task.TimeRange.StartTime.Value.Date);
    }

    [Fact]
    public void ShouldInferVisibilityUvAndCloudCoverElementsFromNaturalLanguage()
    {
        var visibilityTask = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询北京下周能见度");

        var uvTask = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询北京下周紫外线");

        var cloudTask = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询北京下周云量");

        Assert.Contains("visibility", visibilityTask.Elements);
        Assert.Contains("uv_index", uvTask.Elements);
        Assert.Contains("cloud_cover", cloudTask.Elements);
    }

    [Fact]
    public void ShouldResolveFutureThreeWeeksAsTwentyOneDayForecastWindow()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询北京未来3周的能见度");

        Assert.Equal("forecast", task.QueryMode);
        Assert.Equal("relative_period", task.TimeRange.Mode);
        Assert.Equal("forecast_21_days", task.TimeRange.RelativePreset);
        Assert.True(task.TimeRange.StartTime.HasValue);
        Assert.True(task.TimeRange.EndTime.HasValue);
        Assert.Equal(20, (task.TimeRange.EndTime.Value.Date - task.TimeRange.StartTime.Value.Date).Days);
        Assert.Contains("visibility", task.Elements);
    }

    [Fact]
    public void ShouldResolvePastThreeWeeksAsTwentyOneDayHistoricalWindow()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询北京过去3周的能见度");

        Assert.Equal("historical", task.QueryMode);
        Assert.Equal("relative_period", task.TimeRange.Mode);
        Assert.Equal("past_21_days", task.TimeRange.RelativePreset);
        Assert.True(task.TimeRange.StartTime.HasValue);
        Assert.True(task.TimeRange.EndTime.HasValue);
        Assert.Equal(20, (task.TimeRange.EndTime.Value.Date - task.TimeRange.StartTime.Value.Date).Days);
        Assert.Contains("visibility", task.Elements);
    }

    [Fact]
    public void ShouldResolvePastSixMonthsAsOneHundredEightyDayHistoricalWindow()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询北京过去6个月的气温");

        Assert.Equal("historical", task.QueryMode);
        Assert.Equal("relative_period", task.TimeRange.Mode);
        Assert.Equal("past_180_days", task.TimeRange.RelativePreset);
        Assert.True(task.TimeRange.StartTime.HasValue);
        Assert.True(task.TimeRange.EndTime.HasValue);
        Assert.Equal(179, (task.TimeRange.EndTime.Value.Date - task.TimeRange.StartTime.Value.Date).Days);
        Assert.Contains("temperature", task.Elements);
    }

    [Fact]
    public void ShouldResolveLastYearMonthQueryAsCalendarMonthHistoricalWindow()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询上海去年2月的温度");

        var expectedYear = DateTime.Now.Year - 1;
        Assert.Equal("historical", task.QueryMode);
        Assert.Equal("calendar_period", task.TimeRange.Mode);
        Assert.Equal("last_year_month_02", task.TimeRange.RelativePreset);
        Assert.Equal(new DateTime(expectedYear, 2, 1, 0, 0, 0), task.TimeRange.StartTime);
        Assert.Equal(new DateTime(expectedYear, 2, DateTime.DaysInMonth(expectedYear, 2), 23, 0, 0), task.TimeRange.EndTime);
        Assert.Contains("temperature", task.Elements);
    }

    [Fact]
    public void ShouldInferFixedTimeSliceProcessingFromNaturalLanguage()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询过去1个月气温，只取每天14时");

        Assert.Equal("fixed_time_slice", task.Processing.Mode);
        Assert.Equal("14:00", task.Processing.FixedTimeSlice);
        Assert.Equal("hourly", task.Granularity);
    }

    [Fact]
    public void ShouldTreatYesterdaySpecificHourAsSingleDayFixedTimeSlice()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询昨天14时北京的温度");

        Assert.Equal("historical", task.QueryMode);
        Assert.Equal("single_time_point", task.TimeRange.Mode);
        Assert.Equal("yesterday", task.TimeRange.RelativePreset);
        Assert.Equal(DateTime.Now.Date.AddDays(-1), task.TimeRange.StartTime!.Value.Date);
        Assert.Equal(DateTime.Now.Date.AddDays(-1), task.TimeRange.EndTime!.Value.Date);
        Assert.Equal("fixed_time_slice", task.Processing.Mode);
        Assert.Equal("14:00", task.Processing.FixedTimeSlice);
        Assert.Contains("temperature", task.Elements);
    }

    [Fact]
    public void ShouldTreatTomorrowSpecificHourAsSingleDayFixedTimeSlice()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "帮我查询明日北京14时的温度");

        Assert.Equal("forecast", task.QueryMode);
        Assert.Equal("single_time_point", task.TimeRange.Mode);
        Assert.Equal("tomorrow", task.TimeRange.RelativePreset);
        Assert.Equal(DateTime.Now.Date.AddDays(1), task.TimeRange.StartTime!.Value.Date);
        Assert.Equal(DateTime.Now.Date.AddDays(1), task.TimeRange.EndTime!.Value.Date);
        Assert.Equal("fixed_time_slice", task.Processing.Mode);
        Assert.Equal("14:00", task.Processing.FixedTimeSlice);
        Assert.Contains("temperature", task.Elements);
    }

    [Fact]
    public void ShouldInferDailyAggregationProcessingFromNaturalLanguage()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询过去1个月气温，按日平均");

        Assert.Equal("aggregate_daily", task.Processing.Mode);
        Assert.Equal("mean", task.Processing.RequestedAggregation);
        Assert.Equal("daily", task.Granularity);
    }

    [Fact]
    public void ShouldInferWeeklyAggregationProcessingFromNaturalLanguage()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询过去3个月降水，按周平均");

        Assert.Equal("aggregate_weekly", task.Processing.Mode);
        Assert.Equal("mean", task.Processing.RequestedAggregation);
        Assert.Equal("weekly", task.Granularity);
    }

    [Fact]
    public void ShouldInferFixedTimeSliceProcessingFromEnglishPrompt()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "Please keep only the data at 14:00 each day from the Beijing historical visibility result.");

        Assert.Equal("fixed_time_slice", task.Processing.Mode);
        Assert.Equal("14:00", task.Processing.FixedTimeSlice);
        Assert.Equal("hourly", task.Granularity);
        Assert.Equal("historical", task.QueryMode);
        Assert.Contains("visibility", task.Elements);
    }

    [Fact]
    public void ShouldInferDailyAggregationProcessingFromEnglishPrompt()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "Please reorganize the Beijing historical visibility result using daily averages.");

        Assert.Equal("aggregate_daily", task.Processing.Mode);
        Assert.Equal("mean", task.Processing.RequestedAggregation);
        Assert.Equal("daily", task.Granularity);
        Assert.Equal("historical", task.QueryMode);
        Assert.Contains("visibility", task.Elements);
    }

    [Fact]
    public void ShouldInferWeeklyAggregationProcessingFromEnglishPrompt()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "Please reorganize the Beijing historical visibility result using weekly averages.");

        Assert.Equal("aggregate_weekly", task.Processing.Mode);
        Assert.Equal("mean", task.Processing.RequestedAggregation);
        Assert.Equal("weekly", task.Granularity);
        Assert.Equal("historical", task.QueryMode);
        Assert.Contains("visibility", task.Elements);
    }

    [Fact]
    public void ShouldInferDailyTotalAggregationForPrecipitationFromEnglishPrompt()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "Please reorganize the Beijing historical precipitation result using daily totals.");

        Assert.Equal("aggregate_daily", task.Processing.Mode);
        Assert.Equal("sum", task.Processing.RequestedAggregation);
        Assert.Equal("daily", task.Granularity);
        Assert.Equal("historical", task.QueryMode);
        Assert.Contains("precipitation", task.Elements);
    }

    [Fact]
    public void ShouldInferWeeklyTotalAggregationForPrecipitationFromChinesePrompt()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询过去3个月降水，按周累计");

        Assert.Equal("aggregate_weekly", task.Processing.Mode);
        Assert.Equal("sum", task.Processing.RequestedAggregation);
        Assert.Equal("weekly", task.Granularity);
        Assert.Contains("precipitation", task.Elements);
    }

    [Fact]
    public void ShouldInferWindSpeedMetersPerSecondPreferenceFromChinesePrompt()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "明天中午北京风速多少，用米每秒表示");

        Assert.True(task.UnitPreferences.PreferredUnitByElement.TryGetValue("wind_speed", out var unit));
        Assert.Equal("m/s", unit);
    }

    [Fact]
    public void ShouldInferWindSpeedKilometersPerHourPreferenceFromEnglishPrompt()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "Query Shanghai forecast wind speed at 10:00 tomorrow, show in km/h");

        Assert.True(task.UnitPreferences.PreferredUnitByElement.TryGetValue("wind_speed", out var unit));
        Assert.Equal("km/h", unit);
    }

    [Fact]
    public void ShouldInferRelativeHourOffsetAsSingleTimePoint()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询10小时后北京的温度");

        Assert.Equal("forecast", task.QueryMode);
        Assert.Equal("single_time_point", task.TimeRange.Mode);
        Assert.Equal("plus_10_hours", task.TimeRange.RelativePreset);
        Assert.Equal("fixed_time_slice", task.Processing.Mode);
        Assert.True(task.TimeRange.StartTime.HasValue);
        Assert.Matches(@"^\d{2}:\d{2}$", task.Processing.FixedTimeSlice ?? string.Empty);
    }

    [Fact]
    public void ShouldInferPastRelativeHourOffsetAsSingleTimePoint()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询3小时前广州的风速");

        Assert.Equal("historical", task.QueryMode);
        Assert.Equal("single_time_point", task.TimeRange.Mode);
        Assert.Equal("minus_3_hours", task.TimeRange.RelativePreset);
        Assert.Equal("fixed_time_slice", task.Processing.Mode);
        Assert.Contains("wind_speed", task.Elements);
    }

    [Fact]
    public void ShouldInferAlternativeUnitFromFollowUpPromptWhenCurrentPreferenceExists()
    {
        var preferences = WeatherTaskRequestFactory.InferUnitPreferences(
            "把刚才这份风速结果换一种单位",
            ["wind_speed"],
            new WeatherTaskUnitPreferences
            {
                PreferredUnitByElement = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["wind_speed"] = "m/s"
                }
            });

        Assert.True(preferences.PreferredUnitByElement.TryGetValue("wind_speed", out var unit));
        Assert.Equal("km/h", unit);
    }

    [Fact]
    public void ShouldTreatTomorrowNoonAsSingleTimePointAtTwelve()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "明天中午北京风速多少，用米每秒表示");

        Assert.Equal("forecast", task.QueryMode);
        Assert.Equal("single_time_point", task.TimeRange.Mode);
        Assert.Equal("12:00", task.Processing.FixedTimeSlice);
        Assert.Equal("m/s", task.UnitPreferences.PreferredUnitByElement["wind_speed"]);
    }

    [Fact]
    public void ShouldInferVisibilityKilometerPreferenceFromShortChinesePrompt()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询后天18时广州能见度，改成 km");

        Assert.True(task.UnitPreferences.PreferredUnitByElement.TryGetValue("visibility", out var unit));
        Assert.Equal("km", unit);
    }
    [Fact]
    public void ShouldInferVisibilityMeterPreferenceFromFollowUpPromptWithoutWhitespace()
    {
        var preferences = WeatherTaskRequestFactory.InferUnitPreferences(
            "改成m",
            ["visibility"],
            new WeatherTaskUnitPreferences
            {
                PreferredUnitByElement = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["visibility"] = "km"
                }
            });

        Assert.True(preferences.PreferredUnitByElement.TryGetValue("visibility", out var unit));
        Assert.Equal("m", unit);
    }

    [Fact]
    public void ShouldInferVisibilityKilometerPreferenceFromUnitUsagePrompt()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询后天18时广州能见度，单位用 km");

        Assert.True(task.UnitPreferences.PreferredUnitByElement.TryGetValue("visibility", out var unit));
        Assert.Equal("km", unit);
    }

    [Fact]
    public void ShouldInferPressureMillimetersOfMercuryPreferenceFromShortPrompt()
    {
        var task = WeatherTaskRequestFactory.FromParameters(
            new Dictionary<string, object>(),
            null,
            "查询明天气压，单位用mmHg");

        Assert.True(task.UnitPreferences.PreferredUnitByElement.TryGetValue("pressure", out var unit));
        Assert.Equal("mmHg", unit);
    }

    [Fact]
    public void ShouldInferPrecipitationInchPreferenceFromShortFollowUpPrompt()
    {
        var preferences = WeatherTaskRequestFactory.InferUnitPreferences(
            "改成in",
            ["precipitation"],
            new WeatherTaskUnitPreferences
            {
                PreferredUnitByElement = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["precipitation"] = "mm"
                }
            });

        Assert.True(preferences.PreferredUnitByElement.TryGetValue("precipitation", out var unit));
        Assert.Equal("in", unit);
    }
}
