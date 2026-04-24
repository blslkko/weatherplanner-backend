using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using ExecutionContextModel = WeatherPlanner.Core.Models.ExecutionContext;

namespace WeatherPlanner.Infrastructure.Services;

public class ChatService : IChatService
{
    private readonly IIntentGateService _intentGateService;
    private readonly IQueryCompletenessChecker _queryCompletenessChecker;
    private readonly ICapabilityIntentClassifier _capabilityIntentClassifier;
    private readonly ISystemCapabilityService _systemCapabilityService;
    private readonly IPlannerService _plannerService;
    private readonly ISchedulerService _schedulerService;
    private readonly IResultDeliveryService _resultDeliveryService;
    private readonly ISkillLoader _skillLoader;
    private readonly ISessionStore _sessionStore;
    private readonly IExecutionLogger _executionLogger;
    private readonly ILogger<ChatService> _logger;

    public ChatService(
        IIntentGateService intentGateService,
        IQueryCompletenessChecker queryCompletenessChecker,
        IPlannerService plannerService,
        ISchedulerService schedulerService,
        IResultDeliveryService resultDeliveryService,
        ISkillLoader skillLoader,
        ISessionStore sessionStore,
        IExecutionLogger executionLogger,
        ILogger<ChatService> logger,
        ISystemCapabilityService? systemCapabilityService = null,
        ICapabilityIntentClassifier? capabilityIntentClassifier = null)
    {
        _intentGateService = intentGateService;
        _queryCompletenessChecker = queryCompletenessChecker;
        _capabilityIntentClassifier = capabilityIntentClassifier ?? new NoOpCapabilityIntentClassifier();
        _systemCapabilityService = systemCapabilityService ?? new NoOpSystemCapabilityService();
        _plannerService = plannerService;
        _schedulerService = schedulerService;
        _resultDeliveryService = resultDeliveryService;
        _skillLoader = skillLoader;
        _sessionStore = sessionStore;
        _executionLogger = executionLogger;
        _logger = logger;
    }

    public async Task<ChatResponse> ProcessMessageAsync(ChatRequest request)
    {
        ChatSession? session = null;
        ChatTurn? activeTurn = null;

        try
        {
            var normalizedMessage = QueryTextSanitizer.Normalize(request.Message);
            var sessionId = request.SessionId ?? Guid.NewGuid().ToString();
            session = await _sessionStore.GetSessionAsync(sessionId) ?? new ChatSession
            {
                SessionId = sessionId,
                Metadata = new SessionMetadata { MaxTurnCount = 10 }
            };

            if (!TryRewriteLatestTurn(session, request.RewriteFromTurnId, out var rewriteFailureResponse))
            {
                rewriteFailureResponse.SessionId = session.SessionId;
                return rewriteFailureResponse;
            }

            session.Metadata.TurnCount++;
            session.LastAccessedAt = DateTime.UtcNow;
            session.Messages.Add(new ChatMessage
            {
                Role = "user",
                Content = normalizedMessage,
                Timestamp = DateTime.UtcNow
            });
            activeTurn = new ChatTurn
            {
                UserMessage = normalizedMessage,
                CreatedAt = DateTime.UtcNow
            };
            session.Turns.Add(activeTurn);

            if (!string.Equals(normalizedMessage, request.Message, StringComparison.Ordinal))
            {
                _logger.LogInformation("Normalized incoming message from '{Original}' to '{Normalized}'", request.Message, normalizedMessage);
            }

            _logger.LogInformation("Processing message: {Message}", normalizedMessage);
            _ = await _skillLoader.GetRelevantSkillsAsync(normalizedMessage);

            ChatResponse response;
            if (session.PendingAction != null)
            {
                response = await ResumePendingActionAsync(CloneRequestWithMessage(request, normalizedMessage), session);
            }
            else
            {
                var shouldBypassCapabilityRouting = ShouldBypassCapabilityRouting(normalizedMessage, session);
                if (!shouldBypassCapabilityRouting
                    && _systemCapabilityService.TryCreateAnswer(normalizedMessage, out var capabilityAnswer))
                {
                    response = new ChatResponse
                    {
                        Status = "completed",
                        Message = capabilityAnswer.Message,
                        Capability = CreateCapabilityPayload(capabilityAnswer),
                        IsSuccess = true,
                        Error = null,
                        SessionId = session.SessionId
                    };
                }
                else if (!shouldBypassCapabilityRouting
                    && ShouldTryCapabilityIntentClassification(normalizedMessage, session))
                {
                    var capabilityIntent = await _capabilityIntentClassifier.ClassifyAsync(normalizedMessage, session);
                    if (capabilityIntent.Intent == CapabilityIntentKind.CapabilityQuery &&
                        capabilityIntent.Confidence >= 0.70 &&
                        _systemCapabilityService.TryCreateAnswer(normalizedMessage, capabilityIntent.Topic, out var classifiedCapabilityAnswer))
                    {
                        response = new ChatResponse
                        {
                            Status = "completed",
                            Message = classifiedCapabilityAnswer.Message,
                            Capability = CreateCapabilityPayload(classifiedCapabilityAnswer),
                            IsSuccess = true,
                            Error = null,
                            SessionId = session.SessionId
                        };
                    }
                    else
                    {
                        response = await ExecuteStandardMessageFlowAsync(CloneRequestWithMessage(request, normalizedMessage), normalizedMessage, session);
                    }
                }
                else
                {
                    response = await ExecuteStandardMessageFlowAsync(CloneRequestWithMessage(request, normalizedMessage), normalizedMessage, session);
                }
            }

            response.TurnId = activeTurn.TurnId;
            response.SessionId ??= session.SessionId;
            session.Messages.Add(new ChatMessage
            {
                Role = "assistant",
                Content = response.Message,
                Timestamp = DateTime.UtcNow
            });
            FinalizeTurn(activeTurn, response);
            CaptureTurnSessionSnapshot(activeTurn, session);

            await _sessionStore.SaveSessionAsync(session);
            return response;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing message");

            var failedResponse = new ChatResponse
            {
                TurnId = activeTurn?.TurnId,
                Status = "failed",
                Message = string.Empty,
                IsSuccess = false,
                Error = ex.Message,
                SessionId = session?.SessionId
            };
            FinalizeTurn(activeTurn, failedResponse);

            if (session != null)
            {
                session.Messages.Add(new ChatMessage
                {
                    Role = "assistant",
                    Content = failedResponse.Message,
                    Timestamp = DateTime.UtcNow
                });
                CaptureTurnSessionSnapshot(activeTurn, session);

                try
                {
                    await _sessionStore.SaveSessionAsync(session);
                }
                catch (Exception saveEx)
                {
                    _logger.LogWarning(saveEx, "Failed to save session after chat error");
                }
            }

            return failedResponse;
        }
    }

    private bool ShouldBypassCapabilityRouting(string normalizedMessage, ChatSession session)
    {
        var intentGate = _intentGateService.Analyze(normalizedMessage, session);
        return intentGate.IsFollowUpCandidate
            && intentGate.RequestCategory is "export" or "chart" or "report";
    }

    private sealed class NoOpSystemCapabilityService : ISystemCapabilityService
    {
        public SystemCapabilitySnapshot GetSnapshot() => new();

        public bool TryCreateAnswer(string userQuery, out SystemCapabilityAnswer answer)
        {
            answer = default!;
            return false;
        }

        public bool TryCreateAnswer(string userQuery, CapabilityIntentTopic preferredTopic, out SystemCapabilityAnswer answer)
        {
            answer = default!;
            return false;
        }
    }

