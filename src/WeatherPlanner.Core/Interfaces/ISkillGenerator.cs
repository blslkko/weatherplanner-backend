using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface ISkillGenerator
{
    Task<string> GenerateSkillContentAsync(
        string userQuery,
        IEnumerable<ExecutionStep> executionHistory,
        IEnumerable<ToolCall> toolCalls);
}

public class ToolCall
{
    public string ToolName { get; set; } = string.Empty;
    public Dictionary<string, object> Parameters { get; set; } = new();
    public object? Result { get; set; }
}