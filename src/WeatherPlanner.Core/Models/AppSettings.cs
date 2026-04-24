namespace WeatherPlanner.Core.Models;

public class AppSettings
{
    public string Host { get; set; } = "0.0.0.0";
    public int Port { get; set; } = 5000;
    public int MaxTurnCount { get; set; } = 10;
    public int WarningTurnCount { get; set; } = 7;
    public bool EnableSwagger { get; set; } = true;
    public bool EnableTurnCount { get; set; } = true;

    // LLM 日志配置
    public bool EnableLlmLogging { get; set; } = true;
    public bool RecordPrompts { get; set; } = false;
    public bool RecordResponses { get; set; } = true;
    public bool EnableCostEstimation { get; set; } = true;
}
