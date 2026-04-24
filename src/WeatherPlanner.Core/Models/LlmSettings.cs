namespace WeatherPlanner.Core.Models;

public class LlmSettings
{
    public string Provider { get; set; } = "OpenAI";
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gpt-4o-mini";
    public string Endpoint { get; set; } = string.Empty;
    public int MaxTokens { get; set; } = 8192;
    public double Temperature { get; set; } = 0.7;
    public string FallbackProvider { get; set; } = string.Empty;
    public string FallbackApiKey { get; set; } = string.Empty;
    public string FallbackModel { get; set; } = string.Empty;

    public void ResolvePlaceholders()
    {
        ApiKey = WeatherDataSourceConfig.ResolveValue(ApiKey) ?? string.Empty;
        Endpoint = WeatherDataSourceConfig.ResolveValue(Endpoint) ?? string.Empty;
        FallbackApiKey = WeatherDataSourceConfig.ResolveValue(FallbackApiKey) ?? string.Empty;
    }
}
