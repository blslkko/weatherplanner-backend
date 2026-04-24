using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using WeatherPlanner.Core.Models;
using SKChatHistory = Microsoft.SemanticKernel.ChatCompletion.ChatHistory;

namespace WeatherPlanner.Infrastructure.Services;

public interface IKernelService
{
    Kernel GetKernel();
    IChatCompletionService GetChatCompletionService();
    Task<ChatMessageContent> GetChatMessageContentAsync(
        SKChatHistory chatHistory,
        string component,
        string operation,
        string sessionId,
        string? executionId = null,
        int retryCount = 0,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
        SKChatHistory chatHistory,
        string component,
        string operation,
        string sessionId,
        string? executionId = null,
        int retryCount = 0,
        CancellationToken cancellationToken = default);
}

#pragma warning disable SKEXP0010, SKEXP0080
public class KernelService : IKernelService
{
    private readonly Kernel _kernel;
    private readonly IChatCompletionService _chatCompletionService;
    private readonly LlmSettings _settings;
    private readonly ILlmObservationService? _llmObservationService;
    private readonly ILogger<KernelService> _logger;

    public KernelService(LlmSettings settings, IServiceProvider serviceProvider, ILogger<KernelService> logger)
    {
        _settings = settings;
        _logger = logger;
        _llmObservationService = serviceProvider.GetService<ILlmObservationService>();

        var kernelBuilder = Kernel.CreateBuilder();
        ConfigureKernel(kernelBuilder, settings);
        _kernel = kernelBuilder.Build();
        _chatCompletionService = _kernel.GetRequiredService<IChatCompletionService>();
        _logger.LogInformation("Semantic Kernel initialized with {Provider}", settings.Provider);
    }

    private void ConfigureKernel(IKernelBuilder builder, LlmSettings settings)
    {
        try
        {
            switch (settings.Provider.ToLower())
            {
                case "gemini":
                    ConfigureGeminiViaOpenAICompatible(builder, settings);
                    break;
                case "minimax":
                    ConfigureMiniMax(builder, settings);
                    break;
                case "openai":
                default:
                    ConfigureOpenAI(builder, settings);
                    break;
            }
            _logger.LogInformation("AI service configured: {Model}", settings.Model);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AI service configuration failed");
            throw;
        }
    }

    private void ConfigureGeminiViaOpenAICompatible(IKernelBuilder builder, LlmSettings settings)
    {
        var endpoint = string.IsNullOrEmpty(settings.Endpoint)
            ? "https://generativelanguage.googleapis.com/v1beta/openai/"
            : settings.Endpoint;

        builder.AddOpenAIChatCompletion(
            modelId: settings.Model,
            apiKey: settings.ApiKey,
            endpoint: new Uri(endpoint));
    }

    private void ConfigureMiniMax(IKernelBuilder builder, LlmSettings settings)
    {
        var endpoint = string.IsNullOrEmpty(settings.Endpoint)
            ? "https://api.minimax.chat/v1"
            : settings.Endpoint;

        builder.AddOpenAIChatCompletion(
            modelId: settings.Model,
            apiKey: settings.ApiKey,
            endpoint: new Uri(endpoint));
    }

    private void ConfigureOpenAI(IKernelBuilder builder, LlmSettings settings)
    {
        if (!string.IsNullOrEmpty(settings.Endpoint))
        {
            builder.AddOpenAIChatCompletion(
                modelId: settings.Model,
                apiKey: settings.ApiKey,
                endpoint: new Uri(settings.Endpoint));
        }
        else
        {
            builder.AddOpenAIChatCompletion(
                modelId: settings.Model,
                apiKey: settings.ApiKey);
        }
    }

    public Kernel GetKernel() => _kernel;

    public IChatCompletionService GetChatCompletionService() => _chatCompletionService;

    public Task<ChatMessageContent> GetChatMessageContentAsync(
        SKChatHistory chatHistory,
        string component,
        string operation,
        string sessionId,
        string? executionId = null,
        int retryCount = 0,
        CancellationToken cancellationToken = default)
    {
        return ObserveChatCompletionAsync(
            chatHistory,
            component,
            operation,
            sessionId,
            executionId,
            retryCount,
            () => _chatCompletionService.GetChatMessageContentAsync(chatHistory, cancellationToken: cancellationToken));
    }

    public Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
        SKChatHistory chatHistory,
        string component,
        string operation,
        string sessionId,
        string? executionId = null,
        int retryCount = 0,
        CancellationToken cancellationToken = default)
    {
        return ObserveChatCompletionAsync(
            chatHistory,
            component,
            operation,
            sessionId,
            executionId,
            retryCount,
            () => _chatCompletionService.GetChatMessageContentsAsync(chatHistory, cancellationToken: cancellationToken));
    }

    private async Task<T> ObserveChatCompletionAsync<T>(
        SKChatHistory chatHistory,
        string component,
        string operation,
        string sessionId,
        string? executionId,
        int retryCount,
        Func<Task<T>> action)
    {
        if (_llmObservationService == null)
        {
            return await action();
        }

        var prompt = SerializeChatHistory(chatHistory);
        var context = new LlmCallContext
        {
            Component = component,
            Operation = operation,
            SessionId = sessionId,
            ExecutionId = executionId,
            Provider = _settings.Provider,
            Model = _settings.Model,
            Endpoint = _settings.Endpoint,
            Temperature = _settings.Temperature,
            MaxTokens = _settings.MaxTokens,
            IsFallback = false,
            RetryCount = Math.Max(0, retryCount),
            Prompt = prompt
        };

        var startedAt = DateTime.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var activity = _llmObservationService.StartCall(context);

        try
        {
            var result = await action();
            stopwatch.Stop();

            var responseContent = ExtractResponseContent(result);
            var tokenUsage = LlmObservationService.ExtractTokenUsage(ExtractMetadataContainer(result), prompt, responseContent);

            _llmObservationService.CompleteCall(activity, context, new LlmCallResult
            {
                Response = responseContent,
                PromptTokens = tokenUsage.PromptTokens,
                CompletionTokens = tokenUsage.CompletionTokens,
                TotalTokens = tokenUsage.TotalTokens,
                StartTimeUtc = startedAt,
                EndTimeUtc = DateTime.UtcNow,
                LatencyMs = stopwatch.ElapsedMilliseconds
            });

            return result;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _llmObservationService.FailCall(activity, context, ex, startedAt, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    private static string SerializeChatHistory(SKChatHistory chatHistory)
    {
        return string.Join(
            Environment.NewLine,
            chatHistory.Select(message => $"{message.Role}: {message.Content ?? string.Empty}"));
    }

    private static string ExtractResponseContent<T>(T result)
    {
        return result switch
        {
            ChatMessageContent message => message.Content ?? string.Empty,
            IEnumerable<ChatMessageContent> messages => string.Join(Environment.NewLine, messages.Select(m => m.Content ?? string.Empty)),
            _ => result?.ToString() ?? string.Empty
        };
    }

    private static object? ExtractMetadataContainer<T>(T result)
    {
        return result switch
        {
            ChatMessageContent message => message.Metadata,
            IEnumerable<ChatMessageContent> messages => messages.FirstOrDefault()?.Metadata,
            _ => null
        };
    }
}
#pragma warning restore SKEXP0010, SKEXP0080
