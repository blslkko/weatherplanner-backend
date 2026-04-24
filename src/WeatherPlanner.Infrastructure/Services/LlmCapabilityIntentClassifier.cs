using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel.ChatCompletion;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using SKChatHistory = Microsoft.SemanticKernel.ChatCompletion.ChatHistory;

namespace WeatherPlanner.Infrastructure.Services;

public sealed class LlmCapabilityIntentClassifier : ICapabilityIntentClassifier
{
    private static readonly TimeSpan ClassificationTimeout = TimeSpan.FromSeconds(1.5);
    private readonly IKernelService _kernelService;
    private readonly ILogger<LlmCapabilityIntentClassifier> _logger;

    public LlmCapabilityIntentClassifier(
        IKernelService kernelService,
        ILogger<LlmCapabilityIntentClassifier> logger)
    {
        _kernelService = kernelService;
        _logger = logger;
    }

    public async Task<CapabilityIntentClassificationResult> ClassifyAsync(
        string currentUserMessage,
        ChatSession? session,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ClassificationTimeout);
            var previousTurn = GetPreviousCompletedTurn(session);
            var prompt = BuildPrompt(
                previousTurn?.UserMessage,
                previousTurn?.AssistantMessage,
                currentUserMessage);

            var chatHistory = new SKChatHistory();
            chatHistory.AddUserMessage(prompt);

            var response = await _kernelService.GetChatMessageContentAsync(
                chatHistory,
                nameof(LlmCapabilityIntentClassifier),
                "capability_intent.classification",
                session?.SessionId ?? "capability-intent",
                cancellationToken: timeoutCts.Token);

            var parsed = ParseResponse(response.Content ?? string.Empty);
            _logger.LogInformation(
                "Capability intent classified as {Intent}/{Topic} with confidence {Confidence:0.00}",
                parsed.Intent,
                parsed.Topic,
                parsed.Confidence);
            return parsed;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Capability intent classification failed, falling back to rule-based flow");
            return new CapabilityIntentClassificationResult
            {
                Intent = CapabilityIntentKind.NotCapabilityQuery,
                Topic = CapabilityIntentTopic.Unknown,
                Confidence = 0,
                Reason = "llm_classification_failed"
            };
        }
    }

    private static ChatTurn? GetPreviousCompletedTurn(ChatSession? session)
    {
        return session?.Turns
            .Where(turn => !string.IsNullOrWhiteSpace(turn.AssistantMessage))
            .OrderByDescending(turn => turn.CreatedAt)
            .FirstOrDefault();
    }

    private static string BuildPrompt(
        string? previousUserMessage,
        string? previousAssistantMessage,
        string currentUserMessage)
    {
        return
$@"你是 WeatherPlanner 的对话路由分类器。你的唯一任务是判断“当前用户消息”是不是在咨询系统能力，而不是发起具体天气服务请求。只输出 JSON，不要输出任何额外解释。JSON 结构必须是：
{{
  ""intent"": ""capability_query | not_capability_query"",
  ""topic"": ""general | charts | data_sources | reports_exports | weather_elements | unknown"",
  ""isFollowUpToPreviousTurn"": true,
  ""confidence"": 0.0,
  ""reason"": ""brief_reason""
}}

分类规则：
1. “能力咨询”指用户在问系统能做什么、支持哪些图表、支持哪些数据源、支持哪些导出或报告、还能查询哪些气象要素。
2. 如果当前句结合上一轮上下文明显是在追问能力范围，也判为 capability_query。
3. 如果当前句是在发起具体任务，例如“给我画北京明天温度图”“查询上海上周降雨并导出 CSV”，判为 not_capability_query。
4. 你只做意图判断，不要回答用户问题。

正例：
- 用户：你有什么功能 -> capability_query / general
- 上一轮刚介绍完能力，用户：你能做哪些图 -> capability_query / charts
- 用户：支持哪些数据源 -> capability_query / data_sources
- 用户：可以导出什么结果 -> capability_query / reports_exports
- 用户：你还可以查询哪些气象要素 -> capability_query / weather_elements

反例：
- 用户：给我画北京明天温度图 -> not_capability_query
- 用户：查询上海上周降雨并导出 CSV -> not_capability_query
- 用户：那就导出成 CSV -> not_capability_query

上一轮用户消息：
{previousUserMessage ?? "(none)"}

上一轮助手消息：
{previousAssistantMessage ?? "(none)"}

当前用户消息：{currentUserMessage}";
    }

    private static CapabilityIntentClassificationResult ParseResponse(string content)
    {
        var json = ExtractJson(content);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var intentRaw = root.TryGetProperty("intent", out var intentElement)
            ? intentElement.GetString()
            : null;
        var topicRaw = root.TryGetProperty("topic", out var topicElement)
            ? topicElement.GetString()
            : null;
        var isFollowUp = root.TryGetProperty("isFollowUpToPreviousTurn", out var followUpElement) &&
            followUpElement.ValueKind is JsonValueKind.True or JsonValueKind.False &&
            followUpElement.GetBoolean();
        var confidence = root.TryGetProperty("confidence", out var confidenceElement) &&
            confidenceElement.ValueKind is JsonValueKind.Number
            ? confidenceElement.GetDouble()
            : 0d;
        var reason = root.TryGetProperty("reason", out var reasonElement)
            ? reasonElement.GetString()
            : null;

        return new CapabilityIntentClassificationResult
        {
            Intent = string.Equals(intentRaw, "capability_query", StringComparison.OrdinalIgnoreCase)
                ? CapabilityIntentKind.CapabilityQuery
                : CapabilityIntentKind.NotCapabilityQuery,
            Topic = ParseTopic(topicRaw),
            IsFollowUpToPreviousTurn = isFollowUp,
            Confidence = confidence,
            Reason = reason
        };
    }

    private static CapabilityIntentTopic ParseTopic(string? topic)
    {
        return topic?.ToLowerInvariant() switch
        {
            "general" => CapabilityIntentTopic.General,
            "charts" => CapabilityIntentTopic.Charts,
            "data_sources" => CapabilityIntentTopic.DataSources,
            "reports_exports" => CapabilityIntentTopic.ReportsAndExports,
            "weather_elements" => CapabilityIntentTopic.WeatherElements,
            _ => CapabilityIntentTopic.Unknown
        };
    }

    private static string ExtractJson(string content)
    {
        var trimmed = content.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstBrace = trimmed.IndexOf('{');
            var lastBrace = trimmed.LastIndexOf('}');
            if (firstBrace >= 0 && lastBrace > firstBrace)
            {
                return trimmed[firstBrace..(lastBrace + 1)];
            }
        }

        return trimmed;
    }
}
