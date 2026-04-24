using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IWorkflowTemplateService
{
    Task<IEnumerable<WeatherWorkflowTemplate>> GetAllAsync();
    Task<WeatherWorkflowTemplate?> GetByIdAsync(string id);
    Task<WeatherWorkflowTemplate> CreateAsync(CreateWorkflowTemplateRequest request);
    Task<WeatherWorkflowTemplate?> UpdateAsync(string id, UpdateWorkflowTemplateRequest request);
    Task<RenderedWeatherWorkflow?> RenderAsync(string id, IReadOnlyDictionary<string, string>? parameters = null);
    Task DeleteAsync(string id);
}

public class CreateWorkflowTemplateRequest
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public WeatherWorkflowDefinition Definition { get; set; } = new();
    public List<WeatherWorkflowTemplateParameter> Parameters { get; set; } = new();
}

public class UpdateWorkflowTemplateRequest
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public WeatherWorkflowDefinition Definition { get; set; } = new();
    public List<WeatherWorkflowTemplateParameter> Parameters { get; set; } = new();
}
