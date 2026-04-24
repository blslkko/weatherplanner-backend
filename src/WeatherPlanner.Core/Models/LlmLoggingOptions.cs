namespace WeatherPlanner.Core.Models;

public class LlmLoggingOptions
{
    public bool Enabled { get; set; } = true;
    public bool RecordPromptContent { get; set; } = true;
    public bool RecordResponseContent { get; set; } = true;
    public int MaxPromptChars { get; set; } = 16000;
    public int MaxResponseChars { get; set; } = 16000;
    public bool EnableCostEstimation { get; set; } = true;
    public string JsonLogPath { get; set; } = @"H:\WeatherPlanner\logs\llm-.jsonl";
    public LlmLoggingOtlpOptions Otlp { get; set; } = new();
}

public class LlmLoggingOtlpOptions
{
    public bool Enabled { get; set; }
    public string Endpoint { get; set; } = string.Empty;
}
