using System.Collections;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public interface ILlmObservationService
{
    Activity? StartCall(LlmCallContext context);
    void CompleteCall(Activity? activity, LlmCallContext context, LlmCallResult result);
    void FailCall(Activity? activity, LlmCallContext context, Exception exception, DateTime startTimeUtc, long latencyMs);
}

public class LlmCallContext
{
    public string Component { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public string? ExecutionId { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public double? Temperature { get; set; }
    public int? MaxTokens { get; set; }
    public bool IsFallback { get; set; }
    public int RetryCount { get; set; }
    public string Prompt { get; set; } = string.Empty;
}

public class LlmCallResult
{
    public string Response { get; set; } = string.Empty;
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int TotalTokens { get; set; }
    public decimal? EstimatedCost { get; set; }
    public DateTime StartTimeUtc { get; set; }
    public DateTime EndTimeUtc { get; set; }
    public long LatencyMs { get; set; }
}

public class LlmObservationService : ILlmObservationService
{
    public const string ActivitySourceName = "WeatherPlanner.Llm";
    public const string MeterName = "WeatherPlanner.Llm";

    private static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> RequestCounter = Meter.CreateCounter<long>("llm.requests");
    private static readonly Counter<long> ErrorCounter = Meter.CreateCounter<long>("llm.errors");
    private static readonly Histogram<long> PromptTokensHistogram = Meter.CreateHistogram<long>("llm.tokens.prompt", unit: "tokens");
    private static readonly Histogram<long> CompletionTokensHistogram = Meter.CreateHistogram<long>("llm.tokens.completion", unit: "tokens");
    private static readonly Histogram<long> TotalTokensHistogram = Meter.CreateHistogram<long>("llm.tokens.total", unit: "tokens");
    private static readonly Histogram<double> LatencyHistogram = Meter.CreateHistogram<double>("llm.latency", unit: "ms");
    private static readonly Histogram<double> EstimatedCostHistogram = Meter.CreateHistogram<double>("llm.cost.estimated", unit: "usd");
    private static readonly SemaphoreSlim FileWriteLock = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly ILogger<LlmObservationService> _logger;
    private readonly LlmLoggingOptions _options;

    public LlmObservationService(ILogger<LlmObservationService> logger, LlmLoggingOptions options)
    {
        _logger = logger;
        _options = options;
    }

    public Activity? StartCall(LlmCallContext context)
    {
        var activity = ActivitySource.StartActivity(context.Operation, ActivityKind.Client);
        if (activity == null)
        {
            return null;
        }

        activity.SetTag("llm.component", context.Component);
        activity.SetTag("llm.operation", context.Operation);
        activity.SetTag("llm.session_id", context.SessionId);
        activity.SetTag("llm.execution_id", context.ExecutionId);
        activity.SetTag("llm.provider", context.Provider);
        activity.SetTag("llm.model", context.Model);
        activity.SetTag("llm.endpoint", context.Endpoint);
        activity.SetTag("llm.temperature", context.Temperature);
        activity.SetTag("llm.max_tokens", context.MaxTokens);
        activity.SetTag("llm.retry_count", context.RetryCount);
        activity.SetTag("llm.is_fallback", context.IsFallback);
        activity.SetTag("llm.prompt_length", context.Prompt.Length);
        activity.SetTag("llm.prompt_sha256", ComputeSha256(context.Prompt));

        if (_options.RecordPromptContent)
        {
            activity.SetTag("llm.prompt", Truncate(context.Prompt, _options.MaxPromptChars));
        }

        return activity;
    }

    public void CompleteCall(Activity? activity, LlmCallContext context, LlmCallResult result)
    {
        var prompt = _options.RecordPromptContent ? Truncate(context.Prompt, _options.MaxPromptChars) : null;
        var response = _options.RecordResponseContent ? Truncate(result.Response, _options.MaxResponseChars) : null;
        var estimatedCost = _options.EnableCostEstimation
            ? result.EstimatedCost ?? EstimateCost(context.Model, result.PromptTokens, result.CompletionTokens)
            : null;

        if (activity != null)
        {
            activity.SetTag("llm.prompt_tokens", result.PromptTokens);
            activity.SetTag("llm.completion_tokens", result.CompletionTokens);
            activity.SetTag("llm.total_tokens", result.TotalTokens);
            activity.SetTag("llm.response_length", result.Response.Length);
            activity.SetTag("llm.response_sha256", ComputeSha256(result.Response));
            activity.SetTag("llm.success", true);
            activity.SetTag("llm.estimated_cost", estimatedCost);

            if (_options.RecordResponseContent)
            {
                activity.SetTag("llm.response", response);
            }
        }

        RecordMetrics(context, result, success: true, estimatedCost);
        WriteLogEntry(new
        {
            timestamp = result.EndTimeUtc,
            @event = "llm.call",
            traceId = activity?.TraceId.ToString() ?? Activity.Current?.TraceId.ToString(),
            spanId = activity?.SpanId.ToString() ?? Activity.Current?.SpanId.ToString(),
            sessionId = context.SessionId,
            executionId = context.ExecutionId,
            component = context.Component,
            operation = context.Operation,
            provider = context.Provider,
            model = context.Model,
            endpoint = context.Endpoint,
            isFallback = context.IsFallback,
            temperature = context.Temperature,
            maxTokens = context.MaxTokens,
            prompt,
            response,
            promptLength = context.Prompt.Length,
            responseLength = result.Response.Length,
            promptSha256 = ComputeSha256(context.Prompt),
            responseSha256 = ComputeSha256(result.Response),
            promptTokens = result.PromptTokens,
            completionTokens = result.CompletionTokens,
            totalTokens = result.TotalTokens,
            latencyMs = result.LatencyMs,
            retryCount = context.RetryCount,
            estimatedCost,
            success = true,
            errorType = (string?)null,
            errorMessage = (string?)null,
            startedAt = result.StartTimeUtc,
            endedAt = result.EndTimeUtc
        }, result.EndTimeUtc);

        activity?.Stop();
    }

    public void FailCall(Activity? activity, LlmCallContext context, Exception exception, DateTime startTimeUtc, long latencyMs)
    {
        if (activity != null)
        {
            activity.SetTag("llm.success", false);
            activity.SetTag("error.type", exception.GetType().FullName);
            activity.SetTag("error.message", exception.Message);
            activity.SetStatus(ActivityStatusCode.Error, exception.Message);
        }

        ErrorCounter.Add(1, CreateTags(context, success: false));
        LatencyHistogram.Record(latencyMs, CreateTags(context, success: false));

        WriteLogEntry(new
        {
            timestamp = DateTime.UtcNow,
            @event = "llm.call",
            traceId = activity?.TraceId.ToString() ?? Activity.Current?.TraceId.ToString(),
            spanId = activity?.SpanId.ToString() ?? Activity.Current?.SpanId.ToString(),
            sessionId = context.SessionId,
            executionId = context.ExecutionId,
            component = context.Component,
            operation = context.Operation,
            provider = context.Provider,
            model = context.Model,
            endpoint = context.Endpoint,
            isFallback = context.IsFallback,
            temperature = context.Temperature,
            maxTokens = context.MaxTokens,
            prompt = _options.RecordPromptContent ? Truncate(context.Prompt, _options.MaxPromptChars) : null,
            response = (string?)null,
            promptLength = context.Prompt.Length,
            responseLength = 0,
            promptSha256 = ComputeSha256(context.Prompt),
            responseSha256 = (string?)null,
            promptTokens = 0,
            completionTokens = 0,
            totalTokens = 0,
            latencyMs,
            retryCount = context.RetryCount,
            estimatedCost = (decimal?)null,
            success = false,
            errorType = exception.GetType().FullName,
            errorMessage = exception.Message,
            startedAt = startTimeUtc,
            endedAt = DateTime.UtcNow
        }, DateTime.UtcNow);

        activity?.Stop();
    }

    private void RecordMetrics(LlmCallContext context, LlmCallResult result, bool success, decimal? estimatedCost)
    {
        var tags = CreateTags(context, success);
        RequestCounter.Add(1, tags);
        PromptTokensHistogram.Record(result.PromptTokens, tags);
        CompletionTokensHistogram.Record(result.CompletionTokens, tags);
        TotalTokensHistogram.Record(result.TotalTokens, tags);
        LatencyHistogram.Record(result.LatencyMs, tags);

        if (estimatedCost.HasValue)
        {
            EstimatedCostHistogram.Record((double)estimatedCost.Value, tags);
        }
    }

    private TagList CreateTags(LlmCallContext context, bool success)
    {
        return new TagList
        {
            { "llm.component", context.Component },
            { "llm.operation", context.Operation },
            { "llm.provider", context.Provider },
            { "llm.model", context.Model },
            { "llm.is_fallback", context.IsFallback },
            { "llm.success", success }
        };
    }

    private void WriteLogEntry(object entry, DateTime timestamp)
    {
        try
        {
            var path = ResolveLogPath(timestamp);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(entry, JsonOptions);
            FileWriteLock.Wait();
            try
            {
                File.AppendAllText(path, json + Environment.NewLine, Encoding.UTF8);
            }
            finally
            {
                FileWriteLock.Release();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write LLM observation log entry");
        }
    }

    private string ResolveLogPath(DateTime timestamp)
    {
        var configuredPath = _options.JsonLogPath;
        if (configuredPath.Contains("-.jsonl", StringComparison.OrdinalIgnoreCase))
        {
            var suffix = timestamp.ToString("yyyyMMdd");
            return configuredPath.Replace("-.jsonl", $"-{suffix}.jsonl", StringComparison.OrdinalIgnoreCase);
        }

        return configuredPath;
    }

    private static string Truncate(string? value, int maxChars)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Length <= maxChars)
        {
            return value;
        }

        return value[..maxChars] + "...[truncated]";
    }

    private static string ComputeSha256(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes);
    }

