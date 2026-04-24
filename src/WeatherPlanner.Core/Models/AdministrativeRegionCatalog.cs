using System.Text.Json;

namespace WeatherPlanner.Core.Models;

public sealed class AdministrativeRegionRecord
{
    public string Code { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string RegionLevel { get; init; } = "city";
    public RegionalBoundingBox BoundingBox { get; init; } = new();
    public List<string> Aliases { get; init; } = [];
    public List<RegionPackMemberRecord> Members { get; init; } = [];
}

public static class AdministrativeRegionCatalog
{
    private static readonly Lazy<IReadOnlyList<AdministrativeRegionRecord>> RecordsLazy = new(LoadRecords);
    private static readonly Lazy<IReadOnlyDictionary<string, AdministrativeRegionRecord>> SearchIndexLazy = new(BuildSearchIndex);
    private static readonly Lazy<IReadOnlyList<string>> SearchNamesLazy = new(() =>
        SearchIndexLazy.Value.Keys
            .OrderByDescending(static item => item.Length)
            .ThenBy(static item => item, StringComparer.OrdinalIgnoreCase)
            .ToArray());

    public static IReadOnlyList<AdministrativeRegionRecord> Records => RecordsLazy.Value;

    public static bool TryResolve(string? input, out AdministrativeRegionRecord? record)
    {
        record = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var normalized = Normalize(input);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        if (SearchIndexLazy.Value.TryGetValue(normalized, out var direct))
        {
            record = direct;
            return true;
        }

        foreach (var searchName in SearchNamesLazy.Value)
        {
            if (!normalized.Contains(searchName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            record = SearchIndexLazy.Value[searchName];
            return true;
        }

        return false;
    }

    public static AdministrativeRegionRecord? GetByCode(string? code)
    {
        return TryResolve(code, out var record) ? record : null;
    }

    public static IReadOnlyList<RegionMember> BuildMembers(AdministrativeRegionRecord? record)
    {
        if (record is null)
        {
            return [];
        }

        return record.Members
            .Select(static member => new RegionMember
            {
                Name = member.Name,
                Code = member.Code,
                MemberType = "administrative"
            })
            .ToArray();
    }

    private static IReadOnlyList<AdministrativeRegionRecord> LoadRecords()
    {
        var path = ResolveCatalogPath();
        if (!File.Exists(path))
        {
            return [];
        }

        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<List<AdministrativeRegionRecord>>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? [];
    }

    private static IReadOnlyDictionary<string, AdministrativeRegionRecord> BuildSearchIndex()
    {
        var index = new Dictionary<string, AdministrativeRegionRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in RecordsLazy.Value)
        {
            AddIndex(index, record.Code, record);
            AddIndex(index, record.DisplayName, record);
            foreach (var alias in record.Aliases)
            {
                AddIndex(index, alias, record);
            }
        }

        return index;
    }

    private static void AddIndex(IDictionary<string, AdministrativeRegionRecord> index, string? term, AdministrativeRegionRecord record)
    {
        var normalized = Normalize(term);
        if (string.IsNullOrWhiteSpace(normalized) || index.ContainsKey(normalized))
        {
            return;
        }

        index[normalized] = record;
    }

    private static string Normalize(string? value)
    {
        return (value ?? string.Empty)
            .Trim()
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("　", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();
    }

    private static string ResolveCatalogPath()
    {
        var baseDirectory = AppContext.BaseDirectory;
        var outputPath = Path.Combine(baseDirectory, "Data", "administrative_regions.json");
        if (File.Exists(outputPath))
        {
            return outputPath;
        }

        return Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "src", "WeatherPlanner.Core", "Data", "administrative_regions.json"));
    }
}
