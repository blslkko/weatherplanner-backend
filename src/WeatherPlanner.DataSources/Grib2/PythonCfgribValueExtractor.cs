using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources.RegionGeometry;

namespace WeatherPlanner.DataSources.Grib2;

public sealed class PythonCfgribValueExtractor : IGrib2ValueExtractor
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly WeatherDataSourceConfig _config;
    private readonly Grib2RegionWindowResolver _regionWindowResolver;
    private readonly ILogger<PythonCfgribValueExtractor> _logger;

    public PythonCfgribValueExtractor(
        WeatherDataSourceConfig config,
        Grib2RegionWindowResolver regionWindowResolver,
        ILogger<PythonCfgribValueExtractor> logger)
    {
        _config = config;
        _regionWindowResolver = regionWindowResolver;
        _logger = logger;
    }

    public async Task<IReadOnlyList<RegionalGridSlice>> ExtractSlicesAsync(
        IReadOnlyList<Grib2LeadFileInventory> files,
        RegionalGridDataRequest request,
        IReadOnlyDictionary<string, Grib2VariableDefinition> variableDefinitions,
        CancellationToken cancellationToken = default)
    {
        if (!_regionWindowResolver.TryResolve(request.Region, out var resolvedWindow, out var errorMessage))
        {
            throw new InvalidOperationException(errorMessage);
        }

        var runtimePath = ResolvePythonRuntimePath();
        if (string.IsNullOrWhiteSpace(runtimePath) || !File.Exists(runtimePath))
        {
            throw new InvalidOperationException("Configured GRIB2 Python runtime is not available.");
        }

        var scriptPath = ResolveScriptPath();
        if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
        {
            throw new InvalidOperationException("Configured GRIB2 extraction script is not available.");
        }

        var slices = new List<RegionalGridSlice>();
        foreach (var file in files.OrderBy(static file => file.ValidTimeUtc))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var payload = new CfgribExtractionRequest
            {
                FilePath = file.FilePath,
                ValidTimeUtc = file.ValidTimeUtc,
                BoundingBox = resolvedWindow.BoundingBox,
                MaxCellsPerSlice = Math.Max(256, _config.MaxGridCellsPerSlice),
                Variables = variableDefinitions.Values
                    .Select(static definition => new CfgribVariableRequest
                    {
                        Element = definition.Element,
                        DerivationKind = definition.DerivationKind,
                        SourceVariables = definition.SourceVariables,
                        Metadata = definition.Metadata
                    })
                    .ToList()
            };

            var extracted = await ExecuteExtractorAsync(runtimePath, scriptPath, payload, cancellationToken);
            foreach (var slice in extracted)
            {
                slice.BoundingBox = resolvedWindow.BoundingBox;
                slice.Metadata["regionGeometryStrategy"] = resolvedWindow.Strategy;
                slice.Metadata["regionGeometryApproximate"] = resolvedWindow.IsApproximate;
                foreach (var item in resolvedWindow.Metadata)
                {
                    slice.Metadata[$"regionGeometry:{item.Key}"] = item.Value;
                }
                ApplySubregionAssignments(slice, resolvedWindow);
                slices.Add(slice);
            }
        }

        return slices;
    }

    private async Task<IReadOnlyList<RegionalGridSlice>> ExecuteExtractorAsync(
        string runtimePath,
        string scriptPath,
        CfgribExtractionRequest payload,
        CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = runtimePath,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            }
        };
        process.StartInfo.ArgumentList.Add(scriptPath);

        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start GRIB2 extraction process.");
        }

        await process.StandardInput.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions));
        await process.StandardInput.FlushAsync();
        process.StandardInput.Close();

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(30, _config.ExtractionTimeoutSeconds)));
        await process.WaitForExitAsync(timeoutCts.Token);

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            var diagnostic = !string.IsNullOrWhiteSpace(stderr) ? stderr : stdout;
            _logger.LogWarning("GRIB2 extraction failed for {FilePath}: {Diagnostic}", payload.FilePath, diagnostic);
            throw new InvalidOperationException($"GRIB2 extraction failed for '{Path.GetFileName(payload.FilePath)}': {FirstLine(diagnostic)}");
        }

        if (!string.IsNullOrWhiteSpace(stderr))
        {
            _logger.LogInformation("GRIB2 extraction stderr for {FilePath}: {Stderr}", payload.FilePath, stderr.Trim());
        }

        var response = JsonSerializer.Deserialize<CfgribExtractionResponse>(stdout, JsonOptions);
        if (response is null)
        {
            throw new InvalidOperationException($"GRIB2 extraction returned an empty response for '{Path.GetFileName(payload.FilePath)}'.");
        }

        if (!response.Success)
        {
            throw new InvalidOperationException(response.ErrorMessage ?? $"GRIB2 extraction failed for '{Path.GetFileName(payload.FilePath)}'.");
        }

        return response.Slices ?? [];
    }

    private void ApplySubregionAssignments(RegionalGridSlice slice, ResolvedRegionGeometry resolvedWindow)
    {
        RegionGeometryCellAssignmentHelper.ApplyAssignments(slice, resolvedWindow);
    }

    private string? ResolvePythonRuntimePath()
    {
        var configured = _config.ResolveExtractorRuntimePath();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        var baseDirectory = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "..", ".venv-grib2", "Scripts", "python.exe")),
            Path.GetFullPath(Path.Combine(baseDirectory, ".venv-grib2", "Scripts", "python.exe"))
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private string? ResolveScriptPath()
    {
        var configured = _config.ResolveExtractorScriptPath();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        var baseDirectory = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDirectory, "Grib2", "Scripts", "extract_grib2_slices.py"),
            Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "src", "WeatherPlanner.DataSources", "Grib2", "Scripts", "extract_grib2_slices.py"))
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static string FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "Unknown extraction error.";
        }

        using var reader = new StringReader(text);
        return reader.ReadLine() ?? "Unknown extraction error.";
    }

    private sealed class CfgribExtractionRequest
    {
        public string FilePath { get; set; } = string.Empty;
        public DateTime ValidTimeUtc { get; set; }
        public RegionalBoundingBox BoundingBox { get; set; } = new();
        public int MaxCellsPerSlice { get; set; } = 4096;
        public List<CfgribVariableRequest> Variables { get; set; } = [];
    }

    private sealed class CfgribVariableRequest
    {
        public string Element { get; set; } = string.Empty;
        public string DerivationKind { get; set; } = "direct";
        public List<string> SourceVariables { get; set; } = [];
        public Dictionary<string, string> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class CfgribExtractionResponse
    {
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
        public List<RegionalGridSlice>? Slices { get; set; }
    }
}
