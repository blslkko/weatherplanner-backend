using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.DataSources.RegionGeometry;

namespace WeatherPlanner.Tests;

public class GeoJsonRegionGeometrySourceTests
{
    [Fact]
    public void TryResolveShouldLoadAdministrativeFeatureFromGeoJsonCatalog()
    {
        using var catalog = new TempGeoJsonCatalog();
        catalog.Add("administrative/beijing.geojson", """
            {
              "type": "Feature",
              "properties": {
                "code": "beijing",
                "displayName": "Beijing Municipality",
                "aliases": [ "beijing", "beijing municipality" ],
                "regionType": "administrative",
                "regionLevel": "municipality",
                "members": [
                  { "code": "dongcheng", "name": "Dongcheng", "latitude": 39.93, "longitude": 116.42 },
                  { "code": "chaoyang", "name": "Chaoyang", "latitude": 39.92, "longitude": 116.44 }
                ]
              },
              "geometry": {
                "type": "Polygon",
                "coordinates": [
                  [
                    [115.7, 39.4],
                    [117.4, 39.4],
                    [117.4, 41.1],
                    [115.7, 41.1],
                    [115.7, 39.4]
                  ]
                ]
              }
            }
            """);

        var source = CreateSource(catalog.RootPath);

        var success = source.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.Administrative,
            Name = "beijing"
        }, out var geometry);

        Assert.True(success);
        Assert.Equal("geojson_feature_bbox", geometry.Strategy);
        Assert.True(geometry.IsApproximate);
        Assert.Equal("beijing", geometry.Metadata["administrativeCode"]);
        Assert.Equal("municipality", geometry.Metadata["regionLevel"]);
        Assert.Equal("Polygon", geometry.Metadata["geometryType"]);
        Assert.Equal(2, geometry.Members.Count);
        Assert.Equal(115.7, geometry.BoundingBox.MinLongitude);
        Assert.Equal(41.1, geometry.BoundingBox.MaxLatitude);
    }

    [Fact]
    public void TryResolveShouldLoadRegionPackFeatureFromGeoJsonCatalog()
    {
        using var catalog = new TempGeoJsonCatalog();
        catalog.Add("region_pack/yangtze_delta.geojson", """
            {
              "type": "FeatureCollection",
              "features": [
                {
                  "type": "Feature",
                  "properties": {
                    "code": "yangtze_delta",
                    "displayName": "Yangtze River Delta",
                    "aliases": [ "yangtze delta", "yrd" ],
                    "regionType": "region_pack",
                    "members": [
                      { "code": "shanghai", "name": "Shanghai", "latitude": 31.2304, "longitude": 121.4737 },
                      { "code": "hangzhou", "name": "Hangzhou", "latitude": 30.2741, "longitude": 120.1551 },
                      { "code": "nanjing", "name": "Nanjing", "latitude": 32.0603, "longitude": 118.7969 }
                    ]
                  },
                  "geometry": {
                    "type": "MultiPolygon",
                    "coordinates": [
                      [
                        [
                          [118.0, 29.5],
                          [122.5, 29.5],
                          [122.5, 32.8],
                          [118.0, 32.8],
                          [118.0, 29.5]
                        ]
                      ]
                    ]
                  }
                }
              ]
            }
            """);

        var source = CreateSource(catalog.RootPath);

        var success = source.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.RegionPack,
            Name = "yrd"
        }, out var geometry);

        Assert.True(success);
        Assert.Equal("yangtze_delta", geometry.Metadata["regionPackCode"]);
        Assert.Equal("MultiPolygon", geometry.Metadata["geometryType"]);
        Assert.Equal(3, geometry.Members.Count);
        Assert.Equal(118.0, geometry.BoundingBox.MinLongitude);
        Assert.Equal(32.8, geometry.BoundingBox.MaxLatitude);
    }

    [Fact]
    public void ResolverShouldPreferGeoJsonSourceBeforeAdministrativeCatalog()
    {
        using var catalog = new TempGeoJsonCatalog();
        catalog.Add("administrative/beijing.geojson", """
            {
              "type": "Feature",
              "properties": {
                "code": "beijing",
                "displayName": "Beijing Municipality",
                "aliases": [ "beijing" ],
                "regionType": "administrative",
                "regionLevel": "municipality"
              },
              "geometry": {
                "type": "Polygon",
                "coordinates": [
                  [
                    [115.0, 39.0],
                    [118.0, 39.0],
                    [118.0, 41.5],
                    [115.0, 41.5],
                    [115.0, 39.0]
                  ]
                ]
              }
            }
            """);

        var resolver = new RegionGeometryResolver(
        [
            new ExplicitRegionGeometrySource(),
            CreateSource(catalog.RootPath),
                new AdministrativeRegionGeometrySource(new CityCoordinatesService()),
            new CatalogRegionGeometrySource(new CityCoordinatesService())
        ]);

        var success = resolver.TryResolve(new RegionSelector
        {
            RegionType = RegionTypes.Administrative,
            Name = "beijing"
        }, out var geometry, out var errorMessage);

        Assert.True(success);
        Assert.Null(errorMessage);
        Assert.Equal("geojson_catalog", geometry.Metadata["source"]);
        Assert.Equal("beijing", geometry.Metadata["administrativeCode"]);
        Assert.Equal("geojson_feature_bbox", geometry.Strategy);
    }

    private static GeoJsonRegionGeometrySource CreateSource(string rootPath)
    {
        return new GeoJsonRegionGeometrySource(new RegionGeometryCatalogOptions
        {
            Enabled = true,
            RootPath = rootPath
        });
    }

    private sealed class TempGeoJsonCatalog : IDisposable
    {
        public TempGeoJsonCatalog()
        {
            RootPath = Path.Combine(Path.GetTempPath(), "weatherplanner-geojson-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(RootPath);
        }

        public string RootPath { get; }

        public void Add(string relativePath, string content)
        {
            var fullPath = Path.Combine(RootPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content);
        }

        public void Dispose()
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }
        }
    }
}
