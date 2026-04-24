namespace WeatherPlanner.DataSources.Grib2;

public sealed class EcmwfGrib2VariableMapper : IGrib2VariableMapper
{
    private static readonly IReadOnlyDictionary<string, Grib2VariableDefinition> DefaultDefinitions =
        new Dictionary<string, Grib2VariableDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["temperature"] = CreateDirect("temperature", "2t"),
            ["humidity"] = CreateDerived("humidity", "relative_humidity_2m", "2t", "2d"),
            ["wind_speed"] = CreateDerived("wind_speed", "wind_vector_10m", "10u", "10v"),
            ["wind_direction"] = CreateDerived("wind_direction", "wind_vector_10m", "10u", "10v"),
            ["pressure"] = CreateDirect("pressure", "msl", ("fallback", "sp")),
            ["precipitation"] = CreateDirect("precipitation", "tp", ("fallback", "tprate")),
            ["cloud_cover"] = CreateDirect("cloud_cover", "tcc")
        };

    public IReadOnlyDictionary<string, Grib2VariableDefinition> BuildDefinitions(IReadOnlyDictionary<string, string> configuredMapping)
    {
        var definitions = DefaultDefinitions.ToDictionary(
            static pair => pair.Key,
            static pair => Clone(pair.Value),
            StringComparer.OrdinalIgnoreCase);

        foreach (var pair in configuredMapping)
        {
            definitions[pair.Key] = ParseConfiguredDefinition(pair.Key, pair.Value);
        }

        return definitions;
    }

    private static Grib2VariableDefinition ParseConfiguredDefinition(string element, string configuredValue)
    {
        if (string.IsNullOrWhiteSpace(configuredValue))
        {
            return DefaultDefinitions.TryGetValue(element, out var definition)
                ? Clone(definition)
                : CreateDirect(element, element);
        }

        var normalized = configuredValue.Trim();
        if (!normalized.Contains(':', StringComparison.Ordinal))
        {
            return CreateDirect(element, normalized);
        }

        var segments = normalized.Split(':', 2, StringSplitOptions.TrimEntries);
        var derivationKind = segments[0];
        var payload = segments.Length > 1 ? segments[1] : string.Empty;
        var parts = payload
            .Split([',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        return new Grib2VariableDefinition
        {
            Element = element,
            DerivationKind = derivationKind switch
            {
                "direct" => "direct",
                "vector" => "wind_vector_10m",
                "wind_vector_10m" => "wind_vector_10m",
                "rh2m" => "relative_humidity_2m",
                "relative_humidity_2m" => "relative_humidity_2m",
                _ => derivationKind
            },
            SourceVariables = parts.Count > 0 ? parts : [payload]
        };
    }

    private static Grib2VariableDefinition CreateDirect(string element, string variable, params (string key, string value)[] metadata)
    {
        var definition = new Grib2VariableDefinition
        {
            Element = element,
            DerivationKind = "direct",
            SourceVariables = [variable]
        };

        foreach (var item in metadata)
        {
            definition.Metadata[item.key] = item.value;
        }

        return definition;
    }

    private static Grib2VariableDefinition CreateDerived(string element, string derivationKind, params string[] variables)
    {
        return new Grib2VariableDefinition
        {
            Element = element,
            DerivationKind = derivationKind,
            SourceVariables = [.. variables]
        };
    }

    private static Grib2VariableDefinition Clone(Grib2VariableDefinition source)
    {
        return new Grib2VariableDefinition
        {
            Element = source.Element,
            DerivationKind = source.DerivationKind,
            SourceVariables = [.. source.SourceVariables],
            Metadata = new Dictionary<string, string>(source.Metadata, StringComparer.OrdinalIgnoreCase)
        };
    }
}
