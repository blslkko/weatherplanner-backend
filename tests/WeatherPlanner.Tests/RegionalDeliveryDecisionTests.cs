using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class RegionalDeliveryDecisionTests
{
    [Fact]
    public void BuildDeliveryDecisionShouldRecognizeRegionalResults()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = "Show Beijing regional temperature timeseries for the next three days."
        };
        var execution = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString(),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = "Query Beijing regional forecast timeseries.",
                    IsSuccess = true,
                    Data = BuildRegionalResult(
                        deliveryMode: "regional_timeseries",
                        summary: "Beijing regional forecast timeseries is ready.")
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(plan, execution, []);

        Assert.Equal("regional_timeseries_first", decision.Presentation?.ModeKind);
        Assert.Equal("Regional time series first", decision.Presentation?.ModeTitle);
        Assert.Equal("hourly", decision.EffectiveGranularity);
        Assert.True(decision.AutoVisualizationIncluded);
        Assert.Equal("regional_result", decision.ReasonDetail?.Kind);
        Assert.Contains(decision.SuggestedActions, static action => action.Key == "regional_snapshot");
        Assert.Contains(decision.SuggestedActions, static action => action.Key == "regional_summary");
        Assert.DoesNotContain(decision.SuggestedActions, static action => action.Key == "regional_timeseries");
    }

    [Fact]
    public void BuildDeliveryDecisionShouldSurfaceGeometryMetadataForRegionalResults()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var execution = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString(),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = "Query Beijing regional forecast summary.",
                    IsSuccess = true,
                    Data = BuildRegionalResult(
                        deliveryMode: "regional_summary",
                        summary: "Beijing regional forecast summary is ready.",
                        metadata: new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["regionGeometry:source"] = "administrative_catalog",
                            ["regionGeometryStrategy"] = "administrative_catalog_bbox",
                            ["regionGeometryApproximate"] = false,
                            ["regionGeometry:administrativeCode"] = "beijing",
                            ["regionGeometry:regionLevel"] = "municipality"
                        })
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(null, execution, []);
        var summary = service.BuildDeliverySummary(null, execution, [], decision);

        Assert.Contains("administrative_catalog", decision.Presentation?.ModeDescription);
        Assert.Contains("administrative_catalog_bbox", decision.ReasonDetail?.Text);
        Assert.Contains(summary.Highlights, static highlight => highlight.Contains("Administrative catalog match: beijing (municipality).", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildRegionalResultPayloadShouldExposeStructuredRegionalPreview()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var execution = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString(),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = "Query Beijing regional forecast summary.",
                    IsSuccess = true,
                    Data = BuildRegionalResult(
                        deliveryMode: "regional_summary",
                        summary: "Beijing regional forecast summary is ready.")
                }
            ]
        };

        var payload = service.BuildRegionalResultPayload(execution);

        Assert.NotNull(payload);
        Assert.Equal("regional_summary", payload!.Mode);
        Assert.Equal("Beijing", payload.RegionLabel);
        Assert.Single(payload.Aggregations);
        Assert.Single(payload.TimeSeriesPreview);
        Assert.Equal(3, payload.Rankings.Count);
        Assert.NotNull(payload.SnapshotPreview);
        Assert.Equal("temperature", payload.SnapshotPreview!.Element);
        Assert.Equal(2, payload.SnapshotPreview.CellCount);
        Assert.Equal(2, payload.SnapshotPreview.Subregions.Count);
        Assert.Equal("Chaoyang", payload.SnapshotPreview.Subregions[0].Name);
        Assert.Equal("rank", payload.Metadata["regionalPreview:rankingSortBy"]);
        Assert.Equal("asc", payload.Metadata["regionalPreview:rankingSortDirection"]);
        var availableSorts = Assert.IsAssignableFrom<string[]>(payload.Metadata["regionalPreview:rankingAvailableSorts"]);
        Assert.Equal(["rank", "value"], availableSorts);
        Assert.Equal(3, payload.Metadata["regionalPreview:rankingVisibleCount"]);
        Assert.Equal(3, payload.Metadata["regionalPreview:rankingTotalCount"]);
        Assert.Equal("coverageRatio", payload.Metadata["regionalPreview:snapshotSortBy"]);
        Assert.Equal("desc", payload.Metadata["regionalPreview:snapshotSortDirection"]);
        var snapshotSorts = Assert.IsAssignableFrom<string[]>(payload.Metadata["regionalPreview:snapshotAvailableSorts"]);
        Assert.Equal(["coverageRatio", "averageValue"], snapshotSorts);
        Assert.Equal(2, payload.Metadata["regionalPreview:snapshotVisibleCount"]);
        Assert.Equal(2, payload.Metadata["regionalPreview:snapshotTotalCount"]);
    }

    [Fact]
    public void BuildRegionalDeliverySummaryShouldSurfaceFocusedMemberMetadata()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var execution = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString(),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = "Query Beijing focused regional snapshot.",
                    IsSuccess = true,
                    Data = BuildRegionalResult(
                        deliveryMode: "regional_snapshot",
                        summary: "Beijing focused regional snapshot is ready.",
                        metadata: new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["regionalFocus:requestedName"] = "Chaoyang",
                            ["regionalFocus:matchedMemberName"] = "Chaoyang",
                            ["regionalFocus:applied"] = true,
                            ["regionalFocus:matchedCellCount"] = 12,
                            ["regionalFocus:rank"] = 2,
                            ["regionalFocus:rankingContextRetained"] = true
                        })
                }
            ]
        };

        var payload = service.BuildRegionalResultPayload(execution);
        var summary = service.BuildDeliverySummary(null, execution, []);

        Assert.NotNull(payload);
        Assert.Equal("Chaoyang", payload!.Metadata["regionalFocus:matchedMemberName"]);
        Assert.Contains(summary.Highlights, static highlight => highlight.Contains("Focused member: Chaoyang.", StringComparison.Ordinal));
        Assert.Contains(summary.Highlights, static highlight => highlight.Contains("Regional rank: #2.", StringComparison.Ordinal));
        Assert.Contains(summary.Highlights, static highlight => highlight.Contains("Administrative ranking context is retained.", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildRecommendedVisualizationsShouldCarryRegionalFocusMeta()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = "Focus the Beijing regional forecast on Chaoyang."
        };
        var execution = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString(),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = "Query Beijing focused regional timeseries.",
                    IsSuccess = true,
                    Data = BuildRegionalResult(
                        deliveryMode: "regional_timeseries",
                        summary: "Beijing focused regional timeseries is ready.",
                        metadata: new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["regionalFocus:requestedName"] = "Chaoyang",
                            ["regionalFocus:matchedMemberName"] = "Chaoyang",
                            ["regionalFocus:applied"] = true,
                            ["regionalFocus:matchedCellCount"] = 12,
                            ["regionalFocus:rank"] = 2,
                            ["regionalFocus:rankingContextRetained"] = true
                        },
                        timeSeriesCount: 4)
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(plan, execution, []);
        var visualization = Assert.Single(service.BuildRecommendedVisualizations(plan, execution, decision));

        Assert.NotNull(visualization.Spec.Meta.RegionalFocus);
        Assert.Equal("Chaoyang", visualization.Spec.Meta.RegionalFocus!.MatchedMemberName);
        Assert.True(visualization.Spec.Meta.RegionalFocus.Applied);
        Assert.Equal(12, visualization.Spec.Meta.RegionalFocus.MatchedCellCount);
        Assert.Equal(2, visualization.Spec.Meta.RegionalFocus.Rank);
        Assert.True(visualization.Spec.Meta.RegionalFocus.RankingContextRetained);
    }

    [Fact]
    public void BuildRecommendedVisualizationsShouldCreateLineChartForRegionalTimeseries()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = "Show Beijing regional temperature timeseries for the next three days."
        };
        var execution = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString(),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = "Query Beijing regional forecast timeseries.",
                    IsSuccess = true,
                    Data = BuildRegionalResult(
                        deliveryMode: "regional_timeseries",
                        summary: "Beijing regional forecast timeseries is ready.",
                        timeSeriesCount: 6)
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(plan, execution, []);
        var visualization = Assert.Single(service.BuildRecommendedVisualizations(plan, execution, decision));

        Assert.Equal("line_chart", visualization.Type);
        Assert.Equal("primary", visualization.Role);
        Assert.Equal("time", visualization.Spec.Encoding.X);
        Assert.Equal("temperature", visualization.Spec.Encoding.Y);
        Assert.Equal("region", visualization.Spec.Encoding.Series);
        Assert.Equal("C", visualization.Spec.Meta.Unit);
        Assert.Equal(6, visualization.Spec.Dataset.Rows.Count);
    }

    [Fact]
    public void BuildRecommendedVisualizationsShouldCreateHistogramForRegionalRanking()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = "Show Beijing regional ranking top 3 for temperature."
        };
        var execution = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString(),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = "Query Beijing regional forecast ranking.",
                    IsSuccess = true,
                    Data = BuildRegionalResult(
                        deliveryMode: "regional_ranking",
                        summary: "Beijing regional forecast ranking is ready.",
                        rankingCount: 4)
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(plan, execution, []);
        var visualization = Assert.Single(service.BuildRecommendedVisualizations(plan, execution, decision));

        Assert.True(decision.AutoVisualizationIncluded);
        Assert.Equal("histogram_chart", visualization.Type);
        Assert.Equal("primary", visualization.Role);
        Assert.Equal("subregion", visualization.Spec.Encoding.X);
        Assert.Equal("temperature", visualization.Spec.Encoding.Y);
        Assert.Equal("C", visualization.Spec.Meta.Unit);
        Assert.NotNull(visualization.Spec.Meta.RegionalRanking);
        Assert.Equal("rank", visualization.Spec.Meta.RegionalRanking!.SortBy);
        Assert.Equal("asc", visualization.Spec.Meta.RegionalRanking.SortDirection);
        Assert.Equal(["rank", "value"], visualization.Spec.Meta.RegionalRanking.AvailableSorts);
        Assert.Equal(4, visualization.Spec.Meta.RegionalRanking.TotalSubregionCount);
        Assert.Equal(4, visualization.Spec.Meta.RegionalRanking.VisibleSubregionCount);
        Assert.Equal(4, visualization.Spec.Dataset.Rows.Count);
    }

    [Fact]
    public void BuildRecommendedVisualizationsShouldCreateGridSnapshotCardForRegionalSnapshot()
    {
        var service = new ResultDeliveryService(CreateWeatherCapabilityProvider());
        var plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = "Show Beijing regional snapshot for temperature."
        };
        var execution = new ExecutionResult
        {
            ExecutionId = Guid.NewGuid().ToString(),
            IsSuccess = true,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            StepResults =
            [
                new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = "Query Beijing regional forecast snapshot.",
                    IsSuccess = true,
                    Data = BuildRegionalResult(
                        deliveryMode: "regional_snapshot",
                        summary: "Beijing regional forecast snapshot is ready.",
                        rankingCount: 1)
                }
            ]
        };

        var decision = service.BuildDeliveryDecision(plan, execution, []);
        var visualization = Assert.Single(service.BuildRecommendedVisualizations(plan, execution, decision));

        Assert.True(decision.AutoVisualizationIncluded);
        Assert.Equal("grid_snapshot_card", visualization.Type);
        Assert.Equal("primary", visualization.Role);
        Assert.Equal("longitude", visualization.Spec.Encoding.X);
        Assert.Equal("latitude", visualization.Spec.Encoding.Y);
        Assert.Equal("value", visualization.Spec.Encoding.Series);
        Assert.Equal("C", visualization.Spec.Meta.Unit);
        Assert.NotNull(visualization.Spec.Meta.RegionalSnapshot);
        Assert.Equal("coverageRatio", visualization.Spec.Meta.RegionalSnapshot!.SubregionSummarySortBy);
        Assert.Equal("desc", visualization.Spec.Meta.RegionalSnapshot.SubregionSummarySortDirection);
        Assert.Equal(["coverageRatio", "averageValue"], visualization.Spec.Meta.RegionalSnapshot.AvailableSubregionSorts);
        Assert.Equal(2, visualization.Spec.Meta.RegionalSnapshot.TotalSubregionCount);
        Assert.Equal(2, visualization.Spec.Meta.RegionalSnapshot.VisibleSubregionCount);
        Assert.Equal(2, visualization.Spec.Meta.RegionalSnapshot.SampledCellCount);
        Assert.Equal(2, visualization.Spec.Meta.RegionalSnapshot.TotalCellCount);
        Assert.Contains(visualization.Spec.Dataset.Rows, static row => string.Equals(row["rowType"]?.ToString(), "summary", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(visualization.Spec.Dataset.Rows, static row => string.Equals(row["rowType"]?.ToString(), "subregion_summary", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(visualization.Spec.Dataset.Rows, static row => string.Equals(row["rowType"]?.ToString(), "cell", StringComparison.OrdinalIgnoreCase));
    }

    private static RegionalWeatherQueryResult BuildRegionalResult(
        string deliveryMode,
        string summary,
        Dictionary<string, object?>? metadata = null,
        int timeSeriesCount = 1,
        int rankingCount = 3)
    {
        var timeSeries = Enumerable.Range(0, Math.Max(1, timeSeriesCount))
            .Select(index => new RegionalSeriesPoint
            {
                Time = new DateTime(2026, 4, 21, 0, 0, 0).AddHours(index * 6),
                Values = new Dictionary<string, double?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["temperature"] = 22 + index * 0.4
                }
            })
            .ToList();
        var rankingNames = new[] { "Dongcheng", "Xicheng", "Chaoyang", "Haidian", "Fengtai", "Shijingshan" };
        var rankings = Enumerable.Range(0, Math.Max(1, rankingCount))
            .Select(index => new RegionalSubregionRankingItem
            {
                Name = rankingNames[index % rankingNames.Length],
                Element = "temperature",
                Statistic = "mean",
                Value = 23.1 - index * 0.3,
                Rank = index + 1
            })
            .ToList();

        return new RegionalWeatherQueryResult
        {
            Success = true,
            SourceName = "FakeRegionalSource",
            Region = new RegionSelector
            {
                RegionType = RegionTypes.Administrative,
                Name = "Beijing"
            },
            TimeType = WeatherTimeType.Forecast,
            StartTime = new DateTime(2026, 4, 21),
            EndTime = new DateTime(2026, 4, 23),
            RequestedInterval = "hourly",
            RequestedTask = new RegionalWeatherTaskRequest
            {
                Region = new RegionSelector
                {
                    RegionType = RegionTypes.Administrative,
                    Name = "Beijing"
                },
                    DeliveryMode = deliveryMode
            },
            TimeSeries = timeSeries,
            Aggregations =
            [
                new RegionalAggregationValue
                {
                    Element = "temperature",
                    Statistic = "mean",
                    Value = 22.3,
                    Unit = "C"
                }
            ],
            SubregionRankings = rankings,
            GridSlices =
            [
                new RegionalGridSlice
                {
                    ValidTime = new DateTime(2026, 4, 21, 12, 0, 0),
                    Element = "temperature",
                    Unit = "C",
                    BoundingBox = new RegionalBoundingBox
                    {
                        MinLatitude = 39.7,
                        MaxLatitude = 40.2,
                        MinLongitude = 116.1,
                        MaxLongitude = 116.8
                    },
                    Cells =
                    [
                        new RegionalGridCell
                        {
                            Latitude = 39.9,
                            Longitude = 116.4,
                            Value = 22.0,
                            SubregionName = "Dongcheng",
                            SubregionCode = "dongcheng",
                            Metadata = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["subregionMemberType"] = "administrative",
                                ["regionGeometryAssignmentMethod"] = "member_window"
                            }
                        },
                        new RegionalGridCell
                        {
                            Latitude = 40.0,
                            Longitude = 116.5,
                            Value = 22.6,
                            SubregionName = "Chaoyang",
                            SubregionCode = "chaoyang",
                            Metadata = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["subregionMemberType"] = "administrative",
                                ["regionGeometryAssignmentMethod"] = "nearest_member"
                            }
                        }
                    ]
                }
            ],
            Metadata = metadata ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase),
            Summary = summary
        };
    }

    private static WeatherCapabilityProvider CreateWeatherCapabilityProvider()
    {
        return new WeatherCapabilityProvider(new WeatherDataSourcesConfiguration
        {
            Sources =
            [
                new WeatherDataSourceConfig
                {
                    Name = "ECMWF Open Data",
                    Enabled = true,
                    SupportedTimeTypes = ["Forecast"],
                    SupportedElements = ["temperature", "precipitation", "wind_speed"],
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["temperature", "precipitation", "wind_speed"]
                    },
                    SupportedRegionTypes = [RegionTypes.Administrative, RegionTypes.RegionPack, RegionTypes.BoundingBox]
                }
            ]
        });
    }
}
