using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public sealed class RegionalProcessingService : IRegionalProcessingService
{
    public Task<RegionalWeatherQueryResult> ProcessAsync(
        RegionalWeatherTaskRequest taskRequest,
        RegionalGridDataBundle gridData,
        CancellationToken cancellationToken = default)
    {
        if (!gridData.Success)
        {
            return Task.FromResult(RegionalWeatherQueryResult.Failure(gridData.SourceName, gridData.ErrorMessage ?? "Regional grid query failed."));
        }

        var sourceSlices = gridData.GridSlices
            .Select(CloneSlice)
            .ToList();
        var resultMetadata = new Dictionary<string, object?>(gridData.Metadata, StringComparer.OrdinalIgnoreCase);
        var focusedMember = ResolveFocusedMember(taskRequest);
        var focusedSlices = sourceSlices;

        if (focusedMember is not null)
        {
            resultMetadata["regionalFocus:requestedName"] = focusedMember.Name;
            if (!string.IsNullOrWhiteSpace(focusedMember.Code))
            {
                resultMetadata["regionalFocus:requestedCode"] = focusedMember.Code;
            }

            var filteredSlices = FilterSlicesForFocusedMember(sourceSlices, focusedMember);
            var matchedCellCount = filteredSlices.Sum(static slice => slice.Cells.Count);
            resultMetadata["regionalFocus:matchedCellCount"] = matchedCellCount;

            if (matchedCellCount > 0)
            {
                focusedSlices = filteredSlices;
                resultMetadata["regionalFocus:applied"] = true;

                var matchedCell = focusedSlices
                    .SelectMany(static slice => slice.Cells)
                    .FirstOrDefault(static cell => !string.IsNullOrWhiteSpace(cell.SubregionName));
                if (!string.IsNullOrWhiteSpace(matchedCell?.SubregionName))
                {
                    resultMetadata["regionalFocus:matchedMemberName"] = matchedCell.SubregionName;
                }

                if (!string.IsNullOrWhiteSpace(matchedCell?.SubregionCode))
                {
                    resultMetadata["regionalFocus:matchedMemberCode"] = matchedCell.SubregionCode;
                }
            }
            else
            {
                resultMetadata["regionalFocus:applied"] = false;
            }
        }

        var timeSeries = BuildTimeSeries(focusedSlices);
        var aggregations = BuildAggregations(focusedSlices);
        var rankings = BuildRankings(sourceSlices, taskRequest.Processing.RankingTopN);
        if (focusedMember is not null)
        {
            var rankingMatch = rankings.FirstOrDefault(item => MatchesFocusedMember(item.Name, item.Code, focusedMember));
            if (rankingMatch is not null)
            {
                resultMetadata["regionalFocus:rankingContextRetained"] = true;
                resultMetadata["regionalFocus:rank"] = rankingMatch.Rank;
            }
        }

        var returnedElements = focusedSlices
            .Select(static slice => slice.Element)
            .Where(static element => !string.IsNullOrWhiteSpace(element))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static element => element, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var returnedPointCount = focusedSlices.Sum(static slice => slice.Cells.Count);
        var regionLabel = taskRequest.Region.Name
            ?? taskRequest.Region.RegionPackCode
            ?? taskRequest.Region.RegionType;
        var focusedLabel = resultMetadata.TryGetValue("regionalFocus:matchedMemberName", out var matchedMemberName)
            ? matchedMemberName?.ToString()
            : resultMetadata.TryGetValue("regionalFocus:requestedName", out var requestedMemberName) ? requestedMemberName?.ToString() : null;

        return Task.FromResult(new RegionalWeatherQueryResult
        {
            Success = true,
            SourceName = gridData.SourceName,
            Region = taskRequest.Region,
            TimeType = gridData.TimeType,
            StartTime = gridData.StartTime,
            EndTime = gridData.EndTime,
            TimeZone = gridData.TimeZone,
            RequestedInterval = gridData.RequestedInterval,
            RequestedPointCount = gridData.GridSlices.Count,
            ReturnedPointCount = returnedPointCount,
            RequestedTask = taskRequest,
            RequestedElements = taskRequest.Elements.ToArray(),
            ReturnedElements = returnedElements,
            GridSlices = focusedSlices,
            TimeSeries = timeSeries,
            Aggregations = aggregations,
            SubregionRankings = rankings,
            Metadata = resultMetadata,
            Summary = string.IsNullOrWhiteSpace(focusedLabel)
                ? $"{regionLabel} regional forecast returned {focusedSlices.Count} grid slices and {returnedPointCount} cells."
                : $"{regionLabel} regional forecast focused on {focusedLabel} returned {focusedSlices.Count} grid slices and {returnedPointCount} cells."
        });
    }

    private static FocusedRegionalMember? ResolveFocusedMember(RegionalWeatherTaskRequest taskRequest)
    {
        var name = taskRequest.Processing.FocusedMemberName;
        var code = taskRequest.Processing.FocusedMemberCode;

        if (string.IsNullOrWhiteSpace(name) && taskRequest.Region.Metadata.TryGetValue("focusedMemberName", out var metadataName))
        {
            name = metadataName;
        }

        if (string.IsNullOrWhiteSpace(code) && taskRequest.Region.Metadata.TryGetValue("focusedMemberCode", out var metadataCode))
        {
            code = metadataCode;
        }

        if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        return new FocusedRegionalMember(name, code);
    }

    private static List<RegionalGridSlice> FilterSlicesForFocusedMember(
        IReadOnlyList<RegionalGridSlice> slices,
        FocusedRegionalMember focusedMember)
    {
        return slices
            .Select(slice =>
            {
                var filteredCells = slice.Cells
                    .Where(cell => MatchesFocusedMember(cell.SubregionName, cell.SubregionCode, focusedMember))
                    .Select(CloneCell)
                    .ToList();

                return new RegionalGridSlice
                {
                    ValidTime = slice.ValidTime,
                    Element = slice.Element,
                    Unit = slice.Unit,
                    BoundingBox = slice.BoundingBox == null
                        ? null
                        : new RegionalBoundingBox
                        {
                            MinLatitude = slice.BoundingBox.MinLatitude,
                            MinLongitude = slice.BoundingBox.MinLongitude,
                            MaxLatitude = slice.BoundingBox.MaxLatitude,
                            MaxLongitude = slice.BoundingBox.MaxLongitude
                        },
                    LatitudeResolution = slice.LatitudeResolution,
                    LongitudeResolution = slice.LongitudeResolution,
                    Metadata = new Dictionary<string, object?>(slice.Metadata, StringComparer.OrdinalIgnoreCase),
                    Cells = filteredCells
                };
            })
            .Where(static slice => slice.Cells.Count > 0)
            .ToList();
    }

    private static List<RegionalSeriesPoint> BuildTimeSeries(IEnumerable<RegionalGridSlice> slices)
    {
        return slices
            .GroupBy(static slice => slice.ValidTime)
            .OrderBy(static group => group.Key)
            .Select(group =>
            {
                var point = new RegionalSeriesPoint
                {
                    Time = group.Key
                };

                foreach (var elementGroup in group.GroupBy(static slice => slice.Element, StringComparer.OrdinalIgnoreCase))
                {
                    var values = elementGroup
                        .SelectMany(static slice => slice.Cells)
                        .Where(static cell => cell.Value.HasValue)
                        .Select(static cell => cell.Value!.Value)
                        .ToArray();
                    point.Values[elementGroup.Key] = values.Length == 0 ? null : values.Average();
                }

                return point;
            })
            .ToList();
    }

    private static List<RegionalAggregationValue> BuildAggregations(IEnumerable<RegionalGridSlice> slices)
    {
        return slices
            .GroupBy(static slice => slice.Element, StringComparer.OrdinalIgnoreCase)
            .SelectMany(group =>
            {
                var values = group
                    .SelectMany(static slice => slice.Cells)
                    .Where(static cell => cell.Value.HasValue)
                    .Select(static cell => cell.Value!.Value)
                    .ToArray();

                if (values.Length == 0)
                {
                    return Array.Empty<RegionalAggregationValue>();
                }

                var unit = group.Select(static slice => slice.Unit).FirstOrDefault(static unit => !string.IsNullOrWhiteSpace(unit));
                return new[]
                {
                    new RegionalAggregationValue { Element = group.Key, Statistic = "mean", Value = values.Average(), Unit = unit },
                    new RegionalAggregationValue { Element = group.Key, Statistic = "min", Value = values.Min(), Unit = unit },
                    new RegionalAggregationValue { Element = group.Key, Statistic = "max", Value = values.Max(), Unit = unit }
                };
            })
            .ToList();
    }

    private static List<RegionalSubregionRankingItem> BuildRankings(IEnumerable<RegionalGridSlice> slices, int? topN)
    {
        var rankings = slices
            .GroupBy(static slice => slice.Element, StringComparer.OrdinalIgnoreCase)
            .SelectMany(elementGroup =>
                elementGroup
                    .SelectMany(static slice => slice.Cells)
                    .Where(static cell => !string.IsNullOrWhiteSpace(cell.SubregionName) && cell.Value.HasValue)
                    .GroupBy(static cell => $"{cell.SubregionName}||{cell.SubregionCode}", StringComparer.OrdinalIgnoreCase)
                    .Select(group => new
                    {
                        elementGroup.Key,
                        First = group.First(),
                        Value = group.Average(static cell => cell.Value!.Value)
                    })
                    .OrderByDescending(static item => item.Value)
                    .Select((item, index) => new RegionalSubregionRankingItem
                    {
                        Element = item.Key,
                        Statistic = "mean",
                        Name = item.First.SubregionName ?? string.Empty,
                        Code = item.First.SubregionCode,
                        Value = item.Value,
                        Rank = index + 1
                    }))
            .ToList();

        if (topN.HasValue && topN.Value > 0)
        {
            rankings = rankings
                .GroupBy(static item => item.Element, StringComparer.OrdinalIgnoreCase)
                .SelectMany(group => group.OrderBy(static item => item.Rank).Take(topN.Value))
                .ToList();
        }

        return rankings;
    }

    private static bool MatchesFocusedMember(string? name, string? code, FocusedRegionalMember focusedMember)
    {
        var normalizedRequestedName = NormalizeFocusedToken(focusedMember.Name);
        var normalizedRequestedCode = NormalizeFocusedToken(focusedMember.Code);

        return (!string.IsNullOrWhiteSpace(normalizedRequestedName)
                && string.Equals(NormalizeFocusedToken(name), normalizedRequestedName, StringComparison.Ordinal))
            || (!string.IsNullOrWhiteSpace(normalizedRequestedCode)
                && string.Equals(NormalizeFocusedToken(code), normalizedRequestedCode, StringComparison.Ordinal));
    }

    private static string NormalizeFocusedToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return new string(value
            .Where(static character => char.IsLetterOrDigit(character) || char.GetUnicodeCategory(character) == System.Globalization.UnicodeCategory.OtherLetter)
            .Select(static character => char.ToLowerInvariant(character))
            .ToArray());
    }

    private static RegionalGridSlice CloneSlice(RegionalGridSlice slice)
    {
        return new RegionalGridSlice
        {
            ValidTime = slice.ValidTime,
            Element = slice.Element,
            Unit = slice.Unit,
            BoundingBox = slice.BoundingBox == null
                ? null
                : new RegionalBoundingBox
                {
                    MinLatitude = slice.BoundingBox.MinLatitude,
                    MinLongitude = slice.BoundingBox.MinLongitude,
                    MaxLatitude = slice.BoundingBox.MaxLatitude,
                    MaxLongitude = slice.BoundingBox.MaxLongitude
                },
            LatitudeResolution = slice.LatitudeResolution,
            LongitudeResolution = slice.LongitudeResolution,
            Metadata = new Dictionary<string, object?>(slice.Metadata, StringComparer.OrdinalIgnoreCase),
            Cells = slice.Cells.Select(CloneCell).ToList()
        };
    }

    private static RegionalGridCell CloneCell(RegionalGridCell cell)
    {
        return new RegionalGridCell
        {
            Latitude = cell.Latitude,
            Longitude = cell.Longitude,
            Value = cell.Value,
            SubregionName = cell.SubregionName,
            SubregionCode = cell.SubregionCode,
            Metadata = new Dictionary<string, object?>(cell.Metadata, StringComparer.OrdinalIgnoreCase)
        };
    }

    private sealed record FocusedRegionalMember(string? Name, string? Code);
}
