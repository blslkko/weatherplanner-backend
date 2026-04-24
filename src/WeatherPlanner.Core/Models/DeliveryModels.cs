namespace WeatherPlanner.Core.Models;

public class DeliverySummary
{
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public List<string> Highlights { get; set; } = [];
    public DeliveryTimeRange? TimeRange { get; set; }
    public List<string> Locations { get; set; } = [];
    public string? AnalysisType { get; set; }
    public List<string> SourceNames { get; set; } = [];
}

public class DeliveryTimeRange
{
    public DateTime? StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public string? TimeZone { get; set; }
}

public class ExecutionOutcome
{
    public string ExecutionId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int StepCount { get; set; }
    public int SuccessfulStepCount { get; set; }
    public int FailedStepCount { get; set; }
    public DateTime CompletedAt { get; set; }
    public DeliverySummary? DeliverySummary { get; set; }
    public DeliveryDecision? DeliveryDecision { get; set; }
}

public class DeliveryDecision
{
    public string ResultSize { get; set; } = "small";
    public string EffectiveGranularity { get; set; } = "hourly";
    public bool AutoVisualizationIncluded { get; set; }
    public List<string> AppliedTransformations { get; set; } = [];
    public List<DeliveryTransformation> TransformationDetails { get; set; } = [];
    public List<string> SuggestedNextActions { get; set; } = [];
    public Dictionary<string, string> SuggestedActionModes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<DeliverySuggestedAction> SuggestedActions { get; set; } = [];
    public DeliveryPresentation? Presentation { get; set; }
    public int PointCount { get; set; }
    public DeliveryReasonDetail? ReasonDetail { get; set; }
    public string? Reason { get; set; }
}

public class DeliveryReasonDetail
{
    public string Kind { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string TextZh { get; set; } = string.Empty;
}

public class DeliveryTransformation
{
    public string Key { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string LabelZh { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? DescriptionZh { get; set; }
    public string? Aggregation { get; set; }
    public string? SliceTime { get; set; }
}

public class DeliveryPresentation
{
    public string ModeKind { get; set; } = "summary_first";
    public string Title { get; set; } = string.Empty;
    public string TitleZh { get; set; } = string.Empty;
    public string ModeTitle { get; set; } = string.Empty;
    public string ModeTitleZh { get; set; } = string.Empty;
    public string ModeDescription { get; set; } = string.Empty;
    public string ModeDescriptionZh { get; set; } = string.Empty;
    public string NextStepDescription { get; set; } = string.Empty;
    public string NextStepDescriptionZh { get; set; } = string.Empty;
}

public class DeliverySuggestedAction
{
    public string Key { get; set; } = string.Empty;
    public string Mode { get; set; } = "draft";
    public bool IsPrimary { get; set; }
    public int Priority { get; set; }
    public string Section { get; set; } = string.Empty;
    public string SectionTitle { get; set; } = string.Empty;
    public string SectionTitleZh { get; set; } = string.Empty;
    public string LabelKind { get; set; } = string.Empty;
    public string PromptKind { get; set; } = string.Empty;
    public string? HintText { get; set; }
    public string? HintTextZh { get; set; }
    public string ElementCategory { get; set; } = "generic";
    public string? PreferredSliceTime { get; set; }
    public List<string> RecommendedSliceTimes { get; set; } = [];
    public bool SupportsCustomTimeOverride { get; set; }
    public string? CustomTimeOverrideHint { get; set; }
    public string? CustomTimeOverrideHintZh { get; set; }
    public string? AggregationSemantic { get; set; }
    public string? ExportGranularity { get; set; }
}

public class ScheduledTaskSummary
{
    public string TaskId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ScheduleDescription { get; set; } = string.Empty;
    public string WorkflowTitle { get; set; } = string.Empty;
    public string WorkflowQuery { get; set; } = string.Empty;
    public DateTime? NextRunLocalTime { get; set; }
    public bool IsActive { get; set; }
    public ScheduledExecutionSummary? LatestExecution { get; set; }
}

public class ScheduledExecutionSummary
{
    public string ExecutionId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime CompletedAt { get; set; }
    public string? DeliveryType { get; set; }
    public string? DeliveryTitle { get; set; }
    public string? Summary { get; set; }
    public string? PrimaryArtifactLabel { get; set; }
    public string? PrimaryArtifactPath { get; set; }
    public string? FailedStepDescription { get; set; }
    public string? SuggestedAction { get; set; }
    public string? Error { get; set; }
}

public class ArtifactBundle
{
    public string BundleId { get; set; } = Guid.NewGuid().ToString();
    public string BundleName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public ChatArtifact? PrimaryArtifact { get; set; }
    public List<ChatArtifact> SecondaryArtifacts { get; set; } = [];
    public string Summary { get; set; } = string.Empty;
}

public class ScheduledExecutionRecord
{
    public string ExecutionId { get; set; } = Guid.NewGuid().ToString();
    public string TaskId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime CompletedAt { get; set; }
    public DeliverySummary? DeliverySummary { get; set; }
    public DeliveryDecision? DeliveryDecision { get; set; }
    public ArtifactBundle? ArtifactBundle { get; set; }
    public List<VisualizationResult> Visualizations { get; set; } = [];
    public string? Error { get; set; }
}
