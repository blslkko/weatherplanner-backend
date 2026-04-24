using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Plugins;

public class ChartPlugin : BasePlugin
{
    private readonly string _chartDirectory;
    private readonly IWeatherUnitConversionService _weatherUnitConversionService;

    public ChartPlugin(ILogger<ChartPlugin>? logger = null, IWeatherUnitConversionService? weatherUnitConversionService = null) : base(logger)
    {
        _chartDirectory = Path.Combine(Directory.GetCurrentDirectory(), "exports", "charts");
        Directory.CreateDirectory(_chartDirectory);
        _weatherUnitConversionService = weatherUnitConversionService ?? new WeatherUnitConversionService();
    }

    public override string Name => "ChartPlugin";
    public override string Description => "Chart generation plugin - renders weather data into PNG files and visualization specs";
    public override PluginCapabilityDescriptor Capability => new()
    {
        PluginName = Name,
        DisplayName = "图表生成",
        Category = PluginCategory.Chart,
        Summary = "把天气数据渲染成图表 PNG 和通用可视化 spec。",
        UserFacingCapabilities =
        [
            "支持 line_chart、pie_chart、gauge_card、metric_card、histogram_chart",
            "支持生成 PNG 图表产物和 visualizations 语义层输出",
            "支持把图表结果继续交给前端消费或打包进结果包"
        ],
        Limitations =
        [
            "scatter、heatmap、boxplot、radar、bubble、map 当前不直接支持，会给出替代建议"
        ]
    };

    public override Task<PluginResult> ExecuteAsync(PluginContext context)
    {
        try
        {
            var request = ResolveVisualizationRequest(context);
            var artifacts = new List<ChatArtifact>();
            var visualizations = new List<VisualizationResult>();

            switch (request.ChartType)
            {
                case "histogram_chart":
                {
                    var weatherResult = ExtractWeatherResult(context);
                    if (weatherResult == null)
                    {
                        return Task.FromResult(Failure("Histogram visualization requires at least one weather result."));
                    }

                    var chart = RenderHistogramChart(weatherResult, request);
                    var visualization = BuildHistogramVisualization(weatherResult, request);
                    visualizations.Add(visualization);
                    artifacts.Add(CreateChartArtifact(chart, weatherResult));

                    chart.Visualizations = [visualization];
                    return Task.FromResult(Success(
                        data: chart,
                        summary: $"Generated histogram chart for {weatherResult.City}.",
                        artifacts: artifacts,
                        visualizations: visualizations));
                }
                case "pie_chart":
                {
                    var comparison = ExtractComparisonResult(context);
                    var visualization = comparison == null ? null : BuildPieVisualization(comparison);
                    if (visualization == null)
                    {
                        var weatherResult = ExtractWeatherResult(context);
                        visualization = weatherResult == null ? null : BuildPieVisualization(weatherResult, request);
                    }

                    if (visualization == null)
                    {
                        return Task.FromResult(Failure("The current data is not suitable for a pie chart. Please provide composition or aggregate metrics."));
                    }

                    visualizations.Add(visualization);
                    return Task.FromResult(Success(
                        data: new WeatherChartResult
                        {
                            ChartType = "pie_chart",
                            SeriesCount = visualization.Spec.Dataset.Rows.Count,
                            Visualizations = [visualization]
                        },
                        summary: "Generated pie chart visualization.",
                        artifacts: artifacts,
                        visualizations: visualizations));
                }
                case "gauge_card":
                {
                    var weatherResult = ExtractWeatherResult(context);
                    if (weatherResult == null)
                    {
                        return Task.FromResult(Failure("Gauge visualization requires at least one weather result."));
                    }

                    visualizations.AddRange(BuildGaugeVisualizations(weatherResult));
                    if (visualizations.Count == 0)
                    {
                        return Task.FromResult(Failure("The current weather result does not include values suitable for gauge cards."));
                    }

                    return Task.FromResult(Success(
                        data: new WeatherChartResult
                        {
                            ChartType = "gauge_card",
                            SeriesCount = visualizations.Count,
                            Visualizations = visualizations
                        },
                        summary: $"Generated {visualizations.Count} gauge visualization(s) for {weatherResult.City}.",
                        artifacts: artifacts,
                        visualizations: visualizations));
                }
                default:
                {
                    var comparison = ExtractComparisonResult(context);
                    if (comparison != null)
                    {
                        var chart = RenderLineChart(comparison);
                        var visualization = BuildLineVisualization(comparison);
                        visualizations.Add(visualization);
                        artifacts.Add(CreateChartArtifact(chart, comparison));

                        chart.Visualizations = [visualization];
                        return Task.FromResult(Success(
                            data: chart,
                            summary: $"Generated line chart for {string.Join(" vs ", comparison.ComparedCities)}.",
                            artifacts: artifacts,
                            visualizations: visualizations));
                    }

                    var weatherResult = ExtractWeatherResult(context);
                    if (weatherResult != null)
                    {
                        request.Metric = ResolvePreferredMetric(request.Metric, weatherResult);
                        var chart = RenderLineChart(weatherResult, request);
                        var visualization = BuildLineVisualization(weatherResult, request);
                        visualizations.Add(visualization);
                        artifacts.Add(CreateChartArtifact(chart, weatherResult));

                        chart.Visualizations = [visualization];
                        return Task.FromResult(Success(
                            data: chart,
                            summary: $"Generated line chart for {weatherResult.City}.",
                            artifacts: artifacts,
                            visualizations: visualizations));
                    }

                    return Task.FromResult(Failure("No weather or comparison result available for chart generation."));
                }
            }
        }
        catch (Exception ex)
        {
            Logger?.LogError(ex, "Chart generation failed");
            return Task.FromResult(Failure($"Chart generation failed: {ex.Message}"));
        }
    }

