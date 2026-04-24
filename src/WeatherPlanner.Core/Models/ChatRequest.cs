namespace WeatherPlanner.Core.Models;

public class ChatRequest
{
    public string Message { get; set; } = string.Empty;
    public string? MessageBase64 { get; set; }
    public string? SessionId { get; set; }
    public string? RewriteFromTurnId { get; set; }
    public bool PreferClarification { get; set; }
}
