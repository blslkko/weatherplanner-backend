using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.DataSources.Grib2;
using WeatherPlanner.DataSources.RegionGeometry;
using Microsoft.Extensions.Logging.Abstractions;

namespace WeatherPlanner.Tests;

public class ECMWFGrib2DataSourceTests
{
    [Fact]
    public async Task InventoryReaderShouldScanRunsAndFlagZeroLengthFiles()
    {
        var root = CreateTempRoot();
        try
        {
            var runDir = Path.Combine(root, "20260323", "t00z");
            Directory.CreateDirectory(runDir);
            await File.WriteAllTextAsync(Path.Combine(runDir, "20260323000000-0h-oper-fc.grib2"), "ok");
            await File.WriteAllBytesAsync(Path.Combine(runDir, "20260323000000-3h-oper-fc.grib2"), []);
            await File.WriteAllTextAsync(
                Path.Combine(runDir, "20260323000000-0h-oper-fc.grib2.index"),
                """
                {"param":"2t","levtype":"sfc","step":"0","_offset":0,"_length":1024}
                {"param":"10u","levtype":"sfc","step":"0","_offset":1024,"_length":1024}
                """);
            await File.WriteAllTextAsync(Path.Combine(runDir, "20260323000000-3h-oper-fc.grib2.abcde.idx"), "cfgrib");

            var reader = new FileSystemGrib2InventoryReader();
            var inventory = await reader.ScanAsync(new Grib2InventoryScanRequest
            {
                RootPath = root,
                RunCycles = ["t00z"]
            });

            var run = Assert.Single(inventory.Runs);
            Assert.Equal("t00z", run.Cycle);
            Assert.Equal(2, run.Files.Count);
            Assert.Contains(run.Files, static file => file.LeadHour == 0 && file.IsReadable && !file.IsCorruptedCandidate);
            Assert.Contains(run.Files, static file => file.LeadHour == 3 && file.IsCorruptedCandidate);

            var zeroHour = Assert.Single(run.Files, static file => file.LeadHour == 0);
            Assert.Equal("ecmwf_index_jsonl", zeroHour.SidecarFormat);
            Assert.Equal(2, zeroHour.IndexedFields.Count);
            Assert.Contains(zeroHour.IndexedFields, static field => field.Parameter == "2t");

            var threeHour = Assert.Single(run.Files, static file => file.LeadHour == 3);
            Assert.Equal("cfgrib_idx", threeHour.SidecarFormat);
            Assert.Empty(threeHour.IndexedFields);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void VariableMapperShouldUseOfficialEcmwfOpenDataDefinitions()
    {
        var mapper = new EcmwfGrib2VariableMapper();
        var definitions = mapper.BuildDefinitions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal("direct", definitions["temperature"].DerivationKind);
        Assert.Equal(["2t"], definitions["temperature"].SourceVariables);

        Assert.Equal("wind_vector_10m", definitions["wind_speed"].DerivationKind);
        Assert.Equal(["10u", "10v"], definitions["wind_speed"].SourceVariables);

        Assert.Equal("wind_vector_10m", definitions["wind_direction"].DerivationKind);
        Assert.Equal(["10u", "10v"], definitions["wind_direction"].SourceVariables);

        Assert.Equal("relative_humidity_2m", definitions["humidity"].DerivationKind);
        Assert.Equal(["2t", "2d"], definitions["humidity"].SourceVariables);
    }

    [Fact]
    public async Task DataSourceShouldSelectMatchingFilesAndReturnSlices()
    {
        var root = CreateTempRoot();
        try
        {
            var runDir = Path.Combine(root, "20260323", "t00z");
            Directory.CreateDirectory(runDir);
            await File.WriteAllTextAsync(Path.Combine(runDir, "20260323000000-0h-oper-fc.grib2"), "ok");
            await File.WriteAllTextAsync(Path.Combine(runDir, "20260323000000-3h-oper-fc.grib2"), "ok");
            await File.WriteAllBytesAsync(Path.Combine(runDir, "20260323000000-6h-oper-fc.grib2"), []);

            var config = new WeatherDataSourceConfig
            {
                Name = "GRIB2",
                Enabled = true,
                RootPath = root,
                FilePattern = "*.grib2",
                SupportedTimeTypes = ["Forecast"],
                SupportedRegionTypes = [RegionTypes.Administrative, RegionTypes.BoundingBox],
                SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Forecast"] = ["temperature"]
                },
                VariableMapping = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["temperature"] = "2t"
                }
            };

            var dataSource = new ECMWFGrib2DataSource(
                config,
                new FileSystemGrib2InventoryReader(),
                new FakeValueExtractor(),
                new EcmwfGrib2VariableMapper());

            var result = await dataSource.QueryGridDataAsync(new RegionalGridDataRequest
            {
                Region = new RegionSelector
                {
                    RegionType = RegionTypes.Administrative,
                    Name = "北京市"
                },
                TimeType = WeatherTimeType.Forecast,
                StartTime = new DateTime(2026, 3, 23, 0, 0, 0, DateTimeKind.Utc),
                EndTime = new DateTime(2026, 3, 23, 5, 59, 59, DateTimeKind.Utc),
                RequestedInterval = "hourly",
                RequiredParameters = ["temperature"]
            });

            Assert.True(result.Success);
            var slice = Assert.Single(result.GridSlices);
            Assert.Equal("temperature", slice.Element);
            Assert.Equal(new DateTime(2026, 3, 23, 0, 0, 0, DateTimeKind.Utc), slice.ValidTime);
            Assert.Single(slice.Cells);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PythonCfgribValueExtractorShouldExtractRealSlicesWhenLocalRuntimeIsAvailable()
    {
        const string runtimePath = @"H:\WeatherPlanner\.venv-grib2\Scripts\python.exe";
        const string gribRoot = @"H:\WeatherKernelPlugin\Data\Grib2";
        if (!File.Exists(runtimePath) || !Directory.Exists(gribRoot))
        {
            return;
        }

        var filePath = Directory
            .EnumerateFiles(gribRoot, "*.grib2", SearchOption.AllDirectories)
            .FirstOrDefault(path => new FileInfo(path).Length > 0);
        if (filePath is null)
        {
            return;
        }

        var extractor = new PythonCfgribValueExtractor(
            new WeatherDataSourceConfig
            {
                Name = "GRIB2",
                ExtractorRuntimePath = runtimePath,
                MaxGridCellsPerSlice = 256
            },
            new Grib2RegionWindowResolver(
                new RegionGeometryResolver(
                [
                    new ExplicitRegionGeometrySource(),
                    new AdministrativeRegionGeometrySource(new CityCoordinatesService()),
                    new CatalogRegionGeometrySource(new CityCoordinatesService())
                ])),
            NullLogger<PythonCfgribValueExtractor>.Instance);

        var slices = await extractor.ExtractSlicesAsync(
            [
                new Grib2LeadFileInventory
                {
                    FilePath = filePath,
                    ValidTimeUtc = new DateTime(2026, 3, 23, 0, 0, 0, DateTimeKind.Utc)
                }
            ],
            new RegionalGridDataRequest
            {
                Region = new RegionSelector
                {
                    RegionType = RegionTypes.BoundingBox,
                    BoundingBox = new RegionalBoundingBox
                    {
                        MinLatitude = 39.0,
                        MinLongitude = 115.5,
                        MaxLatitude = 41.0,
                        MaxLongitude = 117.5
                    }
                },
                RequiredParameters = ["temperature", "wind_speed"]
            },
            new EcmwfGrib2VariableMapper().BuildDefinitions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["temperature"] = "2t",
                ["wind_speed"] = "vector:10u,10v"
            }));

        Assert.NotEmpty(slices);
        Assert.Contains(slices, static slice => slice.Element == "temperature" && slice.Cells.Count > 0);
        Assert.Contains(slices, static slice => slice.Element == "wind_speed" && slice.Cells.Count > 0);
    }

    private static string CreateTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"wp-grib2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private sealed class FakeValueExtractor : IGrib2ValueExtractor
    {
        public Task<IReadOnlyList<RegionalGridSlice>> ExtractSlicesAsync(
            IReadOnlyList<Grib2LeadFileInventory> files,
            RegionalGridDataRequest request,
            IReadOnlyDictionary<string, Grib2VariableDefinition> variableDefinitions,
            CancellationToken cancellationToken = default)
        {
            var first = Assert.Single(files, static file => file.LeadHour == 0);
            Assert.Equal("direct", variableDefinitions["temperature"].DerivationKind);
            Assert.Equal(["2t"], variableDefinitions["temperature"].SourceVariables);

            return Task.FromResult<IReadOnlyList<RegionalGridSlice>>(
            [
                new RegionalGridSlice
                {
                    ValidTime = first.ValidTimeUtc,
                    Element = "temperature",
                    Unit = "C",
                    Cells =
                    [
                        new RegionalGridCell
                        {
                            Latitude = 39.9,
                            Longitude = 116.4,
                            Value = 21.5
                        }
                    ]
                }
            ]);
        }
    }
}