    private ChatArtifact CreateChartArtifact(WeatherChartResult chart, WeatherComparisonResult comparison)
    {
        return new ChatArtifact
        {
            Type = "chart_png",
            FilePath = chart.FilePath,
            Label = $"{comparison.Element} comparison chart",
            Description = $"{comparison.AnalysisType} chart result",
            MediaType = "image/png"
        };
    }

    private ChatArtifact CreateChartArtifact(WeatherChartResult chart, WeatherQueryResult weatherResult)
    {
        return new ChatArtifact
        {
            Type = "chart_png",
            FilePath = chart.FilePath,
            Label = $"{weatherResult.City} {weatherResult.RequestedInterval} chart",
            Description = $"{weatherResult.City} {weatherResult.RequestedInterval} weather chart",
            MediaType = "image/png"
        };
    }

    private WeatherChartResult RenderLineChart(WeatherComparisonResult comparison)
    {
        const int width = 1280;
        const int height = 720;
        const int leftPadding = 90;
        const int rightPadding = 40;
        const int topPadding = 50;
        const int bottomPadding = 80;

        var filePath = Path.Combine(_chartDirectory, $"weather_compare_{DateTime.UtcNow:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}.png");
        using var bitmap = new Bitmap(width, height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.White);

        using var axisPen = new Pen(Color.FromArgb(70, 70, 70), 2);
        using var gridPen = new Pen(Color.FromArgb(225, 225, 225), 1);
        using var titleBrush = new SolidBrush(Color.FromArgb(30, 30, 30));
        using var labelBrush = new SolidBrush(Color.FromArgb(60, 60, 60));
        using var titleFont = new Font("Microsoft YaHei", 18, FontStyle.Bold);
        using var labelFont = new Font("Microsoft YaHei", 10, FontStyle.Regular);

        var chartLeft = leftPadding;
        var chartRight = width - rightPadding;
        var chartTop = topPadding;
        var chartBottom = height - bottomPadding;
        var chartWidth = chartRight - chartLeft;
        var chartHeight = chartBottom - chartTop;

        var values = comparison.Series
            .SelectMany(static series => series.Points)
            .Where(static point => point.Value.HasValue)
            .Select(static point => point.Value!.Value)
            .ToList();

        var minValue = values.Count > 0 ? Math.Floor(values.Min() - 1) : 0;
        var maxValue = values.Count > 0 ? Math.Ceiling(values.Max() + 1) : 10;
        if (Math.Abs(maxValue - minValue) < 0.5)
        {
            maxValue = minValue + 1;
        }

        graphics.DrawString(
            $"{string.Join(" vs ", comparison.ComparedCities)} {comparison.Element} hourly comparison",
            titleFont,
            titleBrush,
            new PointF(chartLeft, 10));

        for (var i = 0; i <= 5; i++)
        {
            var y = chartTop + i * chartHeight / 5f;
            graphics.DrawLine(gridPen, chartLeft, y, chartRight, y);

            var value = maxValue - (maxValue - minValue) * i / 5f;
            graphics.DrawString(value.ToString("0.0"), labelFont, labelBrush, new PointF(10, y - 8));
        }

        graphics.DrawLine(axisPen, chartLeft, chartTop, chartLeft, chartBottom);
        graphics.DrawLine(axisPen, chartLeft, chartBottom, chartRight, chartBottom);

        var colors = new[]
        {
            Color.FromArgb(214, 48, 49),
            Color.FromArgb(9, 132, 227),
            Color.FromArgb(0, 184, 148),
            Color.FromArgb(253, 203, 110)
        };

        var timeCount = Math.Max(comparison.Series.Select(static series => series.Points.Count).DefaultIfEmpty().Max(), 2);
        for (var seriesIndex = 0; seriesIndex < comparison.Series.Count; seriesIndex++)
        {
            var series = comparison.Series[seriesIndex];
            using var linePen = new Pen(colors[seriesIndex % colors.Length], 3);
            using var legendBrush = new SolidBrush(colors[seriesIndex % colors.Length]);

            PointF? previous = null;
            for (var pointIndex = 0; pointIndex < series.Points.Count; pointIndex++)
            {
                var point = series.Points[pointIndex];
                if (!point.Value.HasValue)
                {
                    previous = null;
                    continue;
                }

                var x = chartLeft + chartWidth * pointIndex / (float)(timeCount - 1);
                var ratio = (point.Value.Value - minValue) / (maxValue - minValue);
                var y = chartBottom - chartHeight * (float)ratio;
                var current = new PointF(x, y);

                if (previous.HasValue)
                {
                    graphics.DrawLine(linePen, previous.Value, current);
                }

                graphics.FillEllipse(legendBrush, x - 3, y - 3, 6, 6);
                previous = current;
            }

            graphics.FillRectangle(legendBrush, chartRight - 180, chartTop + seriesIndex * 24, 16, 16);
            graphics.DrawString(series.City, labelFont, labelBrush, new PointF(chartRight - 158, chartTop + seriesIndex * 24 - 1));
        }

        var xLabels = comparison.Series.FirstOrDefault()?.Points ?? [];
        var labelStep = Math.Max(xLabels.Count / 6, 1);
        for (var index = 0; index < xLabels.Count; index += labelStep)
        {
            var x = chartLeft + chartWidth * index / (float)(timeCount - 1);
            var label = xLabels[index].Time.ToString("MM-dd HH:mm");
            graphics.DrawString(label, labelFont, labelBrush, new PointF(x - 25, chartBottom + 12));
        }

        bitmap.Save(filePath, ImageFormat.Png);

        return new WeatherChartResult
        {
            ChartType = "line_chart",
            FilePath = filePath,
            Width = width,
            Height = height,
            SeriesCount = comparison.Series.Count
        };
    }