    private sealed class NoOpCapabilityIntentClassifier : ICapabilityIntentClassifier
    {
        public Task<CapabilityIntentClassificationResult> ClassifyAsync(
            string currentUserMessage,
            ChatSession? session,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new CapabilityIntentClassificationResult
            {
                Intent = CapabilityIntentKind.NotCapabilityQuery,
                Topic = CapabilityIntentTopic.Unknown,
                Confidence = 0
            });
        }
    }

    private async Task<ChatResponse> ExecuteStandardMessageFlowAsync(ChatRequest request, string normalizedMessage, ChatSession session)
    {
        var intentGate = _intentGateService.Analyze(normalizedMessage, session);

        if (TryBuildRegionalWeatherFollowUpPlan(normalizedMessage, session, intentGate, out var regionalFollowUpPlan, out var regionalFollowUpContext))
        {
            return await ExecutePlannedWorkflowAsync(regionalFollowUpPlan!, regionalFollowUpContext!, session);
        }

        if (TryBuildWeatherFollowUpPlan(normalizedMessage, session, intentGate, out var weatherFollowUpPlan, out var weatherFollowUpContext))
        {
            return await ExecutePlannedWorkflowAsync(weatherFollowUpPlan!, weatherFollowUpContext!, session);
        }

        var completeness = _queryCompletenessChecker.Evaluate(normalizedMessage, intentGate, session, request.PreferClarification);

        if (TryCreateClarification(request, session, completeness, out var clarificationResponse))
        {
            return clarificationResponse;
        }

        if (string.Equals(intentGate.RequestCategory, "schedule", StringComparison.OrdinalIgnoreCase))
        {
            return await HandleScheduleRequestAsync(normalizedMessage, session, intentGate, completeness);
        }

        if (TryBuildFollowUpPlan(normalizedMessage, session, intentGate, out var followUpPlan, out var followUpContext, out var followUpResponse))
        {
            return followUpResponse ?? await ExecutePlannedWorkflowAsync(followUpPlan!, followUpContext!, session);
        }

        var context = new ExecutionContextModel
        {
            ExecutionId = Guid.NewGuid().ToString()
        };

        var chatHistory = new ChatHistory
        {
            Messages = session.Messages.ToList()
        };

        var plan = await _plannerService.PlanAsync(normalizedMessage, chatHistory);
        if (!plan.IsSuccess || plan.Steps.Count == 0)
        {
            return new ChatResponse
            {
                Status = "failed",
                Message = $"I couldn't create a plan for your request. {plan.Error ?? "Please try a different query."}",
                IsSuccess = false,
                Error = plan.Error,
                SessionId = session.SessionId,
                Context = context
            };
        }

        return await ExecutePlannedWorkflowAsync(plan, context, session);
    }

    private static bool ShouldTryCapabilityIntentClassification(string normalizedMessage, ChatSession session)
    {
        if (string.IsNullOrWhiteSpace(normalizedMessage))
        {
            return false;
        }

        var query = normalizedMessage.Trim();

        if (IsWeatherElementsCapabilityFollowUp(query))
        {
            return true;
        }

        if (ContainsAny(query,
            "能不能",
            "还能",
            "还可以",
            "这个能",
            "那能",
            "那就",
            "这种情况",
            "这类",
            "还有哪些",
            "还有什么",
            "支持吗",
            "可以吗"))
        {
            return true;
        }

        var previousTurn = session.Turns
            .Where(turn => !string.IsNullOrWhiteSpace(turn.AssistantMessage))
            .OrderByDescending(turn => turn.CreatedAt)
            .FirstOrDefault();

        if (previousTurn == null)
        {
            return false;
        }

        var previousAssistant = previousTurn.AssistantMessage ?? string.Empty;
        var previousWasCapabilityAnswer =
            previousAssistant.Contains("当前直接支持的图表类型", StringComparison.Ordinal) ||
            previousAssistant.Contains("当前已启用的数据源", StringComparison.Ordinal) ||
            previousAssistant.Contains("当前和报告、导出相关的能力", StringComparison.Ordinal) ||
            previousAssistant.Contains("当前系统可以查询的气象要素", StringComparison.Ordinal) ||
            previousAssistant.Contains("可以。我现在主要支持这些能力", StringComparison.Ordinal);

        if (!previousWasCapabilityAnswer)
        {
            return false;
        }

        return ContainsAny(query,
            "图",
            "图表",
            "数据源",
            "报告",
            "导出",
            "结果",
            "能力",
            "功能",
            "还能",
            "支持",
            "气象要素",
            "天气要素",
            "天气指标",
            "天气参数");
    }

    private static bool IsWeatherElementsCapabilityFollowUp(string query)
    {
        return ContainsAny(query, "气象要素", "天气要素", "天气指标", "天气参数", "气象参数")
            || (ContainsAny(query, "能查", "还能查", "还可以查", "支持", "可以查")
                && ContainsAny(query, "要素", "指标", "参数", "数据项", "字段"));
    }

    private static bool ContainsAny(string value, params string[] tokens)
    {
        return tokens.Any(token => value.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static CapabilityResponsePayload CreateCapabilityPayload(SystemCapabilityAnswer answer)
    {
        return new CapabilityResponsePayload
        {
            QuestionType = answer.QuestionType.ToString(),
            Snapshot = answer.Snapshot
        };
    }

    private async Task<ChatResponse> ExecutePlannedWorkflowAsync(PlanningResult plan, ExecutionContextModel context, ChatSession session)
    {
        var executionResult = await _plannerService.ExecuteAsync(plan, context);
        var artifacts = _resultDeliveryService.EnrichArtifacts(CollectArtifacts(executionResult.StepResults));
        var visualizations = _resultDeliveryService.CollectVisualizations(CollectVisualizations(executionResult.StepResults));
        var deliveryDecision = _resultDeliveryService.BuildDeliveryDecision(plan, executionResult, artifacts);
        var recommendedVisualizations = _resultDeliveryService.BuildRecommendedVisualizations(plan, executionResult, deliveryDecision, visualizations);
        if (recommendedVisualizations.Count > 0)
        {
            visualizations = [.. visualizations, .. recommendedVisualizations];
        }
        var delivery = _resultDeliveryService.BuildDeliverySummary(plan, executionResult, artifacts, deliveryDecision);
        var execution = _resultDeliveryService.BuildExecutionOutcome(executionResult, delivery, deliveryDecision);
        var artifactBundle = _resultDeliveryService.BuildArtifactBundle(artifacts, BuildArtifactBundleName(plan));
        var responseMessage = BuildResponseMessage(plan, executionResult, artifacts);

        if (executionResult.IsSuccess)
        {
            session.CurrentContext = context;
            session.PendingAction = null;
            UpdateWorkMemory(session, executionResult, plan, deliveryDecision);
        }

        return new ChatResponse
        {
            Status = executionResult.IsSuccess ? "completed" : "failed",
            Message = responseMessage,
            IsSuccess = executionResult.IsSuccess,
            Error = executionResult.IsSuccess ? null : executionResult.Error ?? "Some steps failed",
            Context = context,
            SessionId = session.SessionId,
            Artifacts = artifacts,
            Visualizations = visualizations,
            Delivery = delivery,
            DeliveryDecision = deliveryDecision,
            RegionalResult = _resultDeliveryService.BuildRegionalResultPayload(executionResult),
            Execution = execution,
            ArtifactBundle = artifactBundle
        };
    }

    private async Task<ChatResponse> ResumePendingActionAsync(ChatRequest request, ChatSession session)
    {
        var normalizedMessage = QueryTextSanitizer.Normalize(request.Message);
        var pending = session.PendingAction!;

        if (string.Equals(pending.Clarification.Slot, "export_target", StringComparison.OrdinalIgnoreCase))
        {
            if (!pending.Metadata.TryGetValue("stepIds", out _))
            {
                session.PendingAction = null;
                return Failed("Pending export target selection is invalid.", session.SessionId);
            }

            var selectedStepId = ResolveSelectedStepId(normalizedMessage, pending);
            if (string.IsNullOrWhiteSpace(selectedStepId))
            {
                return new ChatResponse
                {
                    Status = "needs_clarification",
                    IsSuccess = false,
                    Message = BuildClarificationMessage(pending.Clarification, null),
                    Clarification = pending.Clarification,
                    PendingActionRef = pending.Id,
                    SessionId = session.SessionId
                };
            }

            session.PendingAction = null;
            var exportContext = FilterContext(session.CurrentContext, [selectedStepId]);
            var resumeIntent = _intentGateService.Analyze(normalizedMessage, session);
            var exportPlan = CreateFollowUpPlan(normalizedMessage, resumeIntent, exportContext, session);
            return await ExecutePlannedWorkflowAsync(exportPlan, exportContext, session);
        }

        session.PendingAction = null;
        var resolvedSlots = MergeResolvedSlots(pending, normalizedMessage);
        var resumedMessage = MergeClarificationAnswer(pending, normalizedMessage, resolvedSlots);
        var intentGate = _intentGateService.Analyze(resumedMessage, session);
        var completeness = _queryCompletenessChecker.Evaluate(resumedMessage, intentGate, session, preferClarification: false);

        foreach (var resolvedSlot in resolvedSlots)
        {
            completeness.ResolvedSlots[resolvedSlot.Key] = resolvedSlot.Value;
        }

        if (TryCreateClarificationForResume(session, pending.OriginalMessage, completeness, out var clarificationResponse))
        {
            return clarificationResponse;
        }

        if (string.Equals(intentGate.RequestCategory, "schedule", StringComparison.OrdinalIgnoreCase))
        {
            return await HandleScheduleRequestAsync(resumedMessage, session, intentGate, completeness);
        }

        if (TryBuildFollowUpPlan(resumedMessage, session, intentGate, out var followUpPlan, out var followUpContext, out var followUpResponse))
        {
            return followUpResponse ?? await ExecutePlannedWorkflowAsync(followUpPlan!, followUpContext!, session);
        }

        var context = new ExecutionContextModel
        {
            ExecutionId = Guid.NewGuid().ToString()
        };

        var chatHistory = new ChatHistory
        {
            Messages = session.Messages.ToList()
        };

        var plan = await _plannerService.PlanAsync(resumedMessage, chatHistory);
        if (!plan.IsSuccess || plan.Steps.Count == 0)
        {
            return new ChatResponse
            {
                Status = "failed",
                Message = $"I couldn't create a plan for your request. {plan.Error ?? "Please try a different query."}",
                IsSuccess = false,
                Error = plan.Error,
                SessionId = session.SessionId,
                Context = context
            };
        }

        return await ExecutePlannedWorkflowAsync(plan, context, session);
    }

    private static bool TryCreateClarification(ChatRequest request, ChatSession session, QueryCompletenessResult completeness, out ChatResponse response)
    {
        response = default!;
        if (!string.Equals(completeness.Status, "needs_clarification", StringComparison.OrdinalIgnoreCase) || completeness.ClarificationRequests.Count == 0)
        {
            return false;
        }

        var clarification = completeness.ClarificationRequests[0];
        clarification.ResumeToken = session.SessionId ?? string.Empty;

        session.PendingAction = new PendingActionContext
        {
            ActionType = clarification.Slot,
            OriginalMessage = request.Message,
            RequestCategory = completeness.RequestCategory,
            ResolvedSlots = new Dictionary<string, object>(completeness.ResolvedSlots, StringComparer.OrdinalIgnoreCase),
            MissingSlots = [.. completeness.MissingSlots],
            Clarification = clarification,
            Metadata = BuildPendingMetadata(clarification, session)
        };

        response = new ChatResponse
        {
            Status = "needs_clarification",
            IsSuccess = false,
            Message = BuildClarificationMessage(clarification, completeness),
            Clarification = clarification,
            PendingActionRef = session.PendingAction.Id,
            SessionId = session.SessionId
        };
        return true;
    }

    private static ChatRequest CloneRequestWithMessage(ChatRequest request, string normalizedMessage)
    {
        return new ChatRequest
        {
            Message = normalizedMessage,
            SessionId = request.SessionId,
            RewriteFromTurnId = request.RewriteFromTurnId,
            PreferClarification = request.PreferClarification
        };
    }

    private static bool TryRewriteLatestTurn(ChatSession session, string? rewriteFromTurnId, out ChatResponse failureResponse)
    {
        failureResponse = default!;

        if (string.IsNullOrWhiteSpace(rewriteFromTurnId))
        {
            return true;
        }

        var latestTurn = session.Turns.LastOrDefault();
        if (latestTurn == null || !string.Equals(latestTurn.TurnId, rewriteFromTurnId, StringComparison.Ordinal))
        {
            failureResponse = new ChatResponse
            {
                Status = "failed",
                Message = "Only the latest turn can be edited and retried right now.",
                IsSuccess = false,
                Error = "Only the latest turn can be edited and retried right now."
            };
            return false;
        }

        session.Turns.RemoveAt(session.Turns.Count - 1);
        if (session.Messages.Count >= 2)
        {
            session.Messages.RemoveRange(session.Messages.Count - 2, 2);
        }

        var previousTurn = session.Turns.LastOrDefault();
        session.WorkMemory = CloneSessionWorkMemory(previousTurn?.WorkMemorySnapshot);
        session.PendingAction = ClonePendingAction(previousTurn?.PendingActionSnapshot);
        session.Metadata.TurnCount = session.Turns.Count;
        return true;
    }

    private static bool TryCreateClarificationForResume(ChatSession session, string originalMessage, QueryCompletenessResult completeness, out ChatResponse response)
    {
        response = default!;
        if (!string.Equals(completeness.Status, "needs_clarification", StringComparison.OrdinalIgnoreCase) || completeness.ClarificationRequests.Count == 0)
        {
            return false;
        }

        var clarification = completeness.ClarificationRequests[0];
        clarification.ResumeToken = session.SessionId ?? string.Empty;

        session.PendingAction = new PendingActionContext
        {
            ActionType = clarification.Slot,
            OriginalMessage = originalMessage,
            RequestCategory = completeness.RequestCategory,
            ResolvedSlots = new Dictionary<string, object>(completeness.ResolvedSlots, StringComparer.OrdinalIgnoreCase),
            MissingSlots = [.. completeness.MissingSlots],
            Clarification = clarification,
            Metadata = BuildPendingMetadata(clarification, session)
        };

        response = new ChatResponse
        {
            Status = "needs_clarification",
            IsSuccess = false,
            Message = BuildClarificationMessage(clarification, completeness),
            Clarification = clarification,
            PendingActionRef = session.PendingAction.Id,
            SessionId = session.SessionId
        };
        return true;
    }

    private static Dictionary<string, object> MergeResolvedSlots(PendingActionContext pending, string answer)
    {
        var resolvedSlots = new Dictionary<string, object>(pending.ResolvedSlots, StringComparer.OrdinalIgnoreCase);
        switch (pending.Clarification.Slot)
        {
            case "target":
                resolvedSlots["target_text"] = answer;
                break;
            case "time_range":
                resolvedSlots["time_range_text"] = answer;
                break;
            case "threshold_value":
                resolvedSlots["threshold_value"] = answer;
                break;
            case "schedule_time":
                resolvedSlots["schedule_time_text"] = answer;
                break;
            case "schedule_frequency":
                resolvedSlots["schedule_frequency_text"] = answer;
                break;
            case "schedule_target_ref":
                resolvedSlots["schedule_target_ref"] = ResolveSelectedOptionValue(answer, pending.Clarification.Options);
                break;
        }

        return resolvedSlots;
    }

    private static Dictionary<string, string> BuildPendingMetadata(ClarificationRequest clarification, ChatSession session)
    {
        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.Equals(clarification.Slot, "export_target", StringComparison.OrdinalIgnoreCase) && session.CurrentContext != null)
        {
            var stepIds = session.CurrentContext.StepResults
                .Where(static step => step.IsSuccess && step.Data != null)
                .Select(static step => step.StepId)
                .ToArray();

            if (stepIds.Length > 0)
            {
                metadata["stepIds"] = string.Join(",", stepIds);
            }
        }

        if (string.Equals(clarification.Slot, "schedule_target_ref", StringComparison.OrdinalIgnoreCase) && session.WorkMemory.RecentSchedulableWorkflows.Count > 0)
        {
            metadata["workflowIds"] = string.Join(",", session.WorkMemory.RecentSchedulableWorkflows.Select(static workflow => workflow.Id));
        }

        return metadata;
    }


    private async Task<ChatResponse> HandleScheduleRequestAsync(
        string message,
        ChatSession session,
        IntentGateResult intentGate,
        QueryCompletenessResult completeness)
    {
        var workflow = ResolveSchedulableWorkflow(message, session, intentGate, completeness);
        if (workflow == null)
        {
            return Failed("I couldn't determine which workflow should be scheduled.", session.SessionId);
        }

        if (!TryParseScheduleSpec(message, out var scheduleSpec))
        {
            return Failed("I couldn't determine a valid schedule from your message.", session.SessionId);
        }

        var task = await _schedulerService.CreateTaskAsync(new CreateTaskRequest
        {
            Name = workflow.Name,
            WorkflowQuery = workflow.Query,
            CronExpression = scheduleSpec.CronExpression
        });

        session.PendingAction = null;
        session.WorkMemory.LatestSchedulableWorkflowQuery = workflow.Query;
        session.WorkMemory.LatestSchedulableWorkflowName = workflow.Name;
        session.WorkMemory.RecentSchedulableWorkflows = session.WorkMemory.RecentSchedulableWorkflows
            .Where(existing => !string.Equals(existing.Query, workflow.Query, StringComparison.OrdinalIgnoreCase))
            .Prepend(workflow)
            .Take(5)
            .ToList();

        return new ChatResponse
        {
            Status = "completed",
            IsSuccess = true,
            SessionId = session.SessionId,
            ScheduledTask = task,
            ScheduledTaskSummary = _resultDeliveryService.BuildScheduledTaskSummary(task),
            Delivery = _resultDeliveryService.BuildDeliverySummary(
                plan: null,
                executionResult: new ExecutionResult
                {
                    ExecutionId = Guid.NewGuid().ToString(),
                    IsSuccess = true,
                    StartedAt = DateTime.UtcNow,
                    CompletedAt = DateTime.UtcNow
                },
                artifacts: [],
                scheduledTask: task),
            Message = $"Created scheduled task '{task.Name}'. It will run {scheduleSpec.DisplayText}. Reused workflow: {workflow.Query}"
        };
    }

    private static SchedulableWorkflowMemory? ResolveSchedulableWorkflow(
        string message,
        ChatSession session,
        IntentGateResult intentGate,
        QueryCompletenessResult completeness)
    {
        if (completeness.ResolvedSlots.TryGetValue("schedule_target_ref", out var workflowRefValue))
        {
            var workflowRef = workflowRefValue?.ToString();
            if (!string.IsNullOrWhiteSpace(workflowRef))
            {
                var matchedWorkflow = session.WorkMemory.RecentSchedulableWorkflows
                    .FirstOrDefault(workflow => string.Equals(workflow.Id, workflowRef, StringComparison.OrdinalIgnoreCase));
                if (matchedWorkflow != null)
                {
                    return matchedWorkflow;
                }
            }
        }

        if (ShouldReuseLatestSchedulableWorkflowForSchedule(message, session, intentGate))
        {
            return ResolveLatestSchedulableWorkflow(session);
        }

        if (intentGate.ContainsWeatherIntent || intentGate.AnalysisTypeHint != null || intentGate.RequestsChartArtifact || intentGate.RequestsExportArtifact || intentGate.RequestsReportArtifact)
        {
            var normalizedQuery = NormalizeWorkflowQueryForScheduling(message);
            return new SchedulableWorkflowMemory
            {
                Query = normalizedQuery,
                Name = BuildWorkflowName(normalizedQuery)
            };
        }

        if (session.WorkMemory.RecentSchedulableWorkflows.Count == 1)
        {
            return session.WorkMemory.RecentSchedulableWorkflows[0];
        }

        return null;
    }

    private static bool ShouldReuseLatestSchedulableWorkflowForSchedule(
        string message,
        ChatSession session,
        IntentGateResult intentGate)
    {
        if (!string.Equals(intentGate.RequestCategory, "schedule", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ResolveLatestSchedulableWorkflow(session) == null)
        {
            return false;
        }

        return ContainsCurrentResultReferenceForScheduling(message);
    }

    private static SchedulableWorkflowMemory? ResolveLatestSchedulableWorkflow(ChatSession session)
    {
        if (session.WorkMemory.RecentSchedulableWorkflows.Count > 0)
        {
            return session.WorkMemory.RecentSchedulableWorkflows[0];
        }

        if (string.IsNullOrWhiteSpace(session.WorkMemory.LatestSchedulableWorkflowQuery))
        {
            return null;
        }

        return new SchedulableWorkflowMemory
        {
            Query = session.WorkMemory.LatestSchedulableWorkflowQuery,
            Name = string.IsNullOrWhiteSpace(session.WorkMemory.LatestSchedulableWorkflowName)
                ? BuildWorkflowName(session.WorkMemory.LatestSchedulableWorkflowQuery)
                : session.WorkMemory.LatestSchedulableWorkflowName
        };
    }

    private static bool ContainsCurrentResultReferenceForScheduling(string message)
    {
        return message.Contains("当前结果", StringComparison.OrdinalIgnoreCase)
            || message.Contains("当前视图", StringComparison.OrdinalIgnoreCase)
            || message.Contains("刚才", StringComparison.OrdinalIgnoreCase)
            || message.Contains("这份结果", StringComparison.OrdinalIgnoreCase)
            || message.Contains("这个结果", StringComparison.OrdinalIgnoreCase)
            || message.Contains("latest result", StringComparison.OrdinalIgnoreCase)
            || message.Contains("current result", StringComparison.OrdinalIgnoreCase)
            || message.Contains("this result", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeWorkflowQueryForScheduling(string message)
    {
        var normalized = message;
        normalized = Regex.Replace(normalized, @"[，,\s]*(并)?(设置成|设成|变成|保存成)(一个)?(定时)?任务", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*(并)?创建(一个)?(定时)?任务", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*(以后)?工作日(早上|上午|中午|下午|晚上|凌晨|晚|早)?\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?(执行|运行|提醒|自动执行|自动运行|自动查询|自动查|自动做|自动发我|发我|重复执行|都这样做|这样做(一次)?)", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*(以后)?(每周)?[一二三四五](到|至)周?[一二三四五](早上|上午|中午|下午|晚上|凌晨|晚|早)?\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?(执行|运行|提醒|自动执行|自动运行|自动查询|自动查|自动做|自动发我|发我|重复执行|都这样做|这样做(一次)?)", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*(以后)?每天(早上|上午|中午|下午|晚上|凌晨)?\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?(执行|运行|提醒|自动执行|自动运行|自动查询|自动查|自动做|自动发我|发我|重复执行|都这样做|这样做(一次)?)", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*(以后)?每周[一二三四五六日天](早上|上午|中午|下午|晚上|凌晨)?\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?(执行|运行|提醒|自动执行|自动运行|自动查询|自动查|自动做|自动发我|发我|重复执行|都这样做|这样做(一次)?)", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*以后(早上|上午|中午|下午|晚上|凌晨|晚|早)\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?(自动执行|自动运行|自动查询|自动查|提醒|执行|运行|重复执行)", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,]?以后每周[一二三四五六日天](早上|上午|中午|下午|晚上|凌晨)?\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?都?这样做(一次)?", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,]?以后每天(早上|上午|中午|下午|晚上|凌晨)?\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?都?这样做(一次)?", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*以后每天帮我跑一次", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*以后每天帮我跑", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*(以后)?(工作日|(?:每周)?[一二三四五](到|至)周?[一二三四五])\s*(早上|上午|中午|下午|晚上|凌晨|晚|早)?\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?自动发我", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*(以后)?(工作日|(?:每周)?[一二三四五](到|至)周?[一二三四五])\s*(早上|上午|中午|下午|晚上|凌晨|晚|早)?\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?发我", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,\s]*(早上|上午|中午|下午|晚上|凌晨|晚|早)\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?重复执行", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,]?每周[一二三四五六日天](早上|上午|中午|下午|晚上|凌晨)?\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,]?每天(早上|上午|中午|下午|晚上|凌晨)?\s*\d{1,2}([:：]\d{1,2})?\s*(点|时)?", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,]?以后这样做", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,]?这样做(一次)?", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,]?提醒我", string.Empty);
        normalized = Regex.Replace(normalized, @"[，,]?定时执行", string.Empty);
        normalized = Regex.Replace(normalized, @"\s+", " ").Trim('，', ',', '。', ' ');
        return string.IsNullOrWhiteSpace(normalized) ? message : normalized;
    }

    private static string BuildWorkflowName(string workflowQuery)
    {
        var compact = workflowQuery.Length > 24 ? workflowQuery[..24] : workflowQuery;
        return $"Chat Workflow - {compact}";
    }

    private static bool TryParseScheduleSpec(string message, out ScheduleSpec scheduleSpec)
    {
        scheduleSpec = default!;
        if (TryParseWorkdaySchedule(message, out scheduleSpec))
        {
            return true;
        }

        if (TryParseWeeklySchedule(message, out scheduleSpec))
        {
            return true;
        }

        if (TryParseDailySchedule(message, out scheduleSpec))
        {
            return true;
        }

        return false;
    }

    private static bool TryParseWorkdaySchedule(string message, out ScheduleSpec scheduleSpec)
    {
        scheduleSpec = default!;
        var match = Regex.Match(message, @"工作日|(?:每周)?([一二三四五])(?:到|至)周?([一二三四五])");
        if (!match.Success)
        {
            return false;
        }

        var scheduleSegment = message[match.Index..];
        if (!TryParseTimeOfDay(scheduleSegment, out var hour, out var minute))
        {
            return false;
        }

        scheduleSpec = new ScheduleSpec($"0 {minute} {hour} ? * MON-FRI", $"every workday at {hour:00}:{minute:00}");
        return true;
    }

    private static bool TryParseWeeklySchedule(string message, out ScheduleSpec scheduleSpec)
    {
        scheduleSpec = default!;
        var match = Regex.Match(message, @"每周([一二三四五六日天])");
        if (!match.Success)
        {
            return false;
        }

        var scheduleSegment = message[match.Index..];
        if (!TryParseTimeOfDay(scheduleSegment, out var hour, out var minute))
        {
            return false;
        }

        var byDay = match.Groups[1].Value switch
        {
            "一" => "MON",
            "二" => "TUE",
            "三" => "WED",
            "四" => "THU",
            "五" => "FRI",
            "六" => "SAT",
            "日" or "天" => "SUN",
            _ => string.Empty
        };

        if (string.IsNullOrWhiteSpace(byDay))
        {
            return false;
        }

        scheduleSpec = new ScheduleSpec($"0 {minute} {hour} ? * {byDay}", $"every week on {match.Groups[1].Value} at {hour:00}:{minute:00}");
        return true;
    }

    private static bool TryParseDailySchedule(string message, out ScheduleSpec scheduleSpec)
    {
        scheduleSpec = default!;
        var match = Regex.Match(message, @"每天");
        if (!match.Success)
        {
            match = Regex.Match(message, @"以后\s*(早上|上午|中午|下午|晚上|凌晨|晚|早)\s*\d{1,2}(?:[:：]\d{1,2})?\s*(点|时)?\s*(自动执行|自动运行|自动查询|自动查|提醒|执行|运行|重复执行)");
        }

        if (!match.Success)
        {
            return false;
        }

        var scheduleSegment = message[match.Index..];
        if (!TryParseTimeOfDay(scheduleSegment, out var hour, out var minute))
        {
            return false;
        }

        scheduleSpec = new ScheduleSpec($"0 {minute} {hour} * * ?", $"every day at {hour:00}:{minute:00}");
        return true;
    }

    private static bool TryParseTimeOfDay(string message, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        var match = Regex.Match(message, @"(早上|上午|中午|下午|晚上|凌晨|晚|早)?\s*(\d{1,2})(?:[:：](\d{1,2}))?\s*(点|时)?");
        if (!match.Success)
        {
            return false;
        }

        hour = int.Parse(match.Groups[2].Value);
        minute = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0;
        var period = match.Groups[1].Value;

        if ((period is "下午" or "晚上" or "晚") && hour < 12)
        {
            hour += 12;
        }
        else if ((period is "早上" or "早") && hour == 12)
        {
            hour = 0;
        }
        else if (period == "中午" && hour < 11)
        {
            hour += 12;
        }
        else if (period == "凌晨" && hour == 12)
        {
            hour = 0;
        }

        return hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
    }

    private static string ResolveSelectedOptionValue(string message, IReadOnlyCollection<ClarificationOption> options)
    {
        foreach (var option in options)
        {
            if (message.Contains(option.Label, StringComparison.OrdinalIgnoreCase))
            {
                return option.Value;
            }
        }

        return options.Count == 1 ? options.First().Value : message;
    }
    private bool TryBuildFollowUpPlan(
        string message,
        ChatSession session,
        IntentGateResult intentGate,
        out PlanningResult? plan,
        out ExecutionContextModel? context,
        out ChatResponse? response)
    {
        plan = null;
        context = null;
        response = null;

        if (!intentGate.IsFollowUpCandidate)
        {
            return false;
        }

        if (session.CurrentContext == null || session.CurrentContext.StepResults.Count == 0)
        {
            response = Failed("No reusable result is available from earlier messages.", session.SessionId);
            return true;
        }

        var hasLatestGroup = session.WorkMemory.LatestResultStepIds.Count > 0;
        var candidateStepIds = hasLatestGroup
            ? session.WorkMemory.LatestResultStepIds
            : session.CurrentContext.StepResults
                .Where(static step => step.IsSuccess && step.Data != null)
                .Select(static step => step.StepId)
                .ToList();

        if (candidateStepIds.Count == 0)
        {
            response = Failed("No reusable result is available from earlier messages.", session.SessionId);
            return true;
        }

        var selectedIds = hasLatestGroup || intentGate.RequestCategory is "chart" or "report"
            ? candidateStepIds
            : candidateStepIds.Count == 1 ? candidateStepIds : [candidateStepIds.Last()];
        context = FilterContext(session.CurrentContext, selectedIds);
        plan = CreateFollowUpPlan(message, intentGate, context, session);
        return true;
    }

    private static bool TryBuildWeatherFollowUpPlan(
        string message,
        ChatSession session,
        IntentGateResult intentGate,
        out PlanningResult? plan,
        out ExecutionContextModel? context)
    {
        plan = null;
        context = null;

        var latestWeather = session.WorkMemory.LatestWeatherContext;
        if (latestWeather == null
            || intentGate.RequestsChartArtifact
            || intentGate.RequestsExportArtifact
            || intentGate.RequestsReportArtifact)
        {
            return false;
        }

        if (TryCreateWeatherProcessingFollowUpTask(message, intentGate, latestWeather, out var processingTask))
        {
            plan = new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = message,
                Reasoning = "Reuse the latest weather context for a processing follow-up query.",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = BuildWeatherProcessingFollowUpDescription(latestWeather, processingTask.Processing),
                        PluginName = "WeatherPlugin",
                        Parameters = WeatherTaskRequestFactory.ToParameterDictionary(processingTask)
                    }
                ]
            };

            context = new ExecutionContextModel
            {
                ExecutionId = Guid.NewGuid().ToString()
            };
            return true;
        }

        if (TryCreateWeatherUnitFollowUpTask(message, latestWeather, out var unitFollowUpTask))
        {
            plan = new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = message,
                Reasoning = "Reuse the latest weather context for a unit-conversion follow-up query.",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = BuildWeatherFollowUpDescription(latestWeather, unitFollowUpTask.Elements),
                        PluginName = "WeatherPlugin",
                        Parameters = WeatherTaskRequestFactory.ToParameterDictionary(unitFollowUpTask)
                    }
                ]
            };

            context = new ExecutionContextModel
            {
                ExecutionId = Guid.NewGuid().ToString()
            };
            return true;
        }

        if (!string.Equals(intentGate.RequestCategory, "weather_query", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!LooksLikeWeatherShortFollowUp(message, intentGate)
            || HasExplicitWeatherFollowUpTarget(message)
            || HasExplicitWeatherFollowUpTimeRange(message))
        {
            return false;
        }

        var elements = ResolveWeatherFollowUpElements(message, intentGate, latestWeather);
        if (elements.Count == 0)
        {
            return false;
        }

        var task = new WeatherTaskRequest
        {
            Target = new WeatherTaskTarget
            {
                City = latestWeather.City,
                LocationName = latestWeather.LocationName,
                Latitude = latestWeather.Latitude,
                Longitude = latestWeather.Longitude
            },
            TimeRange = new WeatherTaskTimeRange
            {
                StartTime = latestWeather.StartTime,
                EndTime = latestWeather.EndTime,
                TimeZone = latestWeather.TimeZone,
                Mode = "explicit_range"
            },
            QueryMode = latestWeather.QueryMode,
            Granularity = latestWeather.Granularity,
            Elements = elements,
            Days = latestWeather.Days
        };

        plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = message,
            Reasoning = "Reuse the latest weather context for a short follow-up query.",
            Steps =
            [
                new ExecutionStep
                {
                    Order = 1,
                    Description = BuildWeatherFollowUpDescription(latestWeather, elements),
                    PluginName = "WeatherPlugin",
                    Parameters = WeatherTaskRequestFactory.ToParameterDictionary(task)
                }
            ]
        };

        context = new ExecutionContextModel
        {
            ExecutionId = Guid.NewGuid().ToString()
        };
        return true;
    }

    private static bool TryBuildRegionalWeatherFollowUpPlan(
        string message,
        ChatSession session,
        IntentGateResult intentGate,
        out PlanningResult? plan,
        out ExecutionContextModel? context)
    {
        plan = null;
        context = null;

        var latestRegional = session.WorkMemory.LatestRegionalWeatherContext;
        if (latestRegional == null
            || (intentGate.RequestsChartArtifact
                && !ShouldPrioritizeRegionalContextReuseOverChartIntent(message, latestRegional.Region))
            || intentGate.RequestsExportArtifact
            || intentGate.RequestsReportArtifact
            || HasExplicitRegionalFollowUpTimeRange(message)
            || HasExplicitRegionalFollowUpTarget(message, latestRegional.Region))
        {
            return false;
        }

        if (!ShouldReuseLatestRegionalContext(message, session, latestRegional))
        {
            return false;
        }

        var deliveryMode = ResolveRegionalFollowUpMode(message, latestRegional);
        var elements = ResolveFollowUpElements(message, intentGate, latestRegional.Elements);
        if (elements.Count == 0)
        {
            return false;
        }

        var task = CreateRegionalContextTask(latestRegional, elements, deliveryMode, message);
        plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = message,
            Reasoning = "Reuse the latest regional weather context for a regional follow-up query.",
            Steps =
            [
                new ExecutionStep
                {
                    Order = 1,
                    Description = BuildRegionalFollowUpDescription(task),
                    PluginName = "RegionalWeatherPlugin",
                    Parameters = RegionalWeatherTaskRequestFactory.ToParameterDictionary(task)
                }
            ]
        };

        context = new ExecutionContextModel
        {
            ExecutionId = Guid.NewGuid().ToString()
        };
        return true;
    }

    private static bool TryCreateWeatherProcessingFollowUpTask(
        string message,
        IntentGateResult intentGate,
        LatestWeatherContextMemory latestWeather,
        out WeatherTaskRequest task)
    {
        task = null!;
        var processing = WeatherTaskRequestFactory.InferProcessingOptions(message);
        if (!ShouldReuseLatestWeatherContextForProcessingFollowUp(message, processing))
        {
            return false;
        }

        var elements = ResolveWeatherFollowUpElements(message, intentGate, latestWeather);
        if (elements.Count == 0)
        {
            return false;
        }

        task = CreateWeatherContextTask(latestWeather, elements);
        task.Processing = CloneProcessingOptions(processing);
        task.Granularity = ResolveProcessingGranularity(processing.Mode, latestWeather.QueryMode);
        return true;
    }

    private static bool TryCreateWeatherUnitFollowUpTask(
        string message,
        LatestWeatherContextMemory latestWeather,
        out WeatherTaskRequest task)
    {
        task = null!;
        if (HasExplicitWeatherFollowUpTarget(message) || HasExplicitWeatherFollowUpTimeRange(message))
        {
            return false;
        }

        var inferredPreferences = WeatherTaskRequestFactory.InferUnitPreferences(message, latestWeather.Elements, latestWeather.UnitPreferences);
        if (inferredPreferences.PreferredUnitByElement.Count == 0)
        {
            return false;
        }

        task = CreateWeatherContextTask(latestWeather, latestWeather.Elements);
        task.UnitPreferences = inferredPreferences;
        return true;
    }

    private static PlanningResult CreateFollowUpPlan(
        string message,
        IntentGateResult intentGate,
        ExecutionContextModel context,
        ChatSession session)
    {
        return intentGate.RequestCategory switch
        {
            "export" => CreateFollowUpExportPlan(message, intentGate.ExportTargetHint, session),
            "chart" => CreateFollowUpChartPlan(message, intentGate, context, session),
            "report" => CreateFollowUpReportPlan(message, intentGate, context, session),
            _ => CreateFollowUpReportPlan(message, intentGate, context, session)
        };
    }

    private static bool LooksLikeWeatherShortFollowUp(string message, IntentGateResult intentGate)
    {
        var query = message.Trim();
        if (query.Length == 0 || query.Length > 24)
        {
            return false;
        }

        if (ContainsAny(query, "湿度", "风速", "风力", "降水", "降雨", "雨量", "温度", "气温", "体感", "体感温度", "气压", "露点", "热指数", "风寒", "能见度", "紫外线", "uv", "云量", "云层", "云覆盖", "空气质量", "aqi", "花粉", "蒸散", "蒸散量", "et0"))
        {
            return true;
        }

        return intentGate.ContainsWeatherIntent
            && ContainsAny(query, "再", "那", "还", "也", "顺便", "看看", "查一下", "查查");
    }

    private static bool ShouldReuseLatestWeatherContextForProcessingFollowUp(
        string message,
        WeatherTaskProcessingOptions processing)
    {
        if (string.IsNullOrWhiteSpace(processing.Mode)
            || string.Equals(processing.Mode, "raw", StringComparison.OrdinalIgnoreCase)
            || HasExplicitWeatherFollowUpTimeRange(message))
        {
            return false;
        }

        var query = message.Trim();
        if (query.Length <= 24 && !HasExplicitWeatherFollowUpTarget(message))
        {
            return true;
        }

        return ContainsAny(
            query,
            "当前结果",
            "当前视图",
            "刚才",
            "这份结果",
            "这个结果",
            "继续整理",
            "重新整理",
            "current result",
            "latest result",
            "this result");
    }

    private static List<string> ResolveWeatherFollowUpElements(
        string message,
        IntentGateResult intentGate,
        LatestWeatherContextMemory latestWeather)
    {
        return ResolveFollowUpElements(message, intentGate, latestWeather.Elements);
    }

    private static List<string> ResolveFollowUpElements(
        string message,
        IntentGateResult intentGate,
        IReadOnlyCollection<string> fallbackElements)
    {
        var elements = new List<string>();
        if (ContainsAny(message, "体感", "体感温度"))
        {
            elements.Add("apparent_temperature");
        }
        else if (ContainsAny(message, "露点"))
        {
            elements.Add("dew_point");
        }
        else if (ContainsAny(message, "热指数"))
        {
            elements.Add("heat_index");
        }
        else if (ContainsAny(message, "风寒"))
        {
            elements.Add("wind_chill");
        }
        else if (ContainsAny(message, "能见度"))
        {
            elements.Add("visibility");
        }
        else if (ContainsAny(message, "紫外线", "uv"))
        {
            elements.Add("uv_index");
        }
        else if (ContainsAny(message, "云量", "云层", "云覆盖"))
        {
            elements.Add("cloud_cover");
        }
        else if (ContainsAny(message, "空气质量", "aqi"))
        {
            elements.Add("air_quality");
        }
        else if (ContainsAny(message, "花粉"))
        {
            elements.Add("pollen");
        }
        else if (ContainsAny(message, "蒸散", "蒸散量", "et0"))
        {
            elements.Add("evapotranspiration");
        }
        else if (!string.IsNullOrWhiteSpace(intentGate.AnalysisElementHint))
        {
            elements.Add(intentGate.AnalysisElementHint);
        }

        if (elements.Count == 0 && fallbackElements.Count > 0)
        {
            elements.AddRange(fallbackElements.Take(1));
        }

        return elements
            .Where(static element => !string.IsNullOrWhiteSpace(element))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool HasExplicitWeatherFollowUpTarget(string message)
    {
        return LocationCatalog.FindMentions(message).Count > 0
            || Regex.IsMatch(message, @"(?:东经|西经|北纬|南纬|经度|纬度|longitude|latitude|坐标)", RegexOptions.IgnoreCase)
            || Regex.IsMatch(message, @"-?\d+(?:\.\d+)?\s*[,，]\s*-?\d+(?:\.\d+)?");
    }

    private static bool HasExplicitWeatherFollowUpTimeRange(string message)
    {
        return Regex.IsMatch(
            message,
            @"今天|今日|明天|明日|后天|昨天|昨日|上周|下周|未来|预报|最近\d+天|\d{4}年\d{1,2}月\d{1,2}日|\d{1,2}月\d{1,2}日|\d{1,2}日",
            RegexOptions.IgnoreCase);
    }

    private static bool HasExplicitRegionalFollowUpTimeRange(string message) => HasExplicitWeatherFollowUpTimeRange(message);

    private static bool HasExplicitRegionalFollowUpTarget(string message)
    {
        return HasExplicitRegionalFollowUpTarget(message, currentRegion: null);
    }

    private static bool HasExplicitRegionalFollowUpTarget(string message, RegionSelector? currentRegion)
    {
        if (TryExtractFocusedRegionalMemberToken(message, currentRegion, out _))
        {
            return false;
        }

        if (ContainsAny(
                message,
                "当前区域结果",
                "该区域结果",
                "这个区域结果",
                "current regional result",
                "this regional result"))
        {
            return false;
        }

        if (TryExtractRegionPack(message, out _) || TryExtractBoundingBox(message, out _))
        {
            return true;
        }

        if (ContainsAny(message, "polygon", "多边形"))
        {
            return true;
        }

        var regionName = ExtractAdministrativeRegionName(message);
        if (!string.IsNullOrWhiteSpace(regionName)
            && currentRegion != null
            && TryMatchRegionMember(currentRegion, regionName!, out _))
        {
            return false;
        }

        return !string.IsNullOrWhiteSpace(regionName)
            && !IsGenericRegionalReference(regionName!);
    }

    private static string BuildWeatherFollowUpDescription(LatestWeatherContextMemory latestWeather, IReadOnlyCollection<string> elements)
    {
        var location = latestWeather.LocationName ?? latestWeather.City ?? "the latest weather target";
        var elementLabel = elements.FirstOrDefault() switch
        {
            "humidity" => "humidity",
            "wind_speed" => "wind speed",
            "precipitation" => "precipitation",
            "pressure" => "pressure",
            "apparent_temperature" => "apparent temperature",
            "dew_point" => "dew point",
            "heat_index" => "heat index",
            "wind_chill" => "wind chill",
            "visibility" => "visibility",
            "uv_index" => "UV index",
            "cloud_cover" => "cloud cover",
            "air_quality" => "air quality",
            "pollen" => "pollen",
            "evapotranspiration" => "evapotranspiration",
            _ => "weather conditions"
        };

        return $"Query {location} {elementLabel} using the latest weather context";
    }

    private static string BuildRegionalFollowUpDescription(RegionalWeatherTaskRequest task)
    {
        var regionLabel = task.Region.Name
            ?? task.Region.RegionPackCode
            ?? task.Region.RegionType;
        var modeLabel = task.DeliveryMode switch
        {
            "regional_ranking" => "regional ranking",
            "regional_timeseries" => "regional time series",
            "regional_snapshot" => "regional snapshot",
            _ => "regional summary"
        };
        var elementLabel = task.Elements.FirstOrDefault() ?? "weather";
        var focusSuffix = string.IsNullOrWhiteSpace(task.Processing.FocusedMemberName)
            ? string.Empty
            : $" focused on {task.Processing.FocusedMemberName}";
        return $"Query {regionLabel} {modeLabel} for {elementLabel}{focusSuffix} using the latest regional context";
    }

    private static string BuildWeatherProcessingFollowUpDescription(
        LatestWeatherContextMemory latestWeather,
        WeatherTaskProcessingOptions processing)
    {
        var location = latestWeather.LocationName ?? latestWeather.City ?? "the latest weather target";
        var processingLabel = processing.Mode switch
        {
            "aggregate_daily" => string.Equals(processing.RequestedAggregation, "sum", StringComparison.OrdinalIgnoreCase)
                ? "daily totals"
                : "daily averages",
            "aggregate_weekly" => string.Equals(processing.RequestedAggregation, "sum", StringComparison.OrdinalIgnoreCase)
                ? "weekly totals"
                : "weekly averages",
            "fixed_time_slice" when !string.IsNullOrWhiteSpace(processing.FixedTimeSlice) => $"a daily {processing.FixedTimeSlice} slice",
            "fixed_time_slice" => "a fixed-time daily slice",
            _ => "the requested processing view"
        };

        return $"Rebuild {location} weather result using {processingLabel} from the latest weather context";
    }

    private static PlanningResult CreateFollowUpExportPlan(string message, string? exportTargetHint, ChatSession session)
    {
        var format = message.Contains("json", StringComparison.OrdinalIgnoreCase) ? "json" : "csv";
        var latestRegional = session.WorkMemory.LatestRegionalWeatherContext;
        var latestWeather = session.WorkMemory.LatestWeatherContext;
        if (latestRegional != null && ShouldPreferRegionalExport(session))
        {
            var task = CreateExportRegionalTask(latestRegional);
            return new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = message,
                Reasoning = "Follow-up export plan that reuses the latest regional weather query and applies the current delivery semantics before export.",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = "Rebuild the latest regional result using the current delivery semantics",
                        PluginName = "RegionalWeatherPlugin",
                        Parameters = RegionalWeatherTaskRequestFactory.ToParameterDictionary(task)
                    },
                    new ExecutionStep
                    {
                        Order = 2,
                        Description = "Export the rebuilt regional result to a file",
                        PluginName = "ExportPlugin",
                        Parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["format"] = format,
                            ["exportTarget"] = ResolveRegionalExportTarget(latestRegional)
                        }
                    }
                ]
            };
        }

        if (latestWeather != null && ShouldRebuildWeatherResultForExport(latestWeather))
        {
            var task = CreateExportWeatherTask(latestWeather);
            return new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = message,
                Reasoning = "Follow-up export plan that reuses the latest weather query and applies the current delivery semantics before export.",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = "Rebuild the latest weather result using the current delivery semantics",
                        PluginName = "WeatherPlugin",
                        Parameters = WeatherTaskRequestFactory.ToParameterDictionary(task)
                    },
                    new ExecutionStep
                    {
                        Order = 2,
                        Description = "Export the rebuilt weather result to a file",
                        PluginName = "ExportPlugin",
                        Parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["format"] = format,
                            ["exportTarget"] = ResolveWeatherExportTarget(latestWeather)
                        }
                    }
                ]
            };
        }

        return new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = message,
            Reasoning = "Follow-up export plan based on the latest successful result set",
            Steps =
            [
                new ExecutionStep
                {
                    Order = 1,
                    Description = "瀵煎嚭涓婁竴杞粨鏋滀负琛ㄦ牸鏂囦欢",
                    PluginName = "ExportPlugin",
                    Parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["format"] = format,
                        ["exportTarget"] = exportTargetHint ?? "raw_hourly_weather"
                    }
                }
            ]
        };
    }

    private static bool ShouldRebuildWeatherResultForExport(LatestWeatherContextMemory latestWeather)
    {
        return latestWeather.AppliedTransformations.Count > 0 ||
               latestWeather.EffectiveGranularity is "daily" or "weekly" or "fixed_time_slice";
    }

    private static bool ShouldPreferRegionalExport(ChatSession session)
    {
        var latestSuccessfulData = session.CurrentContext?.StepResults
            .Where(static step => step.IsSuccess && step.Data != null)
            .Select(static step => step.Data)
            .LastOrDefault();

        return latestSuccessfulData is RegionalWeatherQueryResult;
    }

    private static WeatherTaskRequest CreateExportWeatherTask(LatestWeatherContextMemory latestWeather)
    {
        var task = CreateWeatherContextTask(latestWeather);
        ApplyStoredDeliverySemantics(task, latestWeather);
        return task;
    }

    private static RegionalWeatherTaskRequest CreateExportRegionalTask(LatestRegionalWeatherContextMemory latestRegional)
    {
        var region = CloneRegionSelector(latestRegional.Region);
        region.Metadata.Remove("focusedMemberName");
        region.Metadata.Remove("focusedMemberCode");

        if (!string.IsNullOrWhiteSpace(latestRegional.FocusedMemberName))
        {
            region.Metadata["focusedMemberName"] = latestRegional.FocusedMemberName!;
        }

        if (!string.IsNullOrWhiteSpace(latestRegional.FocusedMemberCode))
        {
            region.Metadata["focusedMemberCode"] = latestRegional.FocusedMemberCode!;
        }

        return new RegionalWeatherTaskRequest
        {
            Region = region,
            TimeRange = new WeatherTaskTimeRange
            {
                StartTime = latestRegional.StartTime,
                EndTime = latestRegional.EndTime,
                TimeZone = latestRegional.TimeZone,
                Mode = "explicit_range"
            },
            QueryMode = latestRegional.QueryMode,
            Granularity = latestRegional.Granularity,
            DeliveryMode = latestRegional.DeliveryMode,
            Elements = latestRegional.Elements.ToList(),
            Processing = new RegionalWeatherProcessingOptions
            {
                Mode = string.IsNullOrWhiteSpace(latestRegional.ProcessingMode)
                    ? latestRegional.DeliveryMode
                    : latestRegional.ProcessingMode,
                IncludeSubregions = latestRegional.IncludeSubregions,
                RankingTopN = latestRegional.RankingTopN,
                SnapshotTime = latestRegional.SnapshotTime,
                FocusedMemberName = latestRegional.FocusedMemberName,
                FocusedMemberCode = latestRegional.FocusedMemberCode
            },
            UnitPreferences = CloneUnitPreferences(latestRegional.UnitPreferences),
            Days = latestRegional.Days
        };
    }

    private static WeatherTaskRequest CreateWeatherContextTask(
        LatestWeatherContextMemory latestWeather,
        IReadOnlyCollection<string>? elements = null)
    {
        return new WeatherTaskRequest
        {
            Target = new WeatherTaskTarget
            {
                City = latestWeather.City,
                LocationName = latestWeather.LocationName,
                Latitude = latestWeather.Latitude,
                Longitude = latestWeather.Longitude
            },
            TimeRange = new WeatherTaskTimeRange
            {
                StartTime = latestWeather.StartTime,
                EndTime = latestWeather.EndTime,
                TimeZone = latestWeather.TimeZone,
                Mode = "explicit_range"
            },
            QueryMode = latestWeather.QueryMode,
            Granularity = latestWeather.Granularity,
            Elements = (elements?.Count > 0 ? elements : latestWeather.Elements).ToList(),
            UnitPreferences = CloneUnitPreferences(latestWeather.UnitPreferences),
            Days = latestWeather.Days
        };
    }

    private static RegionalWeatherTaskRequest CreateRegionalContextTask(
        LatestRegionalWeatherContextMemory latestRegional,
        IReadOnlyCollection<string> elements,
        string deliveryMode,
        string message)
    {
        int? rankingTopN = deliveryMode == "regional_ranking"
            ? TryExtractTopN(message, out var extractedTopN) ? extractedTopN : latestRegional.RankingTopN ?? 10
            : null;
        var snapshotTime = deliveryMode == "regional_snapshot"
            ? TryExtractSnapshotTime(message) ?? latestRegional.SnapshotTime
            : null;
        var clearFocusedMember = IsRegionalFocusResetRequest(message);
        RegionMember? focusedMember = null;
        var hasFocusedMemberDirective = !clearFocusedMember
            && TryResolveFocusedRegionalMember(message, latestRegional.Region, out focusedMember);
        var focusedMemberName = clearFocusedMember
            ? null
            : hasFocusedMemberDirective ? focusedMember?.Name : latestRegional.FocusedMemberName;
        var focusedMemberCode = clearFocusedMember
            ? null
            : hasFocusedMemberDirective ? focusedMember?.Code : latestRegional.FocusedMemberCode;
        var region = CloneRegionSelector(latestRegional.Region);

        region.Metadata.Remove("focusedMemberName");
        region.Metadata.Remove("focusedMemberCode");

        if (!string.IsNullOrWhiteSpace(focusedMemberName))
        {
            region.Metadata["focusedMemberName"] = focusedMemberName!;
        }

        if (!string.IsNullOrWhiteSpace(focusedMemberCode))
        {
            region.Metadata["focusedMemberCode"] = focusedMemberCode!;
        }

        return new RegionalWeatherTaskRequest
        {
            Region = region,
            TimeRange = new WeatherTaskTimeRange
            {
                StartTime = latestRegional.StartTime,
                EndTime = latestRegional.EndTime,
                TimeZone = latestRegional.TimeZone,
                Mode = "explicit_range"
            },
            QueryMode = latestRegional.QueryMode,
            Granularity = latestRegional.Granularity,
            DeliveryMode = deliveryMode,
            Elements = elements.ToList(),
            Processing = new RegionalWeatherProcessingOptions
            {
                Mode = deliveryMode,
                IncludeSubregions = deliveryMode == "regional_ranking" || latestRegional.IncludeSubregions,
                RankingTopN = rankingTopN,
                SnapshotTime = snapshotTime,
                FocusedMemberName = focusedMemberName,
                FocusedMemberCode = focusedMemberCode
            },
            UnitPreferences = CloneUnitPreferences(latestRegional.UnitPreferences),
            Days = latestRegional.Days
        };
    }

    private static WeatherTaskProcessingOptions CloneProcessingOptions(WeatherTaskProcessingOptions processing)
    {
        return new WeatherTaskProcessingOptions
        {
            Mode = processing.Mode,
            FixedTimeSlice = processing.FixedTimeSlice,
            RequestedAggregation = processing.RequestedAggregation
        };
    }

    private static string ResolveProcessingGranularity(string processingMode, string queryMode)
    {
        return processingMode switch
        {
            "aggregate_daily" => "daily",
            "aggregate_weekly" => "weekly",
            "fixed_time_slice" => "hourly",
            _ => queryMode.Equals("realtime", StringComparison.OrdinalIgnoreCase) ? "hourly" : "hourly"
        };
    }

    private static bool ShouldReuseLatestRegionalContext(
        string message,
        ChatSession session,
        LatestRegionalWeatherContextMemory latestRegional)
    {
        var query = message.Trim();
        if (query.Length == 0)
        {
            return false;
        }

        if (ContainsKnownRegionalMemberMention(query, latestRegional.Region))
        {
            return true;
        }

        if (IsRegionalFocusResetRequest(query) || ContainsRegionalViewPreservationCue(query))
        {
            return true;
        }

        if (ContainsRegionalFollowUpCue(query))
        {
            return true;
        }

        if (query.Length <= 24 && session.WorkMemory.LatestWeatherContext == null)
        {
            return true;
        }

        return string.Equals(latestRegional.DeliveryMode, "regional_summary", StringComparison.OrdinalIgnoreCase)
            && query.Length <= 16
            && !string.IsNullOrWhiteSpace(latestRegional.Region.Name);
    }

    private static bool ContainsRegionalFollowUpCue(string message)
    {
        return ContainsAny(
            message,
            "区域",
            "regional",
            "focus",
            "focused",
            "inspect",
            "聚焦",
            "只看",
            "查看成员",
            "行政区",
            "administrative",
            "子区域",
            "subregion",
            "排行",
            "排名",
            "ranking",
            "rank",
            "时间序列",
            "time series",
            "timeseries",
            "趋势",
            "trend",
            "概况",
            "overview",
            "summary",
            "快照",
            "snapshot",
            "网格",
            "grid",
            "格点",
            "分布",
            "distribution",
            "当前结果",
            "current result",
            "当前区域",
            "current region",
            "这个区域",
            "this region",
            "这份结果",
            "刚才",
            "just now");
    }

    private static void ApplyStoredDeliverySemantics(WeatherTaskRequest task, LatestWeatherContextMemory latestWeather)
    {
        var fixedTimeSlice = latestWeather.AppliedTransformations
            .FirstOrDefault(static transformation => transformation.StartsWith("fixed_time_slice:", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(fixedTimeSlice))
        {
            task.Processing = new WeatherTaskProcessingOptions
            {
                Mode = "fixed_time_slice",
                FixedTimeSlice = fixedTimeSlice["fixed_time_slice:".Length..]
            };
            task.Granularity = "hourly";
            return;
        }

        var weeklyTransformation = latestWeather.AppliedTransformations
            .FirstOrDefault(static transformation =>
                transformation.StartsWith("resample_weekly", StringComparison.OrdinalIgnoreCase) ||
                transformation.StartsWith("aggregate_weekly", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(weeklyTransformation) || latestWeather.EffectiveGranularity.Equals("weekly", StringComparison.OrdinalIgnoreCase))
        {
            task.Processing = new WeatherTaskProcessingOptions
            {
                Mode = "aggregate_weekly",
                RequestedAggregation = ResolveStoredAggregation(weeklyTransformation, latestWeather.Elements)
            };
            task.Granularity = "weekly";
            return;
        }

        var dailyTransformation = latestWeather.AppliedTransformations
            .FirstOrDefault(static transformation =>
                transformation.StartsWith("resample_daily", StringComparison.OrdinalIgnoreCase) ||
                transformation.StartsWith("aggregate_daily", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(dailyTransformation) || latestWeather.EffectiveGranularity.Equals("daily", StringComparison.OrdinalIgnoreCase))
        {
            task.Processing = new WeatherTaskProcessingOptions
            {
                Mode = "aggregate_daily",
                RequestedAggregation = ResolveStoredAggregation(dailyTransformation, latestWeather.Elements)
            };
            task.Granularity = "daily";
        }
    }

    private static string ResolveStoredAggregation(string? transformation, IReadOnlyCollection<string> elements)
    {
        if (!string.IsNullOrWhiteSpace(transformation))
        {
            var parts = transformation.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[1]))
            {
                return parts[1];
            }
        }

        return elements.Any(static element =>
            string.Equals(element, "precipitation", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(element, "evapotranspiration", StringComparison.OrdinalIgnoreCase))
            ? "sum"
            : "mean";
    }

    private static string ResolveWeatherExportTarget(LatestWeatherContextMemory latestWeather)
    {
        return latestWeather.EffectiveGranularity.ToLowerInvariant() switch
        {
            "daily" => "raw_daily_weather",
            "weekly" => "raw_weekly_weather",
            _ => "raw_hourly_weather"
        };
    }

    private static string ResolveRegionalExportTarget(LatestRegionalWeatherContextMemory latestRegional)
    {
        return latestRegional.DeliveryMode.ToLowerInvariant() switch
        {
            "regional_ranking" => "regional_ranking",
            "regional_timeseries" => "regional_timeseries",
            "regional_snapshot" => "regional_snapshot",
            _ => "regional_summary"
        };
    }

    private static string ResolveRegionalFollowUpMode(string message, LatestRegionalWeatherContextMemory latestRegional)
    {
        if (ContainsAny(message, "排行", "排名", "ranking", "rank"))
        {
            return "regional_ranking";
        }

        if (ContainsAny(message, "时间序列", "趋势", "time series", "timeseries", "trend"))
        {
            return "regional_timeseries";
        }

        if (ContainsAny(message, "快照", "网格", "格点", "分布", "snapshot", "grid", "distribution"))
        {
            return "regional_snapshot";
        }

        return string.IsNullOrWhiteSpace(latestRegional.DeliveryMode)
            ? "regional_summary"
            : latestRegional.DeliveryMode;
    }

    private static bool TryExtractTopN(string message, out int topN)
    {
        topN = 0;
        var match = Regex.Match(message, @"前\s*(?<value>\d+)", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            match = Regex.Match(message, @"top\s*(?<value>\d+)", RegexOptions.IgnoreCase);
        }

        return match.Success && int.TryParse(match.Groups["value"].Value, out topN) && topN > 0;
    }

    private static string? TryExtractSnapshotTime(string message)
    {
        var match = Regex.Match(message, @"(?<hour>\d{1,2})(?:[:：](?<minute>\d{1,2}))?\s*(?:点|时)");
        if (!match.Success || !int.TryParse(match.Groups["hour"].Value, out var hour))
        {
            return null;
        }

        var minute = match.Groups["minute"].Success && int.TryParse(match.Groups["minute"].Value, out var parsedMinute)
            ? parsedMinute
            : 0;

        return hour is >= 0 and <= 23 && minute is >= 0 and <= 59
            ? $"{hour:00}:{minute:00}"
            : null;
    }

    private static RegionMember? ResolveFocusedRegionalMember(string message, RegionSelector region)
    {
        return TryResolveFocusedRegionalMember(message, region, out var member)
            ? member
            : null;
    }

    private static bool TryResolveFocusedRegionalMember(string message, RegionSelector region, out RegionMember? member)
    {
        member = null;
        if (!TryExtractFocusedRegionalMemberToken(message, region, out var token))
        {
            return false;
        }

        if (TryMatchRegionMember(region, token, out var matchedMember))
        {
            member = matchedMember;
            return true;
        }

        member = new RegionMember
        {
            Name = token
        };
        return true;
    }

    private static bool TryExtractFocusedRegionalMemberToken(string message, RegionSelector? region, out string memberToken)
    {
        if (TryFindKnownRegionalMemberMention(message, region, out var member))
        {
            memberToken = member.Name;
            return true;
        }

        if (TryExtractFocusedRegionalMemberToken(message, out memberToken))
        {
            return true;
        }

        memberToken = string.Empty;
        return false;
    }

    private static bool TryExtractFocusedRegionalMemberToken(string message, out string memberToken)
    {
        memberToken = string.Empty;
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        var focusPatterns = new[]
        {
            @"focus(?:\s+the\s+current\s+regional\s+forecast\s+result)?\s+on\s+(?<member>[A-Za-z][A-Za-z\s\-]{1,40}?)(?:\s+and\b|[,.]|$)",
            @"(?:聚焦|只看|查看|关注)\s*(?<member>[\p{IsCJKUnifiedIdeographs}A-Za-z0-9\-_]{2,30})(?:\s*(?:并|的|，|,|。|$))"
        };

        foreach (var pattern in focusPatterns)
        {
            var match = Regex.Match(message, pattern, RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                continue;
            }

            var candidate = match.Groups["member"].Value.Trim();
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            memberToken = candidate;
            return true;
        }

        return false;
    }

    private static bool IsRegionalFocusResetRequest(string message)
    {
        return ContainsAny(
            message,
            "取消聚焦",
            "清除聚焦",
            "取消只看",
            "别只看",
            "别再只看",
            "不要只看",
            "不要再只看",
            "恢复全区域",
            "恢复整个区域",
            "看全区域",
            "看整个区域",
            "返回全区域",
            "切回全区域",
            "全区域",
            "全市",
            "clear focus",
            "remove focus",
            "reset focus",
            "show full region",
            "entire region",
            "whole region",
            "full region");
    }

    private static bool ContainsRegionalViewPreservationCue(string message)
    {
        if (ContainsAny(
            message,
            "保持当前视图",
            "当前视图",
            "同一视图",
            "当前模式",
            "keep current view",
            "same view",
            "same mode",
            "keep the current view",
            "keep this view"))
        {
            return true;
        }

        return Regex.IsMatch(message, @"保持当前[\p{IsCJKUnifiedIdeographs}A-Za-z0-9\s]*视图", RegexOptions.IgnoreCase)
            || Regex.IsMatch(message, @"当前[\p{IsCJKUnifiedIdeographs}A-Za-z0-9\s]*视图", RegexOptions.IgnoreCase)
            || Regex.IsMatch(message, @"keep\s+(?:the\s+)?current\s+(?:[a-z]+\s+){0,3}view", RegexOptions.IgnoreCase);
    }

    private static bool ShouldPrioritizeRegionalContextReuseOverChartIntent(string message, RegionSelector region)
    {
        if (ContainsRegionalViewPreservationCue(message)
            && (IsRegionalFocusResetRequest(message) || TryExtractFocusedRegionalMemberToken(message, region, out _)))
        {
            return true;
        }

        return ContainsRegionalFollowUpCue(message)
            && !ContainsExplicitChartVisualizationCue(message);
    }

    private static bool ContainsExplicitChartVisualizationCue(string message)
    {
        return ContainsAny(
            message,
            "折线图",
            "线图",
            "柱状图",
            "条形图",
            "饼图",
            "仪表盘",
            "散点图",
            "chart",
            "line chart",
            "line graph",
            "histogram",
            "bar chart",
            "pie chart",
            "gauge",
            "scatter");
    }

    private static bool ContainsKnownRegionalMemberMention(string message, RegionSelector? region)
    {
        return TryFindKnownRegionalMemberMention(message, region, out _);
    }

    private static bool TryFindKnownRegionalMemberMention(string message, RegionSelector? region, out RegionMember member)
    {
        member = new RegionMember();
        if (region == null || region.Members.Count == 0 || string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        var normalizedMessage = NormalizeRegionalMemberToken(message);
        if (string.IsNullOrWhiteSpace(normalizedMessage))
        {
            return false;
        }

        RegionMember? bestMatch = null;
        var bestTokenLength = 0;

        foreach (var item in region.Members)
        {
            foreach (var token in EnumerateRegionalMemberLookupTokens(region, item))
            {
                if (token.Length < 2 || !normalizedMessage.Contains(token, StringComparison.Ordinal))
                {
                    continue;
                }

                if (token.Length <= bestTokenLength)
                {
                    continue;
                }

                bestMatch = item;
                bestTokenLength = token.Length;
            }
        }

        if (bestMatch == null)
        {
            return false;
        }

        member = CreateCanonicalRegionalMember(region, bestMatch);
        return true;
    }

    private static bool TryMatchRegionMember(RegionSelector region, string candidate, out RegionMember member)
    {
        member = new RegionMember();
        var candidateTokens = EnumerateRegionalMemberLookupTokens(candidate).ToArray();
        if (candidateTokens.Length == 0)
        {
            return false;
        }

        foreach (var item in region.Members)
        {
            var itemTokens = EnumerateRegionalMemberLookupTokens(region, item);
            if (itemTokens.Any(candidateTokens.Contains))
            {
                member = CreateCanonicalRegionalMember(region, item);
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> EnumerateRegionalMemberLookupTokens(RegionSelector region, RegionMember member)
    {
        foreach (var token in EnumerateRegionalMemberLookupTokens(member.Name))
        {
            yield return token;
        }

        foreach (var token in EnumerateRegionalMemberLookupTokens(member.Code))
        {
            yield return token;
        }

        var localizedName = ResolveCatalogRegionalMemberName(region, member);
        foreach (var token in EnumerateRegionalMemberLookupTokens(localizedName))
        {
            yield return token;
        }
    }

    private static IEnumerable<string> EnumerateRegionalMemberLookupTokens(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in EnumerateRegionalMemberAliasCandidates(value))
        {
            var normalized = NormalizeRegionalMemberToken(candidate);
            if (string.IsNullOrWhiteSpace(normalized) || !seen.Add(normalized))
            {
                continue;
            }

            yield return normalized;
        }
    }

    private static IEnumerable<string> EnumerateRegionalMemberAliasCandidates(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            yield break;
        }

        yield return trimmed;

        var withoutChineseSuffix = TrimRegionalAdministrativeSuffix(trimmed);
        if (!string.Equals(withoutChineseSuffix, trimmed, StringComparison.Ordinal))
        {
            yield return withoutChineseSuffix;
        }

        var withoutEnglishSuffix = Regex.Replace(
            trimmed,
            @"\b(?:district|city|county|province|region|prefecture)\b",
            string.Empty,
            RegexOptions.IgnoreCase).Trim();

        if (!string.Equals(withoutEnglishSuffix, trimmed, StringComparison.OrdinalIgnoreCase)
            && withoutEnglishSuffix.Length > 0)
        {
            yield return withoutEnglishSuffix;
        }
    }

    private static string TrimRegionalAdministrativeSuffix(string value)
    {
        var trimmed = value.Trim();
        foreach (var suffix in new[]
                 {
                     "特别行政区",
                     "自治州",
                     "自治区",
                     "新区",
                     "地区",
                     "省",
                     "市",
                     "区",
                     "县",
                     "州",
                     "盟"
                 })
        {
            if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                && trimmed.Length > suffix.Length)
            {
                return trimmed[..^suffix.Length];
            }
        }

        return trimmed;
    }

    private static RegionMember CreateCanonicalRegionalMember(RegionSelector region, RegionMember member)
    {
        return new RegionMember
        {
            Name = ResolveCatalogRegionalMemberName(region, member) ?? member.Name,
            Code = member.Code,
            MemberType = member.MemberType
        };
    }

    private static string? ResolveCatalogRegionalMemberName(RegionSelector region, RegionMember member)
    {
        if (string.IsNullOrWhiteSpace(member.Code))
        {
            return null;
        }

        var administrativeRecord = ResolveAdministrativeRegionRecord(region);
        var administrativeMember = administrativeRecord?.Members
            .FirstOrDefault(candidate => string.Equals(candidate.Code, member.Code, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(administrativeMember?.Name))
        {
            return administrativeMember.Name;
        }

        var regionPackRecord = ResolveRegionPackRecord(region);
        var regionPackMember = regionPackRecord?.Members
            .FirstOrDefault(candidate => string.Equals(candidate.Code, member.Code, StringComparison.OrdinalIgnoreCase));
        return string.IsNullOrWhiteSpace(regionPackMember?.Name) ? null : regionPackMember.Name;
    }

    private static AdministrativeRegionRecord? ResolveAdministrativeRegionRecord(RegionSelector region)
    {
        return AdministrativeRegionCatalog.GetByCode(region.AdminCode)
            ?? AdministrativeRegionCatalog.GetByCode(region.Name);
    }

    private static RegionPackRecord? ResolveRegionPackRecord(RegionSelector region)
    {
        return RegionPackCatalog.GetByCode(region.RegionPackCode)
            ?? RegionPackCatalog.GetByCode(region.Name);
    }

    private static string NormalizeRegionalMemberToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return new string(value
            .Where(static character => char.IsLetterOrDigit(character) || char.GetUnicodeCategory(character) == System.Globalization.UnicodeCategory.OtherLetter)
            .Select(static character => char.ToLowerInvariant(character))
            .ToArray());
    }

    private static string? ExtractAdministrativeRegionName(string query)
    {
        var match = Regex.Match(query, @"([\p{IsCJKUnifiedIdeographs}]{2,20}(?:省|市|区(?!域)|县|州|盟))");
        if (match.Success)
        {
            return TrimRegionCandidate(match.Groups[1].Value);
        }

        var location = LocationCatalog.FindMentions(query).FirstOrDefault();
        return location?.CanonicalCityName;
    }

    private static string TrimRegionCandidate(string value)
    {
        var trimmed = value.Trim();
        foreach (var prefix in new[]
                 {
                     "查询", "查看", "看下", "看一下", "看看", "查下", "查一下",
                     "请查", "请查询", "帮我查", "帮我查询", "给我查", "给我查询",
                     "帮我看", "给我看"
                 })
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed[prefix.Length..];
                break;
            }
        }

        return trimmed;
    }

    private static bool IsGenericRegionalReference(string value)
    {
        return value is "行政区" or "区域" or "子区域" or "当前区域" or "这个区域" or "本区域" or "该区域";
    }

    private static bool TryExtractBoundingBox(string query, out string bbox)
    {
        bbox = string.Empty;
        var match = Regex.Match(
            query,
            @"bbox\s*[:=：(]?\s*(?<minLon>-?\d+(?:\.\d+)?)\s*[,，]\s*(?<minLat>-?\d+(?:\.\d+)?)\s*[,，]\s*(?<maxLon>-?\d+(?:\.\d+)?)\s*[,，]\s*(?<maxLat>-?\d+(?:\.\d+)?)",
            RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            return false;
        }

        bbox = string.Join(",",
            match.Groups["minLon"].Value,
            match.Groups["minLat"].Value,
            match.Groups["maxLon"].Value,
            match.Groups["maxLat"].Value);
        return true;
    }

    private static bool TryExtractRegionPack(string query, out string regionPackCode)
    {
        regionPackCode = string.Empty;
        var match = Regex.Match(query, @"region_pack\s*[:=：]\s*(?<value>[\w\-\u4e00-\u9fa5]+)", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            match = Regex.Match(query, @"区域包\s*[:：]?\s*(?<value>[\w\-\u4e00-\u9fa5]+)", RegexOptions.IgnoreCase);
        }

        if (!match.Success)
        {
            return false;
        }

        regionPackCode = match.Groups["value"].Value;
        return !string.IsNullOrWhiteSpace(regionPackCode);
    }

    private static PlanningResult CreateFollowUpChartPlan(
        string message,
        IntentGateResult intentGate,
        ExecutionContextModel context,
        ChatSession session)
    {
        var latestWeather = session.WorkMemory.LatestWeatherContext;
        var steps = new List<ExecutionStep>();
        if (NeedsComparisonStep(context))
        {
            steps.Add(CreateCompareStep(intentGate, latestWeather));
        }

        if (latestWeather != null && ShouldRebuildWeatherResultForChart(latestWeather) && steps.Count == 0)
        {
            var task = CreateExportWeatherTask(latestWeather);
            steps.Add(new ExecutionStep
            {
                Order = 1,
                Description = "Rebuild the latest weather result using the current delivery semantics",
                PluginName = "WeatherPlugin",
                Parameters = WeatherTaskRequestFactory.ToParameterDictionary(task)
            });
        }

        steps.Add(new ExecutionStep
        {
            Order = steps.Count + 1,
            Description = "Generate chart from the latest result set",
            PluginName = "ChartPlugin",
            Parameters = latestWeather == null
                ? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                : BuildFollowUpChartParameters(latestWeather)
        });

        return new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = message,
            Reasoning = "Follow-up chart plan based on the latest successful result set",
            Steps = steps
        };
    }

    private static bool ShouldRebuildWeatherResultForChart(LatestWeatherContextMemory latestWeather)
    {
        return ShouldRebuildWeatherResultForExport(latestWeather);
    }

    private static Dictionary<string, object> BuildFollowUpChartParameters(LatestWeatherContextMemory latestWeather)
    {
        var parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["granularity"] = latestWeather.EffectiveGranularity
        };

        var metric = ResolvePrimaryElement(latestWeather.Elements);
        if (!string.IsNullOrWhiteSpace(metric))
        {
            parameters["metric"] = metric!;
            parameters["analysisElement"] = metric!;
        }

        return parameters;
    }

    private static PlanningResult CreateFollowUpReportPlan(
        string message,
        IntentGateResult intentGate,
        ExecutionContextModel context,
        ChatSession session)
    {
        var steps = new List<ExecutionStep>();
        if (NeedsComparisonStep(context))
        {
            steps.Add(CreateCompareStep(intentGate, session.WorkMemory.LatestWeatherContext));
        }

        steps.Add(new ExecutionStep
        {
            Order = steps.Count + 1,
            Description = "Generate report from the latest result set",
            PluginName = "ReportPlugin"
        });

        return new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = message,
            Reasoning = "Follow-up report plan based on the latest successful result set",
            Steps = steps
        };
    }

    private static bool NeedsComparisonStep(ExecutionContextModel context)
    {
        var successfulResults = context.StepResults.Where(static step => step.IsSuccess && step.Data != null).ToList();
        if (successfulResults.Any(static step => IsResultType(step.Data, "WeatherComparisonResult")))
        {
            return false;
        }

        var weatherResultCount = successfulResults.Count(static step => IsResultType(step.Data, "WeatherQueryResult"));
        return weatherResultCount >= 2;
    }

    private static ExecutionStep CreateCompareStep(
        IntentGateResult intentGate,
        LatestWeatherContextMemory? latestWeather = null)
    {
        var parameters = BuildFollowUpComparisonParameters(intentGate, latestWeather);

        return new ExecutionStep
        {
            Order = 1,
            Description = "Compare the latest weather result set",
            PluginName = "ComparePlugin",
            Parameters = parameters
        };
    }

    private static Dictionary<string, object> BuildFollowUpComparisonParameters(
        IntentGateResult intentGate,
        LatestWeatherContextMemory? latestWeather)
    {
        var parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var preferredElement = !string.IsNullOrWhiteSpace(intentGate.AnalysisElementHint)
            ? intentGate.AnalysisElementHint
            : ResolvePrimaryElement(latestWeather?.Elements);

        if (!string.IsNullOrWhiteSpace(preferredElement))
        {
            parameters["comparisonElements"] = preferredElement!;
        }

        if (!string.IsNullOrWhiteSpace(intentGate.AnalysisTypeHint))
        {
            parameters["analysisType"] = intentGate.AnalysisTypeHint!;
        }

        return parameters;
    }

    private static string? ResolvePrimaryElement(IReadOnlyCollection<string>? elements)
    {
        return elements?
            .FirstOrDefault(static element => !string.IsNullOrWhiteSpace(element));
    }

    private static ExecutionContextModel FilterContext(ExecutionContextModel? source, IReadOnlyCollection<string> selectedStepIds)
    {
        if (source == null)
        {
            return new ExecutionContextModel { ExecutionId = Guid.NewGuid().ToString() };
        }

        return new ExecutionContextModel
        {
            ExecutionId = Guid.NewGuid().ToString(),
            StepResults = source.StepResults
                .Where(step => selectedStepIds.Contains(step.StepId, StringComparer.OrdinalIgnoreCase))
                .ToList(),
            Data = source.Data,
            CurrentSkillName = source.CurrentSkillName
        };
    }

    private static string ResolveSelectedStepId(string message, PendingActionContext pending)
    {
        foreach (var option in pending.Clarification.Options)
        {
            if (message.Contains(option.Label, StringComparison.OrdinalIgnoreCase))
            {
                return option.Value;
            }
        }

        return pending.Clarification.Options.Count == 1 ? pending.Clarification.Options[0].Value : string.Empty;
    }

    private static string MergeClarificationAnswer(PendingActionContext pending, string answer, IReadOnlyDictionary<string, object>? resolvedSlots = null)
    {
        resolvedSlots ??= pending.ResolvedSlots;

        if (string.Equals(pending.Clarification.Slot, "target", StringComparison.OrdinalIgnoreCase)
            && TryBuildTargetMergedAnalysisQuery(pending, answer, resolvedSlots, out var mergedAnalysisQuery))
        {
            return mergedAnalysisQuery;
        }

        if (string.Equals(pending.Clarification.Slot, "time_range", StringComparison.OrdinalIgnoreCase)
            && TryBuildTargetMergedAnalysisQuery(pending, answer, resolvedSlots, out mergedAnalysisQuery))
        {
            return mergedAnalysisQuery;
        }

        return pending.Clarification.Slot switch
        {
            "time_range" => $"{pending.OriginalMessage}，时间范围为{answer}",
            "target" => $"{pending.OriginalMessage}，查询对象为{answer}",
            "threshold_value" => $"{pending.OriginalMessage}，阈值为{answer}",
            "schedule_time" => $"{pending.OriginalMessage}，执行时间为{answer}",
            "schedule_frequency" => $"{pending.OriginalMessage}，执行频率为{answer}",
            "schedule_target_ref" => $"{pending.OriginalMessage}，要复用的流程为{answer}",
            _ => $"{pending.OriginalMessage}, {answer}"
        };
    }

    private static bool TryBuildTargetMergedAnalysisQuery(PendingActionContext pending, string answer, IReadOnlyDictionary<string, object> resolvedSlots, out string mergedQuery)
    {
        mergedQuery = string.Empty;
        if (!resolvedSlots.TryGetValue("analysis_type", out var analysisTypeValue))
        {
            return false;
        }

        var analysisType = analysisTypeValue?.ToString();
        if (string.IsNullOrWhiteSpace(analysisType))
        {
            return false;
        }

        var analysisElement = resolvedSlots.TryGetValue("analysis_element", out var analysisElementValue)
            ? analysisElementValue?.ToString()
            : null;
        var targetText = string.Equals(pending.Clarification.Slot, "target", StringComparison.OrdinalIgnoreCase)
            ? answer
            : resolvedSlots.TryGetValue("target_text", out var targetValue)
                ? targetValue?.ToString()
                : null;

        if (string.IsNullOrWhiteSpace(targetText))
        {
            return false;
        }

        var elementLabel = analysisElement switch
        {
            "humidity" => "\u6e7f\u5ea6",
            "wind_speed" => "\u98ce\u901f",
            "precipitation" => "\u964d\u6c34",
            _ => "\u6e29\u5ea6"
        };

        mergedQuery = analysisType switch
        {
            "correlation" => $"\u5206\u6790{targetText}{elementLabel}\u76f8\u5173\u6027\u5e76\u751f\u6210\u62a5\u544a",
            "trend" => $"\u5206\u6790{targetText}{elementLabel}\u8d8b\u52bf\u5e76\u751f\u6210\u62a5\u544a",
            "period_over_period" => $"\u5206\u6790{targetText}{elementLabel}\u73af\u6bd4\u5e76\u751f\u6210\u62a5\u544a",
            "moving_average" => $"\u5206\u6790{targetText}{elementLabel}\u6ed1\u52a8\u5e73\u5747",
            "standard_deviation" => $"\u5206\u6790{targetText}{elementLabel}\u6807\u51c6\u5dee",
            "threshold_count" => $"\u7edf\u8ba1{targetText}{elementLabel}\u8d85\u8fc7\u9608\u503c\u7684\u6b21\u6570",
            "threshold_duration" => $"\u7edf\u8ba1{targetText}{elementLabel}\u8d85\u8fc7\u9608\u503c\u7684\u6301\u7eed\u65f6\u957f",
            "percentile" => $"\u5206\u6790{targetText}{elementLabel}\u5206\u4f4d\u6570",
            "anomaly" => $"\u5206\u6790{targetText}{elementLabel}\u5f02\u5e38",
            "accumulated_precipitation" => $"\u7edf\u8ba1{targetText}{elementLabel}\u7d2f\u8ba1\u503c",
            _ => string.Empty
        };

        if (string.IsNullOrWhiteSpace(mergedQuery))
        {
            return false;
        }

        if (string.Equals(pending.Clarification.Slot, "time_range", StringComparison.OrdinalIgnoreCase))
        {
            mergedQuery += $"\uff0c\u65f6\u95f4\u8303\u56f4\u4e3a{answer}";
        }

        if (pending.OriginalMessage.Contains("导出", StringComparison.Ordinal) && !mergedQuery.Contains("导出", StringComparison.Ordinal))
        {
            mergedQuery += " and export";
        }

        if ((pending.OriginalMessage.Contains("图", StringComparison.Ordinal) || pending.OriginalMessage.Contains("chart", StringComparison.OrdinalIgnoreCase))
            && !mergedQuery.Contains("图", StringComparison.Ordinal)
            && !mergedQuery.Contains("chart", StringComparison.OrdinalIgnoreCase))
        {
            mergedQuery += " and generate a chart";
        }

        if (pending.OriginalMessage.Contains("报告", StringComparison.Ordinal) && !mergedQuery.Contains("报告", StringComparison.Ordinal))
        {
            mergedQuery += " and generate a report";
        }

        return true;
    }

    private static string BuildClarificationMessage(ClarificationRequest clarification, QueryCompletenessResult? completeness)
    {
        var prefix = BuildClarificationPrefix(clarification, completeness);
        return string.IsNullOrWhiteSpace(prefix)
            ? clarification.Question
            : $"{prefix}\n{clarification.Question}";
    }

    private static string BuildClarificationPrefix(ClarificationRequest clarification, QueryCompletenessResult? completeness)
    {
        var category = completeness?.RequestCategory;
        var analysisType = TryGetResolvedSlot(completeness, "analysis_type");
        var analysisElement = TryGetResolvedSlot(completeness, "analysis_element");

        return clarification.Slot switch
        {
            "time_range" when !string.IsNullOrWhiteSpace(analysisType) =>
                $"I understand you want to run {DescribeAnalysis(analysisType!, analysisElement)}. To keep the result reliable, I need to confirm the time range first.",
            "time_range" when string.Equals(category, "weather_query", StringComparison.OrdinalIgnoreCase) =>
                "I understand you are making a weather query. To avoid a time interpretation mismatch, I need to confirm the time range first.",
            "target" =>
                "I understand you are starting a query or a follow-up action. To continue, I need to confirm the target first.",
            "export_target" =>
                "I understand you want to export the result to a file. To export the correct dataset, I need to confirm which result to use.",
            "threshold_value" when !string.IsNullOrWhiteSpace(analysisType) =>
                $"I understand you want to run {DescribeAnalysis(analysisType!, analysisElement)}. To continue the calculation, I need the threshold value first.",
            "schedule_frequency" =>
                "I understand you want to schedule this workflow. To create the task, I need to confirm the execution frequency first.",
            "schedule_time" =>
                "I understand you want to schedule this workflow. To create the task, I need to confirm the execution time first.",
            "schedule_target_ref" =>
                "I understand you want to schedule a workflow. To avoid scheduling the wrong result chain, I need to confirm which workflow to reuse first.",
            _ => string.Empty
        };
    }

    private static string? TryGetResolvedSlot(QueryCompletenessResult? completeness, string key)
    {
        if (completeness == null)
        {
            return null;
        }

        return completeness.ResolvedSlots.TryGetValue(key, out var value)
            ? value?.ToString()
            : null;
    }

    private static string DescribeAnalysis(string analysisType, string? analysisElement)
    {
        var analysisLabel = analysisType switch
        {
            "correlation" => "correlation analysis",
            "trend" => "trend analysis",
            "period_over_period" => "period-over-period analysis",
            "moving_average" => "moving average analysis",
            "standard_deviation" => "standard deviation analysis",
            "threshold_count" => "threshold exceedance count",
            "threshold_duration" => "threshold duration analysis",
            "percentile" => "percentile analysis",
            "anomaly" => "anomaly analysis",
            "accumulated_precipitation" => "accumulated precipitation analysis",
            _ => "weather analysis"
        };

        if (string.IsNullOrWhiteSpace(analysisElement))
        {
            return analysisLabel;
        }

        var elementLabel = analysisElement switch
        {
            "temperature" => "temperature",
            "humidity" => "humidity",
            "wind_speed" => "wind speed",
            "precipitation" => "precipitation",
            _ => analysisElement
        };

        return $"{elementLabel}{analysisLabel}";
    }

    private static ChatResponse Failed(string error, string? sessionId)
    {
        return new ChatResponse
        {
            Status = "failed",
            IsSuccess = false,
            Error = error,
            Message = error,
            SessionId = sessionId
        };
    }

    private static List<ChatArtifact> CollectArtifacts(IEnumerable<StepResult> stepResults)
    {
        var artifacts = new List<ChatArtifact>();
        foreach (var stepResult in stepResults)
        {
            artifacts.AddRange(stepResult.Artifacts.Select(artifact =>
            {
                artifact.SourceStepId ??= stepResult.StepId;
                return artifact;
            }));

            if (stepResult.Data == null)
            {
                continue;
            }

            if (TryGetPropertyValue(stepResult.Data, "FilePath", out string? filePath) && !string.IsNullOrWhiteSpace(filePath))
            {
                artifacts.Add(new ChatArtifact
                {
                    Type = InferArtifactType(stepResult.Data),
                    FilePath = filePath,
                    Label = Path.GetFileName(filePath),
                    SourceStepId = stepResult.StepId
                });
            }
        }

        return artifacts
            .GroupBy(static artifact => $"{artifact.Type}|{artifact.FilePath}", StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.First())
            .ToList();
    }

    private static List<VisualizationResult> CollectVisualizations(IEnumerable<StepResult> stepResults)
    {
        return stepResults
            .SelectMany(static stepResult => stepResult.Visualizations)
            .GroupBy(static visualization => $"{visualization.Type}|{visualization.Title}", StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.First())
            .ToList();
    }

    private static string InferArtifactType(object data)
    {
        if (TryGetPropertyValue(data, "ChartType", out string? chartType) && !string.IsNullOrWhiteSpace(chartType))
        {
            return "chart_png";
        }

        if (TryGetPropertyValue(data, "Format", out string? format) && !string.IsNullOrWhiteSpace(format))
        {
            return format.Equals("json", StringComparison.OrdinalIgnoreCase) ? "data_json" : "data_csv";
        }

        var filePath = data.GetType().GetProperty("FilePath", BindingFlags.Public | BindingFlags.Instance)?.GetValue(data)?.ToString();
        if (filePath?.EndsWith(".png", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "chart_png";
        }

        if (filePath?.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "data_json";
        }

        return "data_csv";
    }

    private static bool TryGetPropertyValue<T>(object source, string propertyName, out T? value)
    {
        var property = source.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (property?.GetValue(source) is T typedValue)
        {
            value = typedValue;
            return true;
        }

        value = default;
        return false;
    }

    private static bool IsResultType(object? data, string typeName) =>
        data?.GetType().Name.Equals(typeName, StringComparison.Ordinal) == true;

    private static void FinalizeTurn(ChatTurn? turn, ChatResponse response)
    {
        if (turn == null)
        {
            return;
        }

        turn.AssistantMessage = response.Message;
        turn.Status = response.Status;
        turn.CompletedAt = DateTime.UtcNow;
        turn.IsSuccess = response.IsSuccess;
        turn.Error = response.Error;
        turn.Delivery = response.Delivery;
        turn.ArtifactBundle = response.ArtifactBundle;
        turn.Visualizations = response.Visualizations.Select(CloneVisualization).ToList();
        turn.Execution = response.Execution;
        turn.Clarification = response.Clarification;
        turn.PendingActionRef = response.PendingActionRef;
    }

    private static void CaptureTurnSessionSnapshot(ChatTurn? turn, ChatSession session)
    {
        if (turn == null)
        {
            return;
        }

        turn.WorkMemorySnapshot = CloneSessionWorkMemory(session.WorkMemory);
        turn.PendingActionSnapshot = ClonePendingAction(session.PendingAction);
    }

    private static void UpdateWorkMemory(ChatSession session, ExecutionResult executionResult, PlanningResult plan, DeliveryDecision deliveryDecision)
    {
        var successfulDataSteps = executionResult.StepResults.Where(static step => step.IsSuccess && step.Data != null).ToList();
        session.WorkMemory.LatestResultStepIds = successfulDataSteps.Select(static step => step.StepId).ToList();
        var latestWeatherStep = successfulDataSteps.LastOrDefault(static step => step.Data is WeatherQueryResult);
        var latestWeatherResult = latestWeatherStep?.Data as WeatherQueryResult;
        if (latestWeatherResult != null)
        {
            session.WorkMemory.LatestWeatherResultRef = latestWeatherStep!.RawDataRef;
            session.WorkMemory.LatestWeatherContext = CreateLatestWeatherContext(latestWeatherStep, latestWeatherResult, deliveryDecision);
        }
        var latestRegionalStep = successfulDataSteps.LastOrDefault(static step => step.Data is RegionalWeatherQueryResult);
        var latestRegionalResult = latestRegionalStep?.Data as RegionalWeatherQueryResult;
        if (latestRegionalResult != null)
        {
            session.WorkMemory.LatestRegionalWeatherResultRef = latestRegionalStep!.RawDataRef;
            session.WorkMemory.LatestRegionalWeatherContext = CreateLatestRegionalWeatherContext(latestRegionalStep, latestRegionalResult, deliveryDecision);
        }
        session.WorkMemory.LatestWorkflowResultRef = successfulDataSteps.LastOrDefault()?.RawDataRef;
        session.WorkMemory.LatestExportableDatasetRef = successfulDataSteps.LastOrDefault(static step => step.Artifacts.Count > 0)?.Artifacts.FirstOrDefault()?.FilePath
            ?? successfulDataSteps.LastOrDefault()?.RawDataRef;

        if (!string.IsNullOrWhiteSpace(plan.OriginalQuery))
        {
            var workflowMemory = new SchedulableWorkflowMemory
            {
                Query = plan.OriginalQuery,
                Name = BuildWorkflowName(plan.OriginalQuery)
            };

            session.WorkMemory.LatestSchedulableWorkflowQuery = workflowMemory.Query;
            session.WorkMemory.LatestSchedulableWorkflowName = workflowMemory.Name;
            session.WorkMemory.RecentSchedulableWorkflows = session.WorkMemory.RecentSchedulableWorkflows
                .Where(existing => !string.Equals(existing.Query, workflowMemory.Query, StringComparison.OrdinalIgnoreCase))
                .Prepend(workflowMemory)
                .Take(5)
                .ToList();
        }
    }

    private static LatestWeatherContextMemory CreateLatestWeatherContext(StepResult step, WeatherQueryResult result, DeliveryDecision deliveryDecision)
    {
        var task = result.RequestedTask;
        var elements = (task?.Elements.Count > 0 ? task.Elements : result.RequestedElements)
            .Where(static element => !string.IsNullOrWhiteSpace(element))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var returnedStartTime = result.ReturnedRange.StartTime ?? result.StartTime;
        var returnedEndTime = result.ReturnedRange.EndTime ?? result.EndTime;

        return new LatestWeatherContextMemory
        {
            StepId = step.StepId,
            RawDataRef = step.RawDataRef,
            City = task?.Target.City ?? result.City,
            LocationName = task?.Target.LocationName ?? result.LocationName,
            Latitude = task?.Target.Latitude ?? result.Latitude,
            Longitude = task?.Target.Longitude ?? result.Longitude,
            QueryMode = task?.QueryMode ?? result.TimeType.ToString().ToLowerInvariant(),
            Granularity = task?.Granularity ?? result.RequestedInterval,
            Days = task?.Days ?? Math.Max((returnedEndTime.Date - returnedStartTime.Date).Days + 1, 1),
            TimeZone = task?.TimeRange.TimeZone ?? result.TimeZone,
            StartTime = result.ReturnedRange.StartTime ?? task?.TimeRange.StartTime ?? result.StartTime,
            EndTime = result.ReturnedRange.EndTime ?? task?.TimeRange.EndTime ?? result.EndTime,
            Elements = elements,
            SourceName = result.SourceName,
            EffectiveGranularity = deliveryDecision.EffectiveGranularity,
            AppliedTransformations = [.. deliveryDecision.AppliedTransformations],
            UnitPreferences = CloneUnitPreferences(result.RequestedTask?.UnitPreferences)
        };
    }

    private static LatestRegionalWeatherContextMemory CreateLatestRegionalWeatherContext(
        StepResult step,
        RegionalWeatherQueryResult result,
        DeliveryDecision deliveryDecision)
    {
        var task = result.RequestedTask;
        var elements = (task?.Elements.Count > 0 ? task.Elements : result.RequestedElements)
            .Where(static element => !string.IsNullOrWhiteSpace(element))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new LatestRegionalWeatherContextMemory
        {
            StepId = step.StepId,
            RawDataRef = step.RawDataRef,
            Region = CloneRegionSelector(task?.Region ?? result.Region),
            QueryMode = task?.QueryMode ?? result.TimeType.ToString().ToLowerInvariant(),
            Granularity = task?.Granularity ?? result.RequestedInterval,
            DeliveryMode = task?.DeliveryMode ?? "regional_summary",
            ProcessingMode = task?.Processing.Mode ?? task?.DeliveryMode ?? "regional_summary",
            Days = task?.Days ?? Math.Max((result.EndTime.Date - result.StartTime.Date).Days + 1, 1),
            TimeZone = task?.TimeRange.TimeZone ?? result.TimeZone,
            StartTime = task?.TimeRange.StartTime ?? result.StartTime,
            EndTime = task?.TimeRange.EndTime ?? result.EndTime,
            Elements = elements,
            SourceName = result.SourceName,
            EffectiveGranularity = deliveryDecision.EffectiveGranularity,
            AppliedTransformations = [.. deliveryDecision.AppliedTransformations],
            IncludeSubregions = task?.Processing.IncludeSubregions ?? false,
            RankingTopN = task?.Processing.RankingTopN,
            SnapshotTime = task?.Processing.SnapshotTime,
            FocusedMemberName = task?.Processing.FocusedMemberName,
            FocusedMemberCode = task?.Processing.FocusedMemberCode,
            UnitPreferences = CloneUnitPreferences(task?.UnitPreferences)
        };
    }

    private static WeatherTaskUnitPreferences CloneUnitPreferences(WeatherTaskUnitPreferences? source)
    {
        return new WeatherTaskUnitPreferences
        {
            PreferredUnitByElement = source is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(source.PreferredUnitByElement, StringComparer.OrdinalIgnoreCase),
            ApplyToArtifacts = source?.ApplyToArtifacts ?? true,
            ApplyToVisualizations = source?.ApplyToVisualizations ?? true,
            ApplyToSummaries = source?.ApplyToSummaries ?? true
        };
    }

    private static SessionWorkMemory CloneSessionWorkMemory(SessionWorkMemory? source)
    {
        return new SessionWorkMemory
        {
            LatestWeatherResultRef = source?.LatestWeatherResultRef,
            LatestWeatherContext = CloneLatestWeatherContext(source?.LatestWeatherContext),
            LatestRegionalWeatherResultRef = source?.LatestRegionalWeatherResultRef,
            LatestRegionalWeatherContext = CloneLatestRegionalWeatherContext(source?.LatestRegionalWeatherContext),
            LatestWorkflowResultRef = source?.LatestWorkflowResultRef,
            LatestExportableDatasetRef = source?.LatestExportableDatasetRef,
            LatestSchedulableWorkflowQuery = source?.LatestSchedulableWorkflowQuery,
            LatestSchedulableWorkflowName = source?.LatestSchedulableWorkflowName,
            LatestResultStepIds = source?.LatestResultStepIds.ToList() ?? [],
            RecentSchedulableWorkflows = source?.RecentSchedulableWorkflows
                .Select(static workflow => new SchedulableWorkflowMemory
                {
                    Id = workflow.Id,
                    Query = workflow.Query,
                    Name = workflow.Name,
                    CreatedAt = workflow.CreatedAt
                })
                .ToList() ?? []
        };
    }

    private static LatestWeatherContextMemory? CloneLatestWeatherContext(LatestWeatherContextMemory? source)
    {
        if (source == null)
        {
            return null;
        }

        return new LatestWeatherContextMemory
        {
            StepId = source.StepId,
            RawDataRef = source.RawDataRef,
            City = source.City,
            LocationName = source.LocationName,
            Latitude = source.Latitude,
            Longitude = source.Longitude,
            QueryMode = source.QueryMode,
            Granularity = source.Granularity,
            Days = source.Days,
            TimeZone = source.TimeZone,
            StartTime = source.StartTime,
            EndTime = source.EndTime,
            Elements = source.Elements.ToList(),
            SourceName = source.SourceName,
            EffectiveGranularity = source.EffectiveGranularity,
            AppliedTransformations = source.AppliedTransformations.ToList(),
            UnitPreferences = CloneUnitPreferences(source.UnitPreferences)
        };
    }

    private static LatestRegionalWeatherContextMemory? CloneLatestRegionalWeatherContext(LatestRegionalWeatherContextMemory? source)
    {
        if (source == null)
        {
            return null;
        }

        return new LatestRegionalWeatherContextMemory
        {
            StepId = source.StepId,
            RawDataRef = source.RawDataRef,
            Region = CloneRegionSelector(source.Region),
            QueryMode = source.QueryMode,
            Granularity = source.Granularity,
            DeliveryMode = source.DeliveryMode,
            ProcessingMode = source.ProcessingMode,
            Days = source.Days,
            TimeZone = source.TimeZone,
            StartTime = source.StartTime,
            EndTime = source.EndTime,
            Elements = source.Elements.ToList(),
            SourceName = source.SourceName,
            EffectiveGranularity = source.EffectiveGranularity,
            AppliedTransformations = source.AppliedTransformations.ToList(),
            IncludeSubregions = source.IncludeSubregions,
            RankingTopN = source.RankingTopN,
            SnapshotTime = source.SnapshotTime,
            FocusedMemberName = source.FocusedMemberName,
            FocusedMemberCode = source.FocusedMemberCode,
            UnitPreferences = CloneUnitPreferences(source.UnitPreferences)
        };
    }

    private static PendingActionContext? ClonePendingAction(PendingActionContext? source)
    {
        if (source == null)
        {
            return null;
        }

        return new PendingActionContext
        {
            Id = source.Id,
            ActionType = source.ActionType,
            OriginalMessage = source.OriginalMessage,
            RequestCategory = source.RequestCategory,
            ResolvedSlots = source.ResolvedSlots.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value,
                StringComparer.OrdinalIgnoreCase),
            MissingSlots = source.MissingSlots.ToList(),
            Clarification = CloneClarificationRequest(source.Clarification),
            Metadata = new Dictionary<string, string>(source.Metadata, StringComparer.OrdinalIgnoreCase),
            CreatedAt = source.CreatedAt
        };
    }

    private static ClarificationRequest CloneClarificationRequest(ClarificationRequest source)
    {
        return new ClarificationRequest
        {
            QuestionId = source.QuestionId,
            Slot = source.Slot,
            Reason = source.Reason,
            Question = source.Question,
            Options = source.Options
                .Select(static option => new ClarificationOption
                {
                    Label = option.Label,
                    Value = option.Value,
                    Description = option.Description
                })
                .ToList(),
            ResumeToken = source.ResumeToken
        };
    }

    private static RegionSelector CloneRegionSelector(RegionSelector? source)
    {
        return new RegionSelector
        {
            RegionType = source?.RegionType ?? RegionTypes.Administrative,
            Name = source?.Name,
            AdminCode = source?.AdminCode,
            RegionPackCode = source?.RegionPackCode,
            Geometry = source?.Geometry,
            BoundingBox = source?.BoundingBox == null
                ? null
                : new RegionalBoundingBox
                {
                    MinLatitude = source.BoundingBox.MinLatitude,
                    MinLongitude = source.BoundingBox.MinLongitude,
                    MaxLatitude = source.BoundingBox.MaxLatitude,
                    MaxLongitude = source.BoundingBox.MaxLongitude
                },
            Center = source?.Center == null
                ? null
                : new RegionalCoordinate
                {
                    Latitude = source.Center.Latitude,
                    Longitude = source.Center.Longitude
                },
            RadiusKm = source?.RadiusKm,
            Members = source?.Members.Select(static member => new RegionMember
            {
                Name = member.Name,
                Code = member.Code,
                MemberType = member.MemberType
            }).ToList() ?? [],
            Metadata = source == null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(source.Metadata, StringComparer.OrdinalIgnoreCase)
        };
    }

    private static string BuildArtifactBundleName(PlanningResult plan)
    {
        if (string.IsNullOrWhiteSpace(plan.OriginalQuery))
        {
            return $"Execution Bundle - {DateTime.UtcNow:yyyyMMddHHmmss}";
        }

        var compact = plan.OriginalQuery.Trim();
        return compact.Length <= 24
            ? $"{compact} 结果包"
            : $"{compact[..24]}... 结果包";
    }

    private static VisualizationResult CloneVisualization(VisualizationResult visualization) =>
        new()
        {
            Type = visualization.Type,
            Title = visualization.Title,
            Description = visualization.Description,
            Role = visualization.Role,
            Spec = new VisualizationSpec
            {
                Type = visualization.Spec.Type,
                Title = visualization.Spec.Title,
                Description = visualization.Spec.Description,
                Dataset = new VisualizationDataset
                {
                    Fields = [.. visualization.Spec.Dataset.Fields],
                    Rows = visualization.Spec.Dataset.Rows
                        .Select(static row => new Dictionary<string, object?>(row, StringComparer.OrdinalIgnoreCase))
                        .ToList()
                },
                Encoding = new VisualizationEncoding
                {
                    X = visualization.Spec.Encoding.X,
                    Y = visualization.Spec.Encoding.Y,
                    Series = visualization.Spec.Encoding.Series
                },
                Options = new VisualizationOptions
                {
                    Legend = visualization.Spec.Options.Legend,
                    Tooltip = visualization.Spec.Options.Tooltip,
                    HoverHighlight = visualization.Spec.Options.HoverHighlight
                },
                Meta = new VisualizationMeta
                {
                    Unit = visualization.Spec.Meta.Unit,
                    RegionalDisplay = visualization.Spec.Meta.RegionalDisplay == null
                        ? null
                        : new RegionalDisplayVisualizationMeta
                        {
                            MemberNamesZhByCode = visualization.Spec.Meta.RegionalDisplay.MemberNamesZhByCode
                                .ToDictionary(
                                    static pair => pair.Key,
                                    static pair => pair.Value,
                                    StringComparer.OrdinalIgnoreCase),
                            RegionLabelZh = visualization.Spec.Meta.RegionalDisplay.RegionLabelZh
                        },
                    RegionalFocus = visualization.Spec.Meta.RegionalFocus == null
                        ? null
                        : new RegionalFocusVisualizationMeta
                        {
                            RequestedMemberName = visualization.Spec.Meta.RegionalFocus.RequestedMemberName,
                            MatchedMemberName = visualization.Spec.Meta.RegionalFocus.MatchedMemberName,
                            Applied = visualization.Spec.Meta.RegionalFocus.Applied,
                            MatchedCellCount = visualization.Spec.Meta.RegionalFocus.MatchedCellCount,
                            Rank = visualization.Spec.Meta.RegionalFocus.Rank,
                            RankingContextRetained = visualization.Spec.Meta.RegionalFocus.RankingContextRetained
                        },
                    RegionalRanking = visualization.Spec.Meta.RegionalRanking == null
                        ? null
                        : new RegionalRankingVisualizationMeta
                        {
                            SortBy = visualization.Spec.Meta.RegionalRanking.SortBy,
                            SortDirection = visualization.Spec.Meta.RegionalRanking.SortDirection,
                            AvailableSorts = [.. visualization.Spec.Meta.RegionalRanking.AvailableSorts],
                            TotalSubregionCount = visualization.Spec.Meta.RegionalRanking.TotalSubregionCount,
                            VisibleSubregionCount = visualization.Spec.Meta.RegionalRanking.VisibleSubregionCount
                        },
                    RegionalSnapshot = visualization.Spec.Meta.RegionalSnapshot == null
                        ? null
                        : new RegionalSnapshotVisualizationMeta
                        {
                            SubregionSummarySortBy = visualization.Spec.Meta.RegionalSnapshot.SubregionSummarySortBy,
                            SubregionSummarySortDirection = visualization.Spec.Meta.RegionalSnapshot.SubregionSummarySortDirection,
                            AvailableSubregionSorts = [.. visualization.Spec.Meta.RegionalSnapshot.AvailableSubregionSorts],
                            TotalSubregionCount = visualization.Spec.Meta.RegionalSnapshot.TotalSubregionCount,
                            VisibleSubregionCount = visualization.Spec.Meta.RegionalSnapshot.VisibleSubregionCount,
                            SampledCellCount = visualization.Spec.Meta.RegionalSnapshot.SampledCellCount,
                            TotalCellCount = visualization.Spec.Meta.RegionalSnapshot.TotalCellCount
                        },
                    TimeRange = visualization.Spec.Meta.TimeRange == null
                        ? null
                        : new DeliveryTimeRange
                        {
                            StartTime = visualization.Spec.Meta.TimeRange.StartTime,
                            EndTime = visualization.Spec.Meta.TimeRange.EndTime,
                            TimeZone = visualization.Spec.Meta.TimeRange.TimeZone
                        }
                }
            }
        };

    private static string BuildResponseMessage(PlanningResult plan, ExecutionResult executionResult, IReadOnlyList<ChatArtifact> artifacts)
    {
        if (!executionResult.IsSuccess)
        {
            var failedStep = executionResult.StepResults.FirstOrDefault(static result => !result.IsSuccess);
            return $"Execution failed at step: {failedStep?.Description}. Error: {failedStep?.Error}";
        }

        var messages = new List<string>
        {
            $"Plan completed successfully ({plan.Steps.Count} steps)",
            $"Reasoning: {plan.Reasoning}",
            string.Empty
        };

        foreach (var stepResult in executionResult.StepResults)
        {
            if (stepResult.Summary != null)
            {
                messages.Add($"- {stepResult.Summary.Content}");
            }
        }

        if (artifacts.Count > 0)
        {
            messages.Add(string.Empty);
            foreach (var artifact in artifacts)
            {
                messages.Add($"- Artifact {artifact.Type}: {artifact.FilePath}");
            }
        }

        return string.Join("\n", messages);
    }
}







internal readonly record struct ScheduleSpec(string CronExpression, string DisplayText);



