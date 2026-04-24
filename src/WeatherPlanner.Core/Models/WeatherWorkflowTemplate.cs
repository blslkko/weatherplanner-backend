namespace WeatherPlanner.Core.Models;

public class WeatherWorkflowTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public WeatherWorkflowDefinition Definition { get; set; } = new();
    public List<WeatherWorkflowTemplateParameter> Parameters { get; set; } = new();
    public bool IsBuiltIn { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class WeatherWorkflowTemplateListItem
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }
    public int ParameterCount { get; set; }
    public string ExampleQuery { get; set; } = string.Empty;
}