    private WeatherChartResult RenderLineChart(WeatherQueryResult weatherResult, WeatherVisualizationRequest request)
    {
        var metric = ResolvePreferredMetric(request.Metric, weatherResult);
        var synthetic = new WeatherComparisonResult
        {
            Element = metric,
            AnalysisType = "line_chart",
            ComparedCities = [weatherResult.City],
            TimeRange = new WeatherRangeMetadata
            {
                StartTime = weatherResult.StartTime,
                EndTime = weatherResult.EndTime
            },
            Series =
            [
                new WeatherComparisonSeries
                {
                    City = weatherResult.City,
                    LocationName = weatherResult.LocationName,
                    SourceName = weatherResult.SourceName,
                    Points = weatherResult.HourlyData.Select(hour => new WeatherComparisonPoint
                    {
                        Time = hour.Time,
                        Value = ResolveHourlyMetric(hour, metric),
                        HasValue = ResolveHourlyMetric(hour, metric).HasValue
                    }).ToList()
                }
            ]
        };

        return RenderLineChart(synthetic);
    }

    private WeatherChartResult RenderHistogramChart(WeatherQueryResult weatherResult, WeatherVisualizationRequest request)
    {
        const int width = 1280;
        const int height = 720;
        const int leftPadding = 90;
        const int rightPadding = 40;
        const int topPadding = 50;
        const int bottomPadding = 80;

        var metric = ResolvePreferredMetric(request.Metric, weatherResult);
        var values = weatherResult.HourlyData
            .Select(hour => ResolveHourlyMetric(hour, metric))
            .Where(static value => value.HasValue)
            .Select(static value => value!.Value)
            .ToList();

        var filePath = Path.Combine(_chartDirectory, $"weather_histogram_{DateTime.UtcNow:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}.png");
        using var bitmap = new Bitmap(width, height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.White);

        using var axisPen = new Pen(Color.FromArgb(70, 70, 70), 2);
        using var gridPen = new Pen(Color.FromArgb(225, 225, 225), 1);
        using var barBrush = new SolidBrush(Color.FromArgb(9, 132, 227));
        using var titleBrush = new SolidBrush(Color.FromArgb(30, 30, 30));
        using var labelBrush = new SolidBrush(Color.FromArgb(60, 60, 60));
        using var titleFont = new Font("Microsoft YaHei", 18, FontStyle.Bold);
        using var labelFont = new Font("Microsoft YaHei", 10, FontStyle.Regular);

        var chartLeft = leftPadding;
        var chartRight = width - rightPadding;
        var chartTop = topPadding;
        var chartBottom = height - bottomPadding;
        var chartWidth = chartRight - chartLeft;
        var chartHeight = chartBottom - chartTop;

        graphics.DrawString($"{weatherResult.City} {metric} histogram", titleFont, titleBrush, new PointF(chartLeft, 10));

        if (values.Count == 0)
        {
            graphics.DrawString("No histogram data available.", labelFont, labelBrush, new PointF(chartLeft, chartTop + 20));
            bitmap.Save(filePath, ImageFormat.Png);
            return new WeatherChartResult
            {
                ChartType = "histogram_chart",
                FilePath = filePath,
                Width = width,
                Height = height,
                SeriesCount = 1
            };
        }

        var bins = BuildHistogramBins(values);
        var maxCount = Math.Max(bins.Max(static bin => bin.Count), 1);
        for (var i = 0; i <= 5; i++)
        {
            var y = chartTop + i * chartHeight / 5f;
            graphics.DrawLine(gridPen, chartLeft, y, chartRight, y);
            var count = (int)Math.Round(maxCount - maxCount * i / 5f);
            graphics.DrawString(count.ToString(), labelFont, labelBrush, new PointF(20, y - 8));
        }

        graphics.DrawLine(axisPen, chartLeft, chartTop, chartLeft, chartBottom);
        graphics.DrawLine(axisPen, chartLeft, chartBottom, chartRight, chartBottom);

        var slotWidth = chartWidth / (float)Math.Max(bins.Count, 1);
        var barWidth = Math.Max(slotWidth - 12, 16);
        for (var i = 0; i < bins.Count; i++)
        {
            var bin = bins[i];
            var x = chartLeft + i * slotWidth + (slotWidth - barWidth) / 2f;
            var ratio = bin.Count / (double)maxCount;
            var barHeight = chartHeight * (float)ratio;
            var y = chartBottom - barHeight;
            graphics.FillRectangle(barBrush, x, y, barWidth, barHeight);
            graphics.DrawString(bin.Label, labelFont, labelBrush, new PointF(x - 8, chartBottom + 12));
        }

        bitmap.Save(filePath, ImageFormat.Png);
        return new WeatherChartResult
        {
            ChartType = "histogram_chart",
            FilePath = filePath,
            Width = width,
            Height = height,
            SeriesCount = bins.Count
        };
    }

