namespace WeatherPlanner.DataSources;

public class CityCoordinatesService
{
    public (double lat, double lon, string name)? GetCoordinates(string cityName)
    {
        return LocationCatalog.TryResolve(cityName, out var record)
            ? (record.Latitude, record.Longitude, record.CityName)
            : null;
    }

    public string? ResolveCanonicalCityName(string cityName)
    {
        return LocationCatalog.ResolveCanonicalCityName(cityName);
    }

    public IReadOnlyList<string> GetAllCities()
    {
        return LocationCatalog.Records
            .Select(static record => record.CityName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static city => city, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<string> GetAllSearchNames()
    {
        return LocationCatalog.GetAllSearchNames();
    }

    public IReadOnlyList<LocationMention> FindMentions(string query)
    {
        return LocationCatalog.FindMentions(query);
    }
}
