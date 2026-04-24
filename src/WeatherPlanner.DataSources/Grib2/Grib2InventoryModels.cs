namespace WeatherPlanner.DataSources.Grib2;

public class Grib2InventoryScanRequest
{
    public string RootPath { get; set; } = string.Empty;
    public string FilePattern { get; set; } = "*.grib2";
    public IReadOnlyList<string> RunCycles { get; set; } = Array.Empty<string>();
}

public class Grib2Inventory
{
    public string RootPath { get; set; } = string.Empty;
    public List<Grib2RunInventory> Runs { get; set; } = [];
}

public class Grib2RunInventory
{
    public DateTime RunTimeUtc { get; set; }
    public string Cycle { get; set; } = string.Empty;
    public string DirectoryPath { get; set; } = string.Empty;
    public List<Grib2LeadFileInventory> Files { get; set; } = [];
}

public class Grib2LeadFileInventory
{
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public DateTime RunTimeUtc { get; set; }
    public int LeadHour { get; set; }
    public DateTime ValidTimeUtc { get; set; }
    public long LengthBytes { get; set; }
    public bool Exists { get; set; }
    public bool IsReadable { get; set; }
    public bool IsCorruptedCandidate { get; set; }
    public string? SidecarPath { get; set; }
    public string? SidecarFormat { get; set; }
    public List<Grib2IndexedField> IndexedFields { get; set; } = [];
}

public class Grib2IndexedField
{
    public string? Parameter { get; set; }
    public string? LevelType { get; set; }
    public string? Step { get; set; }
    public long? Offset { get; set; }
    public long? Length { get; set; }
    public Dictionary<string, string> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class Grib2VariableDefinition
{
    public string Element { get; set; } = string.Empty;
    public string DerivationKind { get; set; } = "direct";
    public List<string> SourceVariables { get; set; } = [];
    public Dictionary<string, string> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