    private VisualizationResult BuildLineVisualization(WeatherComparisonResult comparison)
    {
        var rows = comparison.Series
            .SelectMany(series => series.Points.Where(static point => point.HasValue).Select(point => new Dictionary<string, object?>
            {
                ["time"] = point.Time,
                ["city"] = series.City,
                [comparison.Element] = point.Value,
                ["source"] = series.SourceName
            }))
            .OrderBy(row => row["time"])
            .ToList();

        return new VisualizationResult
        {
            Type = "line_chart",
            Title = $"{string.Join(" 与 ", comparison.ComparedCities)} {comparison.Element} 折线图",
            Description = comparison.Summary,
            Role = "primary",
            Spec = new VisualizationSpec
            {
                Type = "line_chart",
                Title = $"{string.Join(" 与 ", comparison.ComparedCities)} {comparison.Element} 折线图",
                Description = comparison.Summary,
                Dataset = new VisualizationDataset
                {
                    Fields = ["time", "city", comparison.Element, "source"],
                    Rows = rows
                },
                Encoding = new VisualizationEncoding
                {
                    X = "time",
                    Y = comparison.Element,
                    Series = "city"
                },
                Options = new VisualizationOptions
                {
                    Legend = true,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = ResolveUnit(comparison.Element),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = comparison.TimeRange.StartTime,
                        EndTime = comparison.TimeRange.EndTime,
                        TimeZone = "Asia/Shanghai"
                    }
                }
            }
        };
    }

    private VisualizationResult BuildLineVisualization(WeatherQueryResult weatherResult, WeatherVisualizationRequest request)
    {
        var metric = ResolvePreferredMetric(request.Metric, weatherResult);
        var rows = weatherResult.HourlyData.Select(hour => new Dictionary<string, object?>
        {
            ["time"] = hour.Time,
            ["city"] = weatherResult.City,
            [metric] = ResolveHourlyMetric(hour, metric),
            ["source"] = weatherResult.SourceName
        }).ToList();

        return new VisualizationResult
        {
            Type = "line_chart",
            Title = $"{weatherResult.City} {metric} 折线图",
            Description = weatherResult.Summary ?? $"{weatherResult.City} {metric} time series",
            Role = "primary",
            Spec = new VisualizationSpec
            {
                Type = "line_chart",
                Title = $"{weatherResult.City} {metric} 折线图",
                Description = weatherResult.Summary ?? $"{weatherResult.City} {metric} time series",
                Dataset = new VisualizationDataset
                {
                    Fields = ["time", "city", metric, "source"],
                    Rows = rows
                },
                Encoding = new VisualizationEncoding
                {
                    X = "time",
                    Y = metric,
                    Series = "city"
                },
                Options = new VisualizationOptions
                {
                    Legend = true,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = ResolveUnit(metric, weatherResult.RequestedTask?.UnitPreferences),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = weatherResult.StartTime,
                        EndTime = weatherResult.EndTime,
                        TimeZone = weatherResult.TimeZone
                    }
                }
            }
        };
    }

    private VisualizationResult BuildHistogramVisualization(WeatherQueryResult weatherResult, WeatherVisualizationRequest request)
    {
        var metric = ResolvePreferredMetric(request.Metric, weatherResult);
        var values = weatherResult.HourlyData
            .Select(hour => ResolveHourlyMetric(hour, metric))
            .Where(static value => value.HasValue)
            .Select(static value => value!.Value)
            .ToList();
        var bins = BuildHistogramBins(values);
        var rows = bins.Select(bin => new Dictionary<string, object?>
        {
            ["bin"] = bin.Label,
            ["count"] = bin.Count,
            ["range_start"] = bin.Start,
            ["range_end"] = bin.End,
            ["city"] = weatherResult.City
        }).ToList();

        return new VisualizationResult
        {
            Type = "histogram_chart",
            Title = $"{weatherResult.City} {metric} histogram",
            Description = weatherResult.Summary ?? $"{weatherResult.City} {metric} histogram",
            Role = "primary",
            Spec = new VisualizationSpec
            {
                Type = "histogram_chart",
                Title = $"{weatherResult.City} {metric} histogram",
                Description = weatherResult.Summary ?? $"{weatherResult.City} {metric} histogram",
                Dataset = new VisualizationDataset
                {
                    Fields = ["bin", "count", "range_start", "range_end", "city"],
                    Rows = rows
                },
                Encoding = new VisualizationEncoding
                {
                    X = "bin",
                    Y = "count",
                    Series = "city"
                },
                Options = new VisualizationOptions
                {
                    Legend = false,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = ResolveUnit(metric, weatherResult.RequestedTask?.UnitPreferences),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = weatherResult.StartTime,
                        EndTime = weatherResult.EndTime,
                        TimeZone = weatherResult.TimeZone
                    }
                }
            }
        };
    }

    private VisualizationResult? BuildPieVisualization(WeatherComparisonResult comparison)
    {
        var rows = new List<Dictionary<string, object?>>();
        foreach (var metric in comparison.Metrics)
        {
            var value = ResolvePieMetricValue(metric);
            if (!value.HasValue || value <= 0)
            {
                continue;
            }

            rows.Add(new Dictionary<string, object?>
            {
                ["label"] = metric.City,
                ["value"] = value.Value,
                ["element"] = comparison.Element
            });
        }

        if (rows.Count == 0)
        {
            return null;
        }

        return new VisualizationResult
        {
            Type = "pie_chart",
            Title = $"{comparison.AnalysisType} 饼图",
            Description = comparison.Summary,
            Role = "primary",
            Spec = new VisualizationSpec
            {
                Type = "pie_chart",
                Title = $"{comparison.AnalysisType} 饼图",
                Description = comparison.Summary,
                Dataset = new VisualizationDataset
                {
                    Fields = ["label", "value", "element"],
                    Rows = rows
                },
                Encoding = new VisualizationEncoding
                {
                    X = "label",
                    Y = "value",
                    Series = "label"
                },
                Options = new VisualizationOptions
                {
                    Legend = true,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = ResolveUnit(comparison.Element),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = comparison.TimeRange.StartTime,
                        EndTime = comparison.TimeRange.EndTime,
                        TimeZone = "Asia/Shanghai"
                    }
                }
            }
        };
    }

    private VisualizationResult? BuildPieVisualization(WeatherQueryResult weatherResult, WeatherVisualizationRequest request)
    {
        var metric = string.IsNullOrWhiteSpace(request.Metric) ? "precipitation" : request.Metric;
        if (!string.Equals(metric, "precipitation", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rows = weatherResult.HourlyData
            .Where(static hour => hour.Precipitation.HasValue && hour.Precipitation.Value >= 0)
            .GroupBy(hour => hour.Time.Date)
            .Select(group => new
            {
                Label = group.Key.ToString("MM-dd"),
                Value = group.Sum(hour => hour.Precipitation ?? 0d)
            })
            .Where(static item => item.Value > 0)
            .Select(item => new Dictionary<string, object?>
            {
                ["label"] = item.Label,
                ["value"] = item.Value,
                ["element"] = metric
            })
            .ToList();

        if (rows.Count == 0)
        {
            return null;
        }

        return new VisualizationResult
        {
            Type = "pie_chart",
            Title = $"{weatherResult.City} 累计降水构成饼图",
            Description = weatherResult.Summary ?? $"{weatherResult.City} precipitation composition",
            Role = "primary",
            Spec = new VisualizationSpec
            {
                Type = "pie_chart",
                Title = $"{weatherResult.City} 累计降水构成饼图",
                Description = weatherResult.Summary ?? $"{weatherResult.City} precipitation composition",
                Dataset = new VisualizationDataset
                {
                    Fields = ["label", "value", "element"],
                    Rows = rows
                },
                Encoding = new VisualizationEncoding
                {
                    X = "label",
                    Y = "value",
                    Series = "label"
                },
                Options = new VisualizationOptions
                {
                    Legend = true,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = ResolveUnit(metric, weatherResult.RequestedTask?.UnitPreferences),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = weatherResult.StartTime,
                        EndTime = weatherResult.EndTime,
                        TimeZone = weatherResult.TimeZone
                    }
                }
            }
        };
    }

    private List<VisualizationResult> BuildGaugeVisualizations(WeatherQueryResult weatherResult)
    {
        var results = new List<VisualizationResult>();
        var latest = weatherResult.HourlyData.OrderByDescending(static item => item.Time).FirstOrDefault();
        if (latest == null)
        {
            return results;
        }

        if (latest.Temperature.HasValue)
        {
            results.Add(CreateGaugeVisualization(
                weatherResult,
                "temperature",
                "当前温度",
                latest.Temperature.Value,
                -20,
                45,
                latest.Time));
        }

        if (latest.WindSpeed.HasValue)
        {
            results.Add(CreateGaugeVisualization(
                weatherResult,
                "wind_speed",
                "当前风速",
                latest.WindSpeed.Value,
                0,
                30,
                latest.Time));
        }

        return results;
    }

    private VisualizationResult CreateGaugeVisualization(
        WeatherQueryResult weatherResult,
        string metric,
        string title,
        double value,
        double min,
        double max,
        DateTime sampledAt)
    {
        return new VisualizationResult
        {
            Type = "gauge_card",
            Title = $"{weatherResult.City} {title}",
            Description = $"{weatherResult.City} latest {metric} at {sampledAt:MM-dd HH:mm}",
            Role = "primary",
            Spec = new VisualizationSpec
            {
                Type = "gauge_card",
                Title = $"{weatherResult.City} {title}",
                Description = $"{weatherResult.City} latest {metric} at {sampledAt:MM-dd HH:mm}",
                Dataset = new VisualizationDataset
                {
                    Fields = ["label", "value", "min", "max", "unit", "sampledAt", "city"],
                    Rows =
                    [
                        new Dictionary<string, object?>
                        {
                            ["label"] = title,
                            ["value"] = value,
                            ["min"] = min,
                            ["max"] = max,
                            ["unit"] = ResolveUnit(metric, weatherResult.RequestedTask?.UnitPreferences),
                            ["sampledAt"] = sampledAt,
                            ["city"] = weatherResult.City
                        }
                    ]
                },
                Encoding = new VisualizationEncoding
                {
                    X = "label",
                    Y = "value",
                    Series = "city"
                },
                Options = new VisualizationOptions
                {
                    Legend = false,
                    Tooltip = true,
                    HoverHighlight = true
                },
                Meta = new VisualizationMeta
                {
                    Unit = ResolveUnit(metric, weatherResult.RequestedTask?.UnitPreferences),
                    TimeRange = new DeliveryTimeRange
                    {
                        StartTime = sampledAt,
                        EndTime = sampledAt,
                        TimeZone = weatherResult.TimeZone
                    }
                }
            }
        };
    }

    private static WeatherComparisonResult? ExtractComparisonResult(PluginContext context)
    {
        if (context.Parameters.TryGetValue("allData", out var allData) && allData is Array dataArray)
        {
            foreach (var item in dataArray)
            {
                var dataProperty = item?.GetType().GetProperty("Data");
                var value = dataProperty?.GetValue(item);
                if (value is WeatherComparisonResult comparison)
                {
                    return comparison;
                }
            }
        }

        return context.Parameters.TryGetValue("data", out var data) ? data as WeatherComparisonResult : null;
    }

    private static WeatherQueryResult? ExtractWeatherResult(PluginContext context)
    {
        if (context.Parameters.TryGetValue("allData", out var allData) && allData is Array dataArray)
        {
            for (var index = dataArray.Length - 1; index >= 0; index--)
            {
                var item = dataArray.GetValue(index);
                var dataProperty = item?.GetType().GetProperty("Data");
                var value = dataProperty?.GetValue(item);
                if (value is WeatherQueryResult weather)
                {
                    return weather;
                }
            }
        }

        return context.Parameters.TryGetValue("data", out var data) ? data as WeatherQueryResult : null;
    }

    private static WeatherVisualizationRequest ResolveVisualizationRequest(PluginContext context)
    {
        var chartType = GetString(context, "chartType");
        var outputMode = GetString(context, "outputMode");
        var metric = GetString(context, "metric") ?? GetString(context, "analysisElement");
        var query = context.UserQuery ?? string.Empty;

        if (string.IsNullOrWhiteSpace(chartType))
        {
            chartType = query.Contains("直方图", StringComparison.OrdinalIgnoreCase) || query.Contains("柱状图", StringComparison.OrdinalIgnoreCase)
                ? "histogram_chart"
                : query.Contains("饼图", StringComparison.OrdinalIgnoreCase)
                ? "pie_chart"
                : query.Contains("仪表盘", StringComparison.OrdinalIgnoreCase) || query.Contains("表盘", StringComparison.OrdinalIgnoreCase)
                    ? "gauge_card"
                    : "line_chart";
        }

        if (string.IsNullOrWhiteSpace(outputMode))
        {
            outputMode = query.Contains("像前端", StringComparison.OrdinalIgnoreCase)
                ? "interactive"
                : query.Contains("图和数据都给我", StringComparison.OrdinalIgnoreCase) || query.Contains("同时", StringComparison.OrdinalIgnoreCase)
                    ? "both"
                    : query.Contains("导出图", StringComparison.OrdinalIgnoreCase) || query.Contains("发给我", StringComparison.OrdinalIgnoreCase)
                        ? "artifact"
                        : "interactive";
        }

        return new WeatherVisualizationRequest
        {
            ChartType = chartType,
            OutputMode = outputMode,
            Metric = metric ?? string.Empty,
            GroupBy = GetString(context, "groupBy"),
            SeriesBy = GetString(context, "seriesBy"),
            Granularity = GetString(context, "granularity") ?? "hourly",
            Aggregation = GetString(context, "aggregation")
        };
    }

    private static string? GetString(PluginContext context, string key)
    {
        if (context.Parameters.TryGetValue(key, out var value))
        {
            return value?.ToString();
        }

        if (context.StandardParameters.TryGetValue(key, out var standardValue))
        {
            return standardValue?.ToString();
        }

        return null;
    }

    private static string ResolvePreferredMetric(string? requestedMetric, WeatherQueryResult weatherResult)
    {
        if (!string.IsNullOrWhiteSpace(requestedMetric))
        {
            return requestedMetric!;
        }

        return weatherResult.RequestedTask?.Elements.FirstOrDefault(static element => !string.IsNullOrWhiteSpace(element))
            ?? weatherResult.RequestedElements.FirstOrDefault(static element => !string.IsNullOrWhiteSpace(element))
            ?? weatherResult.ReturnedElements.FirstOrDefault(static element => !string.IsNullOrWhiteSpace(element))
            ?? "temperature";
    }

    private static double? ResolvePieMetricValue(WeatherAnalysisMetric metric)
    {
        return metric.AccumulatedValue
            ?? metric.ThresholdCount
            ?? metric.ThresholdDurationHours
            ?? metric.AverageValue
            ?? metric.CurrentValue
            ?? metric.MaxValue
            ?? metric.Percentile90
            ?? metric.Percentile75
            ?? metric.Percentile50;
    }

    private static double? ResolveHourlyMetric(HourlyWeatherData hour, string metric) => metric switch
    {
        "temperature" => hour.Temperature,
        "humidity" => hour.Humidity,
        "wind_speed" => hour.WindSpeed,
        "precipitation" => hour.Precipitation,
        _ => null
    };

    private string ResolveUnit(string element, WeatherTaskUnitPreferences? preferences = null)
    {
        var preferred = _weatherUnitConversionService.ResolveDisplayUnit(element, preferences);
        return !string.IsNullOrWhiteSpace(preferred)
            ? preferred
            : element switch
            {
                "temperature" => "C",
                "humidity" => "%",
                "wind_speed" => "m/s",
                "precipitation" => "mm",
                "visibility" => "m",
                _ => string.Empty
            };
    }

    private static List<HistogramBin> BuildHistogramBins(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return [];
        }

        var min = values.Min();
        var max = values.Max();
        if (Math.Abs(max - min) < 0.001)
        {
            max = min + 1;
        }

        var binCount = Math.Clamp((int)Math.Ceiling(Math.Sqrt(values.Count)), 4, 8);
        var width = (max - min) / binCount;
        if (width <= 0)
        {
            width = 1;
        }

        var bins = Enumerable.Range(0, binCount)
            .Select(index =>
            {
                var start = min + index * width;
                var end = index == binCount - 1 ? max : start + width;
                return new HistogramBin
                {
                    Start = start,
                    End = end,
                    Label = $"{start:0.#}-{end:0.#}",
                    Count = 0
                };
            })
            .ToList();

        foreach (var value in values)
        {
            var index = (int)Math.Floor((value - min) / width);
            index = Math.Clamp(index, 0, bins.Count - 1);
            bins[index].Count++;
        }

        return bins;
    }
}

public sealed class HistogramBin
{
    public double Start { get; init; }
    public double End { get; init; }
    public string Label { get; init; } = string.Empty;
    public int Count { get; set; }
}

public class WeatherChartResult
{
    public string ChartType { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public int SeriesCount { get; set; }
    public List<VisualizationResult> Visualizations { get; set; } = [];
}