    private static decimal? EstimateCost(string model, int promptTokens, int completionTokens)
    {
        var normalized = model.ToLowerInvariant();
        decimal promptRatePer1k;
        decimal completionRatePer1k;

        if (normalized.Contains("gpt-4o-mini") || normalized.Contains("gpt4o-mini"))
        {
            promptRatePer1k = 0.00015m;
            completionRatePer1k = 0.00060m;
        }
        else if (normalized.Contains("gpt-4o") || normalized.Contains("gpt4o"))
        {
            promptRatePer1k = 0.005m;
            completionRatePer1k = 0.015m;
        }
        else
        {
            return null;
        }

        return Math.Round((promptTokens / 1000m * promptRatePer1k) + (completionTokens / 1000m * completionRatePer1k), 8);
    }

    public static (int PromptTokens, int CompletionTokens, int TotalTokens) ExtractTokenUsage(object? responseMetadataContainer, string prompt, string response)
    {
        var metadata = FlattenMetadata(responseMetadataContainer);

        var promptTokens = GetInt(metadata, "prompt_tokens")
            ?? GetInt(metadata, "input_tokens")
            ?? GetInt(metadata, "PromptTokenCount")
            ?? EstimateTokens(prompt);
        var completionTokens = GetInt(metadata, "completion_tokens")
            ?? GetInt(metadata, "output_tokens")
            ?? GetInt(metadata, "CompletionTokenCount")
            ?? EstimateTokens(response);
        var totalTokens = GetInt(metadata, "total_tokens")
            ?? GetInt(metadata, "TotalTokenCount")
            ?? promptTokens + completionTokens;

        return (promptTokens, completionTokens, totalTokens);
    }

