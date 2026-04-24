namespace WeatherPlanner.Core.Models;

public class QueryCompletenessResult
{
    public string Status { get; set; } = "ready";
    public string RequestCategory { get; set; } = "general";
    public Dictionary<string, object> ResolvedSlots { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> MissingSlots { get; set; } = [];
    public Dictionary<string, object> AssumedSlots { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ClarificationRequest> ClarificationRequests { get; set; } = [];
}
