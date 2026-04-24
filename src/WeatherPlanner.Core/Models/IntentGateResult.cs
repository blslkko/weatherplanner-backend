namespace WeatherPlanner.Core.Models;

public class IntentGateResult
{
    public string RequestCategory { get; set; } = "general";
    public string WorkflowPatternHint { get; set; } = "none";
    public string? AnalysisTypeHint { get; set; }
    public string? AnalysisElementHint { get; set; }
    public bool IsFollowUpCandidate { get; set; }
    public bool ContainsWeatherIntent { get; set; }
    public bool RequestsChartArtifact { get; set; }
    public bool RequestsReportArtifact { get; set; }
    public bool RequestsExportArtifact { get; set; }
    public string? ExportTargetHint { get; set; }
    public ClarificationHint? ClarificationHint { get; set; }
}

public class ClarificationHint
{
    public string Type { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}
