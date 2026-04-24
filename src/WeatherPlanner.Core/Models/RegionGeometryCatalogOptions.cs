namespace WeatherPlanner.Core.Models;

public sealed class RegionGeometryCatalogOptions
{
    public bool Enabled { get; set; } = true;
    public string? RootPath { get; set; }
    public List<string> FilePatterns { get; set; } = ["*.geojson"];

    public string? ResolveRootPath()
    {
        if (string.IsNullOrWhiteSpace(RootPath))
        {
            return RootPath;
        }

        if (RootPath.StartsWith("${", StringComparison.Ordinal) && RootPath.EndsWith('}'))
        {
            var envVar = RootPath[2..^1];
            return Environment.GetEnvironmentVariable(envVar) ?? string.Empty;
        }

        return RootPath;
    }
}
