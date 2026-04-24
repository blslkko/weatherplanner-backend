using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WeatherPlanner.DataSources.Grib2;

public sealed class FileSystemGrib2InventoryReader : IGrib2InventoryReader
{
    private static readonly Regex FileNamePattern = new(
        @"(?<run>\d{14})-(?<lead>\d+)h-.*\.grib2$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public Task<Grib2Inventory> ScanAsync(Grib2InventoryScanRequest request, CancellationToken cancellationToken = default)
    {
        var inventory = new Grib2Inventory
        {
            RootPath = request.RootPath
        };

        if (string.IsNullOrWhiteSpace(request.RootPath) || !Directory.Exists(request.RootPath))
        {
            return Task.FromResult(inventory);
        }

        var files = Directory.GetFiles(
            request.RootPath,
            string.IsNullOrWhiteSpace(request.FilePattern) ? "*.grib2" : request.FilePattern,
            SearchOption.AllDirectories);

        var grouped = new Dictionary<string, Grib2RunInventory>(StringComparer.OrdinalIgnoreCase);
        foreach (var filePath in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fileName = Path.GetFileName(filePath);
            var match = FileNamePattern.Match(fileName);
            if (!match.Success)
            {
                continue;
            }

            if (!DateTime.TryParseExact(
                    match.Groups["run"].Value,
                    "yyyyMMddHHmmss",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var runTimeUtc))
            {
                continue;
            }

            var cycle = InferCycle(filePath, runTimeUtc);
            if (request.RunCycles.Count > 0 &&
                !request.RunCycles.Contains(cycle, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var key = $"{runTimeUtc:O}|{cycle}";
            if (!grouped.TryGetValue(key, out var runInventory))
            {
                runInventory = new Grib2RunInventory
                {
                    RunTimeUtc = runTimeUtc,
                    Cycle = cycle,
                    DirectoryPath = Path.GetDirectoryName(filePath) ?? request.RootPath
                };
                grouped[key] = runInventory;
            }

            var leadHour = int.Parse(match.Groups["lead"].Value, CultureInfo.InvariantCulture);
            var fileInfo = new FileInfo(filePath);
            runInventory.Files.Add(new Grib2LeadFileInventory
            {
                FilePath = filePath,
                FileName = fileName,
                RunTimeUtc = runTimeUtc,
                LeadHour = leadHour,
                ValidTimeUtc = runTimeUtc.AddHours(leadHour),
                LengthBytes = fileInfo.Exists ? fileInfo.Length : 0,
                Exists = fileInfo.Exists,
                IsReadable = fileInfo.Exists && fileInfo.Length > 0,
                IsCorruptedCandidate = fileInfo.Exists && fileInfo.Length == 0
            });

            PopulateSidecarMetadata(runInventory.Files[^1], cancellationToken);
        }

        inventory.Runs = grouped.Values
            .Select(run =>
            {
                run.Files = run.Files
                    .OrderBy(static file => file.LeadHour)
                    .ToList();
                return run;
            })
            .OrderByDescending(static run => run.RunTimeUtc)
            .ThenBy(static run => run.Cycle, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Task.FromResult(inventory);
    }

    private static string InferCycle(string filePath, DateTime runTimeUtc)
    {
        var directory = Path.GetDirectoryName(filePath) ?? string.Empty;
        var match = Regex.Match(directory, @"\\(?<cycle>t\d{2}z)(?:\\|$)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups["cycle"].Value : $"t{runTimeUtc:HH}z";
    }

    private static void PopulateSidecarMetadata(Grib2LeadFileInventory fileInventory, CancellationToken cancellationToken)
    {
        var sidecarPath = FindSidecar(fileInventory.FilePath);
        if (string.IsNullOrWhiteSpace(sidecarPath))
        {
            return;
        }

        fileInventory.SidecarPath = sidecarPath;
        fileInventory.SidecarFormat = ResolveSidecarFormat(sidecarPath);

        if (!string.Equals(fileInventory.SidecarFormat, "ecmwf_index_jsonl", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var line in File.ReadLines(sidecarPath))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                var field = new Grib2IndexedField
                {
                    Parameter = GetString(root, "param"),
                    LevelType = GetString(root, "levtype"),
                    Step = GetString(root, "step"),
                    Offset = GetLong(root, "_offset"),
                    Length = GetLong(root, "_length")
                };

                foreach (var property in root.EnumerateObject())
                {
                    field.Metadata[property.Name] = property.Value.ToString();
                }

                fileInventory.IndexedFields.Add(field);
            }
            catch (JsonException)
            {
                fileInventory.IndexedFields.Clear();
                fileInventory.SidecarFormat = "unknown";
                return;
            }
        }
    }

    private static string? FindSidecar(string filePath)
    {
        var jsonIndex = $"{filePath}.index";
        if (File.Exists(jsonIndex))
        {
            return jsonIndex;
        }

        var simpleIdx = $"{filePath}.idx";
        if (File.Exists(simpleIdx))
        {
            return simpleIdx;
        }

        var directory = Path.GetDirectoryName(filePath);
        var fileName = Path.GetFileName(filePath);
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        return Directory.GetFiles(directory, $"{fileName}*.idx", SearchOption.TopDirectoryOnly)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    private static string ResolveSidecarFormat(string sidecarPath)
    {
        return Path.GetExtension(sidecarPath).ToLowerInvariant() switch
        {
            ".index" => "ecmwf_index_jsonl",
            ".idx" => "cfgrib_idx",
            _ => "unknown"
        };
    }

    private static string? GetString(JsonElement root, string propertyName)
    {
        return root.TryGetProperty(propertyName, out var value)
            ? value.ToString()
            : null;
    }

    private static long? GetLong(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var number) => number,
            _ => null
        };
    }
}
