using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources.Grib2;

public sealed class ECMWFGrib2DataSource : IGridForecastDataSource
{
    private readonly WeatherDataSourceConfig _config;
    private readonly IGrib2InventoryReader _inventoryReader;
    private readonly IGrib2ValueExtractor _valueExtractor;
    private readonly IGrib2VariableMapper _variableMapper;

    public ECMWFGrib2DataSource(
        WeatherDataSourceConfig config,
        IGrib2InventoryReader inventoryReader,
        IGrib2ValueExtractor valueExtractor,
        IGrib2VariableMapper variableMapper)
    {
        _config = config;
        _inventoryReader = inventoryReader;
        _valueExtractor = valueExtractor;
        _variableMapper = variableMapper;
    }

    public string Name => _config.Name;
    public int Priority => _config.Priority;
    public bool IsAvailable => _config.Enabled && !string.IsNullOrWhiteSpace(_config.ResolveRootPath()) && Directory.Exists(_config.ResolveRootPath()!);
    public IReadOnlyCollection<string> SupportedRegionTypes => _config.SupportedRegionTypes.Count > 0
        ? _config.SupportedRegionTypes
        : [RegionTypes.Administrative, RegionTypes.RegionPack, RegionTypes.BoundingBox];
    public IReadOnlyCollection<string> SupportedTimeTypes => _config.SupportedTimeTypes;
    public IReadOnlyCollection<string> SupportedElements => _config.SupportedElements.Count > 0
        ? _config.SupportedElements
        : _config.SupportedElementsByTimeType.Values.SelectMany(static items => items).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public bool Supports(RegionalWeatherQueryRequest request)
    {
        return IsAvailable
            && SupportedRegionTypes.Contains(request.Region.RegionType, StringComparer.OrdinalIgnoreCase)
            && SupportedTimeTypes.Contains(request.TimeType.ToString(), StringComparer.OrdinalIgnoreCase)
            && (request.RequiredParameters.Count == 0
                || request.RequiredParameters.All(element => SupportedElements.Contains(element, StringComparer.OrdinalIgnoreCase)));
    }

    public async Task<RegionalWeatherQueryResult> QueryAsync(RegionalWeatherQueryRequest request, CancellationToken cancellationToken = default)
    {
        var gridBundle = await QueryGridDataAsync(new RegionalGridDataRequest
        {
            Region = request.Region,
            TimeType = request.TimeType,
            StartTime = request.StartTime,
            EndTime = request.EndTime,
            TimeZone = request.TimeZone,
            RequestedInterval = request.RequestedInterval,
            RequiredParameters = request.RequiredParameters,
            RequestedTask = request.RequestedTask
        }, cancellationToken);

        if (!gridBundle.Success)
        {
            return RegionalWeatherQueryResult.Failure(Name, gridBundle.ErrorMessage ?? "ECMWF GRIB2 query failed.");
        }

        return new RegionalWeatherQueryResult
        {
            Success = true,
            SourceName = Name,
            Region = request.Region,
            TimeType = request.TimeType,
            StartTime = request.StartTime,
            EndTime = request.EndTime,
            TimeZone = request.TimeZone,
            RequestedInterval = request.RequestedInterval,
            RequestedTask = request.RequestedTask,
            RequestedElements = request.RequiredParameters,
            ReturnedElements = gridBundle.RequestedElements,
            GridSlices = gridBundle.GridSlices
        };
    }

    public async Task<RegionalGridDataBundle> QueryGridDataAsync(RegionalGridDataRequest request, CancellationToken cancellationToken = default)
    {
        if (!IsAvailable)
        {
            return RegionalGridDataBundle.Failure(Name, "ECMWF GRIB2 root path is not available.");
        }

        var inventory = await _inventoryReader.ScanAsync(new Grib2InventoryScanRequest
        {
            RootPath = _config.ResolveRootPath()!,
            FilePattern = string.IsNullOrWhiteSpace(_config.FilePattern) ? "*.grib2" : _config.FilePattern!,
            RunCycles = _config.RunCycles
        }, cancellationToken);

        var candidateRun = inventory.Runs
            .Select(run => new
            {
                Run = run,
                Files = run.Files
                    .Where(file => file.ValidTimeUtc >= request.StartTime.ToUniversalTime()
                        && file.ValidTimeUtc <= request.EndTime.ToUniversalTime()
                        && file.Exists
                        && file.IsReadable
                        && !file.IsCorruptedCandidate)
                    .ToList()
            })
            .Where(static item => item.Files.Count > 0)
            .OrderByDescending(static item => item.Run.RunTimeUtc)
            .FirstOrDefault();

        if (candidateRun is null)
        {
            return RegionalGridDataBundle.Failure(Name, "No ECMWF GRIB2 files matched the requested regional forecast time range.");
        }

        IReadOnlyList<RegionalGridSlice> slices;
        try
        {
            var variableDefinitions = _variableMapper.BuildDefinitions(_config.VariableMapping);
            slices = await _valueExtractor.ExtractSlicesAsync(candidateRun.Files, request, variableDefinitions, cancellationToken);
        }
        catch (Exception ex)
        {
            return RegionalGridDataBundle.Failure(Name, ex.Message);
        }

        if (slices.Count == 0)
        {
            var indexedParameters = candidateRun.Files
                .SelectMany(static file => file.IndexedFields)
                .Select(static field => field.Parameter)
                .Where(static parameter => !string.IsNullOrWhiteSpace(parameter))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var reason = indexedParameters.Count > 0
                ? $"ECMWF GRIB2 inventory matched files and indexed parameters [{string.Join(", ", indexedParameters)}], but field value extraction is not implemented yet."
                : "ECMWF GRIB2 inventory matched files, but no grid slices could be extracted yet.";

            return RegionalGridDataBundle.Failure(Name, reason);
        }

        return new RegionalGridDataBundle
        {
            Success = true,
            SourceName = Name,
            Region = request.Region,
            TimeType = request.TimeType,
            StartTime = request.StartTime,
            EndTime = request.EndTime,
            TimeZone = request.TimeZone,
            RequestedInterval = request.RequestedInterval,
            RequestedElements = request.RequiredParameters,
            Metadata = BuildBundleMetadata(slices),
            GridSlices = slices.ToList()
        };
    }

    private static Dictionary<string, object?> BuildBundleMetadata(IReadOnlyList<RegionalGridSlice> slices)
    {
        var metadata = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var firstSlice = slices.FirstOrDefault();
        if (firstSlice is null)
        {
            return metadata;
        }

        if (firstSlice.Metadata.TryGetValue("regionGeometryStrategy", out var strategy))
        {
            metadata["regionGeometryStrategy"] = strategy;
        }

        if (firstSlice.Metadata.TryGetValue("regionGeometryApproximate", out var approximate))
        {
            metadata["regionGeometryApproximate"] = approximate;
        }

        foreach (var item in firstSlice.Metadata.Where(static item => item.Key.StartsWith("regionGeometry:", StringComparison.OrdinalIgnoreCase)))
        {
            metadata[item.Key] = item.Value;
        }

        return metadata;
    }
}