    private static Dictionary<string, object?> FlattenMetadata(object? value)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        PopulateMetadata(result, value, prefix: null);
        return result;
    }

    private static void PopulateMetadata(Dictionary<string, object?> target, object? value, string? prefix)
    {
        if (value == null)
        {
            return;
        }

        if (value is IDictionary dictionary)
        {
            foreach (DictionaryEntry entry in dictionary)
            {
                var key = entry.Key?.ToString();
                if (string.IsNullOrWhiteSpace(key))
                {
                    continue;
                }

                var qualifiedKey = string.IsNullOrWhiteSpace(prefix) ? key : $"{prefix}.{key}";
                target[qualifiedKey] = entry.Value;
                PopulateMetadata(target, entry.Value, qualifiedKey);
            }

            return;
        }

        if (value is IEnumerable enumerable && value is not string)
        {
            foreach (var item in enumerable)
            {
                PopulateMetadata(target, item, prefix);
            }

            return;
        }

        var type = value.GetType();
        if (type.IsPrimitive || value is string || value is decimal || value is DateTime || value is DateTimeOffset)
        {
            if (!string.IsNullOrWhiteSpace(prefix))
            {
                target[prefix] = value;
            }

            return;
        }

        foreach (var property in type.GetProperties())
        {
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            object? propertyValue;
            try
            {
                propertyValue = property.GetValue(value);
            }
            catch
            {
                continue;
            }

            var qualifiedKey = string.IsNullOrWhiteSpace(prefix) ? property.Name : $"{prefix}.{property.Name}";
            target[qualifiedKey] = propertyValue;
            PopulateMetadata(target, propertyValue, qualifiedKey);
        }
    }

    private static int? GetInt(IReadOnlyDictionary<string, object?> metadata, string key)
    {
        foreach (var entry in metadata)
        {
            if (!entry.Key.EndsWith(key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            switch (entry.Value)
            {
                case int intValue:
                    return intValue;
                case long longValue when longValue <= int.MaxValue:
                    return (int)longValue;
                case string stringValue when int.TryParse(stringValue, out var parsed):
                    return parsed;
                case JsonElement jsonElement when jsonElement.ValueKind == JsonValueKind.Number && jsonElement.TryGetInt32(out var jsonValue):
                    return jsonValue;
            }
        }

        return null;
    }

    private static int EstimateTokens(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return 0;
        }

        return Math.Max(1, (int)Math.Ceiling(content.Length / 4d));
    }
}
