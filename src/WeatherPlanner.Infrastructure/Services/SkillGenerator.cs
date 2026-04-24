using System.Text;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public class SkillGenerator : ISkillGenerator
{
    private readonly IKernelService _kernelService;
    private readonly IRetryPolicy _retryPolicy;
    private readonly ILogger<SkillGenerator> _logger;

    public SkillGenerator(
        IKernelService kernelService,
        IRetryPolicy retryPolicy,
        ILogger<SkillGenerator> logger)
    {
        _kernelService = kernelService;
        _retryPolicy = retryPolicy;
        _logger = logger;
    }

    public async Task<string> GenerateSkillContentAsync(
        string userQuery,
        IEnumerable<ExecutionStep> executionHistory,
        IEnumerable<ToolCall> toolCalls)
    {
        _logger.LogInformation("Generating skill content for query: {Query}", userQuery);

        var prompt = $@"You are a skill documentation generator. Based on the following execution history, generate a SKILL.md file content.

Original User Query: {userQuery}

Execution Steps:
{string.Join("\n", executionHistory.Select((s, i) => $"{i + 1}. {s.Description} (Plugin: {s.PluginName})"))}

Tool Calls:
{string.Join("\n", toolCalls.Select(t => $"- {t.ToolName}: {System.Text.Json.JsonSerializer.Serialize(t.Parameters)}"))}

Generate a SKILL.md file with:
1. YAML frontmatter (name, description, triggers)
2. Detailed execution workflow
3. Parameters needed
4. Related tools/plugins

Follow the SKILL.md format with YAML frontmatter.";

        try
        {
            var chatHistory = new Microsoft.SemanticKernel.ChatCompletion.ChatHistory();
            chatHistory.AddUserMessage(prompt);

            var response = await _retryPolicy.ExecuteAsync(attempt =>
                _kernelService.GetChatMessageContentsAsync(
                    chatHistory,
                    component: nameof(SkillGenerator),
                    operation: "skill_generation.chat_completion",
                    sessionId: "skill-generator",
                    executionId: null,
                    retryCount: attempt - 1));

            var content = response.FirstOrDefault()?.Content ?? "Failed to generate skill content";

            return content;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate skill content");
            throw;
        }
    }
}
