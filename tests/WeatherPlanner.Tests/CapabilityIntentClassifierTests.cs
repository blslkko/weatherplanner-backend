using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class CapabilityIntentClassifierTests
{
    [Fact]
    public async Task ClassifyAsyncShouldUsePreviousCapabilityTurnForChartFollowUp()
    {
        var classifier = new LlmCapabilityIntentClassifier(
            new StubKernelService(
                """
                {
                  "intent": "capability_query",
                  "topic": "charts",
                  "isFollowUpToPreviousTurn": true,
                  "confidence": 0.96,
                  "reason": "follow_up_to_capability"
                }
                """),
            NullLogger<LlmCapabilityIntentClassifier>.Instance);

        var session = new ChatSession
        {
            SessionId = "session-1",
            Turns =
            [
                new ChatTurn
                {
                    UserMessage = "你有什么功能",
                    AssistantMessage = "我可以帮你做天气查询、图表生成和结果导出。",
                    Status = "completed",
                    CreatedAt = DateTime.UtcNow.AddMinutes(-1)
                }
            ]
        };

        var result = await classifier.ClassifyAsync("你能做哪些图", session);

        Assert.Equal(CapabilityIntentKind.CapabilityQuery, result.Intent);
        Assert.Equal(CapabilityIntentTopic.Charts, result.Topic);
        Assert.True(result.IsFollowUpToPreviousTurn);
        Assert.True(result.Confidence >= 0.70);
    }

    [Fact]
    public async Task ClassifyAsyncShouldRecognizeCapabilityQuestionWithoutHistory()
    {
        var classifier = new LlmCapabilityIntentClassifier(
            new StubKernelService(
                """
                {
                  "intent": "capability_query",
                  "topic": "data_sources",
                  "isFollowUpToPreviousTurn": false,
                  "confidence": 0.91,
                  "reason": "standalone_capability"
                }
                """),
            NullLogger<LlmCapabilityIntentClassifier>.Instance);

        var result = await classifier.ClassifyAsync("支持哪些数据源", null);

        Assert.Equal(CapabilityIntentKind.CapabilityQuery, result.Intent);
        Assert.Equal(CapabilityIntentTopic.DataSources, result.Topic);
        Assert.False(result.IsFollowUpToPreviousTurn);
    }

    [Fact]
    public async Task ClassifyAsyncShouldRecognizeWeatherElementsCapabilityTopic()
    {
        var classifier = new LlmCapabilityIntentClassifier(
            new StubKernelService(
                """
                {
                  "intent": "capability_query",
                  "topic": "weather_elements",
                  "isFollowUpToPreviousTurn": true,
                  "confidence": 0.93,
                  "reason": "weather_elements_follow_up"
                }
                """),
            NullLogger<LlmCapabilityIntentClassifier>.Instance);

        var session = new ChatSession
        {
            SessionId = "session-weather-elements",
            Turns =
            [
                new ChatTurn
                {
                    UserMessage = "帮我查询石家庄明天天气",
                    AssistantMessage = "已完成石家庄明天天气查询。",
                    Status = "completed",
                    CreatedAt = DateTime.UtcNow.AddMinutes(-1)
                }
            ]
        };

        var result = await classifier.ClassifyAsync("你还可以查询哪些气象要素", session);

        Assert.Equal(CapabilityIntentKind.CapabilityQuery, result.Intent);
        Assert.Equal(CapabilityIntentTopic.WeatherElements, result.Topic);
        Assert.True(result.IsFollowUpToPreviousTurn);
        Assert.True(result.Confidence >= 0.70);
    }

    [Fact]
    public async Task ClassifyAsyncShouldReturnNotCapabilityForConcreteWeatherRequest()
    {
        var classifier = new LlmCapabilityIntentClassifier(
            new StubKernelService(
                """
                {
                  "intent": "not_capability_query",
                  "topic": "unknown",
                  "isFollowUpToPreviousTurn": false,
                  "confidence": 0.94,
                  "reason": "concrete_weather_request"
                }
                """),
            NullLogger<LlmCapabilityIntentClassifier>.Instance);

        var result = await classifier.ClassifyAsync("给我画北京明天温度图", null);

        Assert.Equal(CapabilityIntentKind.NotCapabilityQuery, result.Intent);
        Assert.Equal(CapabilityIntentTopic.Unknown, result.Topic);
    }

    [Fact]
    public async Task ClassifyAsyncShouldReturnFallbackWhenKernelFails()
    {
        var classifier = new LlmCapabilityIntentClassifier(
            new ThrowingKernelService(),
            NullLogger<LlmCapabilityIntentClassifier>.Instance);

        var result = await classifier.ClassifyAsync("你有什么功能", null);

        Assert.Equal(CapabilityIntentKind.NotCapabilityQuery, result.Intent);
        Assert.Equal(CapabilityIntentTopic.Unknown, result.Topic);
        Assert.Equal(0d, result.Confidence);
        Assert.Equal("llm_classification_failed", result.Reason);
    }

    private sealed class StubKernelService : IKernelService
    {
        private readonly string _content;

        public StubKernelService(string content)
        {
            _content = content;
        }

        public Kernel GetKernel() => throw new NotSupportedException();

        public IChatCompletionService GetChatCompletionService() => throw new NotSupportedException();

        public Task<ChatMessageContent> GetChatMessageContentAsync(
            Microsoft.SemanticKernel.ChatCompletion.ChatHistory chatHistory,
            string component,
            string operation,
            string sessionId,
            string? executionId = null,
            int retryCount = 0,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ChatMessageContent(AuthorRole.Assistant, _content));
        }

        public Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
            Microsoft.SemanticKernel.ChatCompletion.ChatHistory chatHistory,
            string component,
            string operation,
            string sessionId,
            string? executionId = null,
            int retryCount = 0,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class ThrowingKernelService : IKernelService
    {
        public Kernel GetKernel() => throw new NotSupportedException();

        public IChatCompletionService GetChatCompletionService() => throw new NotSupportedException();

        public Task<ChatMessageContent> GetChatMessageContentAsync(
            Microsoft.SemanticKernel.ChatCompletion.ChatHistory chatHistory,
            string component,
            string operation,
            string sessionId,
            string? executionId = null,
            int retryCount = 0,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("classification failed");
        }

        public Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
            Microsoft.SemanticKernel.ChatCompletion.ChatHistory chatHistory,
            string component,
            string operation,
            string sessionId,
            string? executionId = null,
            int retryCount = 0,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }
}
