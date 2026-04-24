using System.Text.Json;

namespace WeatherPlanner.DataSources;

public sealed class LocationRecord
{
    public string CityName { get; init; } = string.Empty;
    public string? Province { get; init; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public bool IsAutoAdded { get; init; }
}

public sealed class LocationMention
{
    public string MatchedText { get; init; } = string.Empty;
    public string CanonicalCityName { get; init; } = string.Empty;
    public int Index { get; init; }
}

public static class LocationCatalog
{
    private static readonly string[] TrimSuffixes =
    [
        "特别行政区",
        "自治州",
        "自治县",
        "地区",
        "新区",
        "林区",
        "市",
        "区",
        "县",
        "州",
        "盟"
    ];

    private static readonly Dictionary<string, string> ManualAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["北京"] = "北京市",
        ["上海"] = "上海市",
        ["广州"] = "广州市",
        ["深圳"] = "深圳市",
        ["杭州"] = "杭州市",
        ["武汉"] = "武汉市",
        ["南京"] = "南京市",
        ["天津"] = "天津市",
        ["青岛"] = "青岛市",
        ["厦门"] = "厦门市",
        ["秦皇岛"] = "秦皇岛市",
        ["秦皇岛机场"] = "秦皇岛市",
        ["北戴河机场"] = "秦皇岛市"
    };

    private static readonly Lazy<IReadOnlyList<LocationRecord>> RecordsLazy = new(LoadRecords);
    private static readonly Lazy<IReadOnlyDictionary<string, LocationRecord>> SearchIndexLazy = new(BuildSearchIndex);
    private static readonly Lazy<IReadOnlyList<string>> SearchNamesLazy = new(() =>
        SearchIndexLazy.Value.Keys
            .OrderByDescending(static name => name.Length)
            .ThenBy(static name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray());

    public static IReadOnlyList<LocationRecord> Records => RecordsLazy.Value;

    public static IReadOnlyList<string> GetAllSearchNames()
    {
        return SearchNamesLazy.Value;
    }

    public static bool TryResolve(string? input, out LocationRecord? record)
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

        if (SearchIndexLazy.Value.TryGetValue(normalized, out var directMatch))
        {
            record = directMatch;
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

    public static string? ResolveCanonicalCityName(string? input)
    {
        return TryResolve(input, out var record) ? record?.CityName : null;
    }

    public static IReadOnlyList<LocationMention> FindMentions(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var mentions = new List<LocationMention>();
        var occupied = new bool[query.Length];

        foreach (var searchName in SearchNamesLazy.Value)
        {
            var startIndex = 0;
            while (startIndex < query.Length)
            {
                var index = query.IndexOf(searchName, startIndex, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    break;
                }

                var end = index + searchName.Length;
                var overlaps = false;
                for (var i = index; i < end; i++)
                {
                    if (i >= occupied.Length || !occupied[i])
                    {
                        continue;
                    }

                    overlaps = true;
                    break;
                }

                if (!overlaps && SearchIndexLazy.Value.TryGetValue(searchName, out var record))
                {
                    for (var i = index; i < end && i < occupied.Length; i++)
                    {
                        occupied[i] = true;
                    }

                    mentions.Add(new LocationMention
                    {
                        MatchedText = searchName,
                        CanonicalCityName = record.CityName,
                        Index = index
                    });
                }

                startIndex = index + searchName.Length;
            }
        }

        return mentions
            .OrderBy(static mention => mention.Index)
            .ThenByDescending(static mention => mention.MatchedText.Length)
            .ToList();
    }

    private static IReadOnlyList<LocationRecord> LoadRecords()
    {
        var path = ResolveCatalogPath();
        if (!File.Exists(path))
        {
            return [];
        }

        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<List<LocationRecord>>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? [];
    }

    private static IReadOnlyDictionary<string, LocationRecord> BuildSearchIndex()
    {
        var index = new Dictionary<string, LocationRecord>(StringComparer.OrdinalIgnoreCase);

        foreach (var record in RecordsLazy.Value)
        {
            foreach (var alias in BuildAliases(record))
            {
                if (!index.ContainsKey(alias))
                {
                    index[alias] = record;
                }
            }
        }

        foreach (var alias in ManualAliases)
        {
            if (!TryResolveAliasTarget(alias.Value, out var record))
            {
                continue;
            }

            var normalizedAlias = Normalize(alias.Key);
            if (!string.IsNullOrWhiteSpace(normalizedAlias))
            {
                index[normalizedAlias] = record;
            }
        }

        return index;
    }

    private static IEnumerable<string> BuildAliases(LocationRecord record)
    {
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddAlias(aliases, record.CityName);

        var trimmed = TrimAdministrativeSuffix(record.CityName);
        if (!string.Equals(trimmed, record.CityName, StringComparison.OrdinalIgnoreCase))
        {
            AddAlias(aliases, trimmed);
        }

        if (!string.IsNullOrWhiteSpace(record.Province))
        {
            AddAlias(aliases, record.Province);
            AddAlias(aliases, $"{record.Province}{record.CityName}");
            AddAlias(aliases, $"{record.Province}{trimmed}");

            var trimmedProvince = TrimAdministrativeSuffix(record.Province);
            AddAlias(aliases, trimmedProvince);
            AddAlias(aliases, $"{trimmedProvince}{record.CityName}");
            AddAlias(aliases, $"{trimmedProvince}{trimmed}");
        }

        return aliases;
    }

    private static bool TryResolveAliasTarget(string canonicalName, out LocationRecord record)
    {
        record = RecordsLazy.Value.FirstOrDefault(item =>
            string.Equals(item.CityName, canonicalName, StringComparison.OrdinalIgnoreCase))!;
        return record != null;
    }

    private static void AddAlias(ISet<string> aliases, string? rawValue)
    {
        var normalized = Normalize(rawValue);
        if (!string.IsNullOrWhiteSpace(normalized))
        {
            aliases.Add(normalized);
        }
    }

    private static string Normalize(string? value)
    {
        return (value ?? string.Empty)
            .Trim()
            .Replace("　", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);
    }

    private static string TrimAdministrativeSuffix(string? value)
    {
        var normalized = Normalize(value);
        foreach (var suffix in TrimSuffixes)
        {
            if (normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return normalized[..^suffix.Length];
            }
        }

        return normalized;
    }

    private static string ResolveCatalogPath()
    {
        var baseDirectory = AppContext.BaseDirectory;
        var outputPath = Path.Combine(baseDirectory, "Data", "city_coordinates.json");
        if (File.Exists(outputPath))
        {
            return outputPath;
        }

        return Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "src", "WeatherPlanner.DataSources", "Data", "city_coordinates.json"));
    }
}
