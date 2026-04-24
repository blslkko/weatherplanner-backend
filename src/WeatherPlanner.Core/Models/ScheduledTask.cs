namespace WeatherPlanner.Core.Models;

public class ScheduledTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    public string SkillName { get; set; } = string.Empty;
    public string WorkflowQuery { get; set; } = string.Empty;
    public WeatherWorkflowDefinition? WorkflowDefinition { get; set; }
    public string CronExpression { get; set; } = string.Empty;
    public Dictionary<string, object> DefaultParams { get; set; } = new();
    public bool IsActive { get; set; } = true;
    public DateTime? LastRun { get; set; }
    public DateTime? NextRun { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
