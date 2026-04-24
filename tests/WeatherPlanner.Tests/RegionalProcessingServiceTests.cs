using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class RegionalProcessingServiceTests
{
    [Fact]
    public async Task ProcessAsyncShouldCarryGridMetadataIntoRegionalResult()
    {
        var service = new RegionalProcessingService();

        var result = await service.ProcessAsync(
            new RegionalWeatherTaskRequest
            {
                Region = new RegionSelector
                {
                    RegionType = RegionTypes.Administrative,
                    Name = "广东省"
                },
                Elements = ["temperature"]
            },
            new RegionalGridDataBundle
            {
                Success = true,
                SourceName = "GRIB2",
                Region = new RegionSelector
                {
                    RegionType = RegionTypes.Administrative,
                    Name = "广东省"
                },
                TimeType = WeatherTimeType.Forecast,
                StartTime = new DateTime(2026, 4, 21, 0, 0, 0, DateTimeKind.Utc),
                EndTime = new DateTime(2026, 4, 21, 0, 0, 0, DateTimeKind.Utc),
                Metadata = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["regionGeometryStrategy"] = "administrative_catalog_bbox",
                    ["regionGeometryApproximate"] = false,
                    ["regionGeometry:source"] = "administrative_catalog"
                },
                GridSlices =
                [
                    new RegionalGridSlice
                    {
                        ValidTime = new DateTime(2026, 4, 21, 0, 0, 0, DateTimeKind.Utc),
                        Element = "temperature",
                        Unit = "C",
                        Cells =
                        [
                            new RegionalGridCell
                            {
                                Latitude = 23.1,
                                Longitude = 113.3,
                                Value = 24.5
                            }
                        ]
                    }
                ]
            });

        Assert.True(result.Success);
        Assert.Equal("administrative_catalog_bbox", result.Metadata["regionGeometryStrategy"]);
        Assert.Equal("administrative_catalog", result.Metadata["regionGeometry:source"]);
    }

    [Fact]
    public async Task ProcessAsyncShouldApplyFocusedMemberToSlicesAndAggregationsWhileRetainingRankingContext()
    {
        var service = new RegionalProcessingService();

        var result = await service.ProcessAsync(
            new RegionalWeatherTaskRequest
            {
                Region = new RegionSelector
                {
                    RegionType = RegionTypes.Administrative,
                    Name = "Beijing",
                    Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["focusedMemberName"] = "Chaoyang",
                        ["focusedMemberCode"] = "chaoyang"
                    }
                },
                Elements = ["temperature"],
                Processing = new RegionalWeatherProcessingOptions
                {
                    FocusedMemberName = "Chaoyang",
                    FocusedMemberCode = "chaoyang",
                    RankingTopN = 10
                }
            },
            new RegionalGridDataBundle
            {
                Success = true,
                SourceName = "GRIB2",
                Region = new RegionSelector
                {
                    RegionType = RegionTypes.Administrative,
                    Name = "Beijing"
                },
                TimeType = WeatherTimeType.Forecast,
                StartTime = new DateTime(2026, 4, 21, 0, 0, 0, DateTimeKind.Utc),
                EndTime = new DateTime(2026, 4, 21, 6, 0, 0, DateTimeKind.Utc),
                GridSlices =
                [
                    new RegionalGridSlice
                    {
                        ValidTime = new DateTime(2026, 4, 21, 0, 0, 0, DateTimeKind.Utc),
                        Element = "temperature",
                        Unit = "C",
                        Cells =
                        [
                            new RegionalGridCell
                            {
                                Latitude = 39.9,
                                Longitude = 116.4,
                                Value = 20.0,
                                SubregionName = "Dongcheng",
                                SubregionCode = "dongcheng"
                            },
                            new RegionalGridCell
                            {
                                Latitude = 40.0,
                                Longitude = 116.5,
                                Value = 24.0,
                                SubregionName = "Chaoyang",
                                SubregionCode = "chaoyang"
                            }
                        ]
                    }
                ]
            });

        Assert.True(result.Success);
        Assert.Single(result.GridSlices);
        Assert.Single(result.GridSlices[0].Cells);
        Assert.Equal("Chaoyang", result.GridSlices[0].Cells[0].SubregionName);
        Assert.Equal(24.0, result.Aggregations.Single(static item => item.Statistic == "mean").Value);
        Assert.Equal(1, result.ReturnedPointCount);
        Assert.Equal(true, result.Metadata["regionalFocus:applied"]);
        Assert.Equal(1, result.Metadata["regionalFocus:matchedCellCount"]);
        Assert.Equal("Chaoyang", result.Metadata["regionalFocus:matchedMemberName"]);
        Assert.Equal("chaoyang", result.Metadata["regionalFocus:matchedMemberCode"]);
        Assert.Equal(1, result.Metadata["regionalFocus:rank"]);
        Assert.Equal(true, result.Metadata["regionalFocus:rankingContextRetained"]);
        Assert.Equal(2, result.SubregionRankings.Count);
    }
}
