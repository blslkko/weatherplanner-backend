namespace WeatherPlanner.DataSources.Grib2;

public interface IGrib2InventoryReader
{
    Task<Grib2Inventory> ScanAsync(Grib2InventoryScanRequest request, CancellationToken cancellationToken = default);
}
