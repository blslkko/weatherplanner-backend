using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using SKChatHistory = Microsoft.SemanticKernel.ChatCompletion.ChatHistory;

namespace WeatherPlanner.Infrastructure.Services;

public class PlannerService : IPlannerService
{
    private static readonly string[] KnownCities = LocationCatalog.GetAllSearchNames().ToArray();

    private static readonly string[] RangeSeparators = ["到", "至", "-", "~", "～"];
    private const int MaxSupportedForecastDays = 14;
    private static readonly TimeSpan PlanningTimeout = TimeSpan.FromSeconds(15);

    private readonly IKernelService _kernelService;
    private readonly ISkillLoader _skillLoader;
    private readonly IPluginRegistry _pluginRegistry;
    private readonly IExecutionLogger _executionLogger;
    private readonly IRetryPolicy _retryPolicy;
    private readonly IWeatherCapabilityProvider? _weatherCapabilityProvider;
    private readonly ILogger<PlannerService> _logger;

    public PlannerService(
        IKernelService kernelService,
        ISkillLoader skillLoader,
        IPluginRegistry pluginRegistry,
        IExecutionLogger executionLogger,
        IRetryPolicy retryPolicy,
        ILogger<PlannerService> logger,
        IWeatherCapabilityProvider? weatherCapabilityProvider = null)
    {
        _kernelService = kernelService;
        _skillLoader = skillLoader;
        _pluginRegistry = pluginRegistry;
        _executionLogger = executionLogger;
        _retryPolicy = retryPolicy;
        _weatherCapabilityProvider = weatherCapabilityProvider;
        _logger = logger;
    }

    public async Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
    {
        try
        {
            _logger.LogInformation("Planning for query: {Query}", userQuery);
            var lowerQuery = userQuery.ToLowerInvariant();

            if (TryBuildUnsupportedForecastRangePlan(userQuery, out var unsupportedForecastPlan))
            {
                _executionLogger.LogPlanning("planning", userQuery, unsupportedForecastPlan);
                return unsupportedForecastPlan;
            }

            if (TryBuildUnsupportedChartPlan(userQuery, lowerQuery, out var unsupportedChartPlan))
            {
                _executionLogger.LogPlanning("planning", userQuery, unsupportedChartPlan);
                return unsupportedChartPlan;
            }

            if (TryBuildRegionalForecastPlan(userQuery, lowerQuery, out var regionalPlan))
            {
                _executionLogger.LogPlanning("planning", userQuery, regionalPlan);
                return regionalPlan;
            }

            if (TryBuildRuleBasedPlan(userQuery, out var ruleBasedPlan))
            {
                _executionLogger.LogPlanning("planning", userQuery, ruleBasedPlan);
                return ruleBasedPlan;
            }

            var skills = await _skillLoader.GetRelevantSkillsAsync(userQuery);
            var skillsContent = string.Join("\n\n", skills.Select(s => s.Content));
            var plugins = _pluginRegistry.GetAllPlugins().ToList();
            var pluginDescriptions = string.Join("\n", plugins.Select(p => $"- {p.Name}: {p.Description}"));

            var planningPrompt = $@"You are a planning assistant for a weather query system.
Based on the user query and available skills/plugins, generate an execution plan.

User Query: {userQuery}

Available Skills:
{skillsContent}

Available Plugins:
{pluginDescriptions}

Instructions:
1. Analyze the user query to understand what they want.
2. Choose plugins and include explicit parameters when weather data is needed.
3. Use standardized parameter keys when possible: city, timeType, startTime, endTime, requiredParameters, days, format.
4. Preserve exact time ranges from the user query when they are specified.
5. Keep steps in execution order.

Respond in JSON format:
{{
  ""steps"": [
    {{
      ""order"": 1,
      ""description"": ""step description"",
      ""pluginName"": ""WeatherPlugin"",
      ""parameters"": {{ ""city"": ""北京"", ""timeType"": ""forecast"", ""days"": 3 }}
    }}
  ],
  ""reasoning"": ""brief explanation of the plan""
}}";

            var chatHistory = new SKChatHistory();
            chatHistory.AddUserMessage(planningPrompt);

            using var planningTimeoutCts = new CancellationTokenSource(PlanningTimeout);
            var response = await _retryPolicy.ExecuteAsync(
                attempt => _kernelService.GetChatMessageContentAsync(
                    chatHistory,
                    component: nameof(PlannerService),
                    operation: "planning.chat_completion",
                    sessionId: "planning",
                    executionId: null,
                    retryCount: attempt - 1,
                    cancellationToken: planningTimeoutCts.Token),
                maxRetries: 1);

            var result = ParsePlanningResponse(response.Content ?? string.Empty, userQuery);
            _executionLogger.LogPlanning("planning", userQuery, result);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Planning failed for query: {Query}", userQuery);
            return new PlanningResult
            {
                IsSuccess = false,
                Error = ex.Message,
                OriginalQuery = userQuery
            };
        }
    }

    private static bool TryBuildUnsupportedChartPlan(string query, string lowerQuery, out PlanningResult plan)
    {
        plan = new PlanningResult();
        if (!ContainsChartIntent(lowerQuery))
        {
            return false;
        }

        var unsupported = DetectUnsupportedChartRequest(lowerQuery);
        if (unsupported == null)
        {
            return false;
        }

        plan = new PlanningResult
        {
            IsSuccess = false,
            OriginalQuery = query,
            Error = unsupported.Message,
            Reasoning = $"Unsupported chart type requested: {unsupported.ChartLabel}"
        };
        return true;
    }

    private static bool TryBuildUnsupportedForecastRangePlan(string query, out PlanningResult plan)
    {
        plan = new PlanningResult();

        var today = DateTime.UtcNow.Date;
        if (TryExtractRelativeForecastWindowDays(query, out var requestedForecastDays) && requestedForecastDays > MaxSupportedForecastDays)
        {
            plan = new PlanningResult
            {
                IsSuccess = false,
                OriginalQuery = query,
                Error = $"当前最多只能查询未来 {MaxSupportedForecastDays} 天内的天气预报。你请求了未来 {requestedForecastDays} 天的数据，超出可支持范围。建议改查更近的日期，或改查历史天气。",
                Reasoning = $"Forecast range exceeds supported horizon of {MaxSupportedForecastDays} days."
            };
            return true;
        }

        var latestSupportedDate = today.AddDays(MaxSupportedForecastDays);
        var unsupportedFutureDates = ExtractExplicitDates(query, today)
            .Where(date => date.Date > latestSupportedDate)
            .Distinct()
            .OrderBy(date => date)
            .ToList();

        if (unsupportedFutureDates.Count == 0)
        {
            return false;
        }

        var formattedDates = string.Join("、", unsupportedFutureDates.Select(static date => date.ToString("yyyy-MM-dd")));
        var message = unsupportedFutureDates.Count == 1
            ? $"当前最多只能查询未来 {MaxSupportedForecastDays} 天内的天气预报。你提供的日期 {formattedDates} 超出可支持范围。建议改查更近的日期，或改查历史天气。"
            : $"当前最多只能查询未来 {MaxSupportedForecastDays} 天内的天气预报。你提供的这些日期超出可支持范围：{formattedDates}。建议改查更近的日期，或改查历史天气。";

        plan = new PlanningResult
        {
            IsSuccess = false,
            OriginalQuery = query,
            Error = message,
            Reasoning = $"Forecast range exceeds supported horizon of {MaxSupportedForecastDays} days."
        };

        return true;
    }

    public async Task<ExecutionResult> ExecuteAsync(PlanningResult plan, WeatherPlanner.Core.Models.ExecutionContext context)
    {
        _logger.LogInformation("Executing plan with {Count} steps", plan.Steps.Count);
        var result = new ExecutionResult
        {
            ExecutionId = context.ExecutionId,
            IsSuccess = true,
            StartedAt = DateTime.UtcNow
        };
        var inferredStandardParameters = ExtractWeatherParameters(plan.OriginalQuery);

        foreach (var step in plan.Steps.OrderBy(s => s.Order))
        {
            var stepResult = new StepResult
            {
                StepId = Guid.NewGuid().ToString(),
                Description = step.Description
            };

            _executionLogger.LogStepStart(context.ExecutionId, stepResult.StepId, step.Description);

            try
            {
                var plugin = _pluginRegistry.GetPlugin(step.PluginName);
                if (plugin == null)
                {
                    stepResult.IsSuccess = false;
                    stepResult.Error = $"Plugin {step.PluginName} not found";
                }
                else
                {
                    var weatherTask = string.Equals(step.PluginName, "WeatherPlugin", StringComparison.OrdinalIgnoreCase)
                        ? WeatherTaskRequestFactory.FromParameters(step.Parameters, inferredStandardParameters, plan.OriginalQuery)
                        : null;
                    var regionalWeatherTask = string.Equals(step.PluginName, "RegionalWeatherPlugin", StringComparison.OrdinalIgnoreCase)
                        ? RegionalWeatherTaskRequestFactory.FromParameters(step.Parameters, inferredStandardParameters, plan.OriginalQuery)
                        : null;

                    var pluginContext = new PluginContext
                    {
                        Parameters = new Dictionary<string, object>(step.Parameters, StringComparer.OrdinalIgnoreCase),
                        StandardParameters = new Dictionary<string, object>(inferredStandardParameters, StringComparer.OrdinalIgnoreCase),
                        UserQuery = plan.OriginalQuery,
                        WeatherTask = weatherTask,
                        RegionalWeatherTask = regionalWeatherTask
                    };

                    foreach (var previousStep in context.StepResults)
                    {
                        if (previousStep.Data == null)
                        {
                            continue;
                        }

                        pluginContext.Data[previousStep.StepId] = previousStep.Data;
                        pluginContext.Parameters.TryAdd("data", previousStep.Data);
                    }

                    var allStepData = context.StepResults
                        .Where(static step => step.Data != null)
                        .Select(step => new
                        {
                            step.StepId,
                            step.Description,
                            step.Data,
                            Summary = step.Summary?.Content,
                            step.RawDataRef
                        })
                        .ToArray();
                    pluginContext.Parameters["allData"] = allStepData;
                    pluginContext.Parameters["allStepData"] = allStepData;

                    var pluginResult = await plugin.ExecuteAsync(pluginContext);
                    stepResult.IsSuccess = pluginResult.IsSuccess;
                    stepResult.Error = pluginResult.Error;
                    stepResult.Data = pluginResult.Data;
                    stepResult.Artifacts = pluginResult.Artifacts;
                    stepResult.Visualizations = pluginResult.Visualizations;
                    if (pluginResult.Data != null)
                    {
                        stepResult.RawDataRef = BuildRawDataRef(step.PluginName, stepResult.StepId);
                        context.Data.Set(stepResult.RawDataRef, pluginResult.Data);
                    }

                    if (!string.IsNullOrWhiteSpace(pluginResult.Summary))
                    {
                        stepResult.Summary = CreateSummaryResult(pluginResult.Summary, pluginResult.Data);
                    }
                }
            }
            catch (Exception ex)
            {
                stepResult.IsSuccess = false;
                stepResult.Error = ex.Message;
                _logger.LogError(ex, "Step {StepId} failed", stepResult.StepId);
            }

            _executionLogger.LogStepResult(context.ExecutionId, stepResult.StepId, stepResult);
            result.StepResults.Add(stepResult);
            context.StepResults.Add(stepResult);

            if (!stepResult.IsSuccess)
            {
                result.IsSuccess = false;
                break;
            }
        }

        result.CompletedAt = DateTime.UtcNow;
        return result;
    }

    private PlanningResult ParsePlanningResponse(string response, string query)
    {
        try
        {
            var result = new PlanningResult
            {
                IsSuccess = true,
                Reasoning = "Planning completed",
                OriginalQuery = query
            };

            string? json = null;
            var codeBlockStart = response.LastIndexOf("```json", StringComparison.OrdinalIgnoreCase);
            if (codeBlockStart >= 0)
            {
                codeBlockStart += 7;
                var codeBlockEnd = response.LastIndexOf("```", StringComparison.OrdinalIgnoreCase);
                if (codeBlockEnd > codeBlockStart)
                {
                    json = response[codeBlockStart..codeBlockEnd].Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                var jsonStart = response.IndexOf('{');
                var jsonEnd = response.LastIndexOf('}');
                if (jsonStart >= 0 && jsonEnd > jsonStart)
                {
                    json = response.Substring(jsonStart, jsonEnd - jsonStart + 1);
                }
            }

            if (!string.IsNullOrWhiteSpace(json))
            {
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement;

                if (root.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array)
                {
                    foreach (var step in steps.EnumerateArray())
                    {
                        result.Steps.Add(new ExecutionStep
                        {
                            Order = step.TryGetProperty("order", out var order) ? order.GetInt32() : result.Steps.Count + 1,
                            Description = step.TryGetProperty("description", out var description) ? description.GetString() ?? string.Empty : string.Empty,
                            PluginName = step.TryGetProperty("pluginName", out var pluginName) ? pluginName.GetString() ?? string.Empty : string.Empty,
                            Parameters = step.TryGetProperty("parameters", out var parameters)
                                ? ParseParameters(parameters)
                                : new Dictionary<string, object>()
                        });
                    }
                }

                if (root.TryGetProperty("reasoning", out var reasoning))
                {
                    result.Reasoning = reasoning.GetString();
                }
            }

            if (result.Steps.Count == 0)
            {
                result.Steps = GenerateFallbackPlan(query);
            }
            else
            {
                EnrichWeatherStepParameters(result.Steps, query);
            }

            result.Steps = NormalizeAndDeduplicateSteps(result.Steps);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to parse planning response");
            return new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = query,
                Reasoning = "Fallback plan used due to parse failure",
                Steps = GenerateFallbackPlan(query)
            };
        }
    }

    private static Dictionary<string, object> ParseParameters(JsonElement parameters)
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (parameters.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var property in parameters.EnumerateObject())
        {
            result[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                JsonValueKind.Number when property.Value.TryGetInt32(out var intValue) => intValue,
                JsonValueKind.Number => property.Value.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Array => property.Value.EnumerateArray().Select(ConvertJsonValue).ToArray(),
                _ => property.Value.ToString()
            };
        }

        return result;
    }

    private static object? ConvertJsonValue(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number when value.TryGetInt32(out var intValue) => intValue,
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => value.ToString()
        };
    }

    private List<ExecutionStep> GenerateFallbackPlan(string query)
    {
        var lowerQuery = query.ToLowerInvariant();
        if (TryBuildRegionalForecastPlan(query, lowerQuery, out var regionalPlan))
        {
            return regionalPlan.Steps;
        }

        if (TryBuildRuleBasedPlan(query, out var ruleBasedPlan))
        {
            return ruleBasedPlan.Steps;
        }

        var weatherParameters = ExtractWeatherParameters(query);
        var steps = new List<ExecutionStep>();

        if (lowerQuery.Contains("天气") || lowerQuery.Contains("weather") || lowerQuery.Contains("温度") || lowerQuery.Contains("气温"))
        {
            steps.Add(new ExecutionStep
            {
                Order = 1,
                Description = "查询天气数据",
                PluginName = "WeatherPlugin",
                Parameters = new Dictionary<string, object>(weatherParameters)
            });
        }

        if (lowerQuery.Contains("导出") || lowerQuery.Contains("csv") || lowerQuery.Contains("excel") || lowerQuery.Contains("export"))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = "导出天气数据",
                PluginName = "ExportPlugin",
                Parameters = new Dictionary<string, object>
                {
                    ["format"] = lowerQuery.Contains("json") ? "json" : "csv"
                }
            });
        }

        if (lowerQuery.Contains("提醒") || lowerQuery.Contains("alert") || lowerQuery.Contains("闹钟"))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = "创建天气提醒",
                PluginName = "AlertPlugin"
            });
        }

        if (steps.Count == 0)
        {
            steps.Add(new ExecutionStep
            {
                Order = 1,
                Description = "处理天气请求",
                PluginName = "WeatherPlugin",
                Parameters = new Dictionary<string, object>(weatherParameters)
            });
        }

        return steps;
    }

    private bool TryBuildRegionalForecastPlan(string query, string lowerQuery, out PlanningResult plan)
    {
        plan = new PlanningResult();
        if (!ContainsRegionalIntent(lowerQuery) || ContainsSchedulerIntent(lowerQuery))
        {
            return false;
        }

        var parameters = ExtractWeatherParameters(query);
        if (ContainsHistoricalIntent(lowerQuery) ||
            string.Equals(GetStringParameter(parameters, "timeType"), "historical", StringComparison.OrdinalIgnoreCase))
        {
            plan = new PlanningResult
            {
                IsSuccess = false,
                OriginalQuery = query,
                Error = "当前区域能力第一阶段仅支持区域预报，暂不支持区域历史观测查询。",
                Reasoning = "Regional forecast skeleton does not support historical regional workflows yet."
            };
            return true;
        }

        if (!TryExtractRegionParameters(query, lowerQuery, out var regionParameters, out var regionLabel))
        {
            return false;
        }

        foreach (var pair in regionParameters)
        {
            parameters[pair.Key] = pair.Value;
        }

        if (!TryValidateRegionalForecastCapability(query, parameters, regionLabel, out plan))
        {
            return true;
        }

        var regionalViewMode = ResolveRegionalViewMode(lowerQuery);
        if (!TryValidateRegionalDeliveryMode(query, regionalViewMode, regionLabel, out plan))
        {
            return true;
        }

        parameters["regionalViewMode"] = regionalViewMode;
        parameters["regionalProcessingMode"] = regionalViewMode;
        parameters["timeType"] = "forecast";
        parameters["includeSubregions"] = regionalViewMode == "regional_ranking";
        parameters["days"] = GetIntParameter(parameters, "days") ?? 3;

        var rankingTopN = TryExtractTopN(query, out var topN) ? topN : regionalViewMode == "regional_ranking" ? 10 : (int?)null;
        if (rankingTopN.HasValue)
        {
            parameters["topN"] = rankingTopN.Value;
        }

        var description = regionalViewMode switch
        {
            "regional_ranking" => $"查询{regionLabel}区域预报排行",
            "regional_timeseries" => $"查询{regionLabel}区域预报时间序列",
            "regional_snapshot" => $"查询{regionLabel}区域预报网格快照",
            _ => $"查询{regionLabel}区域预报概况"
        };

        plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = query,
            Reasoning = "Rule-based regional forecast workflow plan",
            Steps =
            [
                new ExecutionStep
                {
                    Order = 1,
                    Description = description,
                    PluginName = "RegionalWeatherPlugin",
                    Parameters = parameters
                }
            ]
        };

        return true;
    }

    private bool TryValidateRegionalForecastCapability(
        string query,
        IReadOnlyDictionary<string, object> parameters,
        string regionLabel,
        out PlanningResult plan)
    {
        plan = new PlanningResult();
        if (_weatherCapabilityProvider is null)
        {
            return true;
        }

        var capability = _weatherCapabilityProvider.GetRegionalForecastCapability();
        if (!capability.Enabled)
        {
            plan = new PlanningResult
            {
                IsSuccess = false,
                OriginalQuery = query,
                Error = "当前未启用区域预报能力，请先配置并启用支持区域查询的数据源。",
                Reasoning = "Regional forecast capability is disabled by capability matrix."
            };
            return false;
        }

        var regionType = GetStringParameter(parameters, "regionType");
        if (!string.IsNullOrWhiteSpace(regionType) &&
            !capability.SupportedRegionTypes.Contains(regionType, StringComparer.OrdinalIgnoreCase))
        {
            plan = new PlanningResult
            {
                IsSuccess = false,
                OriginalQuery = query,
                Error = $"当前区域预报暂不支持 {regionLabel} 使用的区域类型：{regionType}。",
                Reasoning = $"Regional forecast capability does not support region type '{regionType}'."
            };
            return false;
        }

        var requestedElements = GetStringArrayParameter(parameters, "requiredParameters");
        if (requestedElements.Count == 0)
        {
            return true;
        }

        var supportedElements = _weatherCapabilityProvider.GetSupportedRegionalElementsForTimeType("Forecast");
        var unsupportedElements = requestedElements
            .Where(element => !supportedElements.Contains(element, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static item => item, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (unsupportedElements.Length == 0)
        {
            return true;
        }

        plan = new PlanningResult
        {
            IsSuccess = false,
            OriginalQuery = query,
            Error = $"当前区域预报暂不支持这些要素：{string.Join("、", unsupportedElements)}。",
            Reasoning = $"Regional forecast capability does not support requested elements [{string.Join(", ", unsupportedElements)}]."
        };
        return false;
    }

    private bool TryValidateRegionalDeliveryMode(
        string query,
        string regionalViewMode,
        string regionLabel,
        out PlanningResult plan)
    {
        plan = new PlanningResult();
        if (_weatherCapabilityProvider is null)
        {
            return true;
        }

        var capability = _weatherCapabilityProvider.GetRegionalForecastCapability();
        if (capability.SupportedDeliveryModes.Contains(regionalViewMode, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        plan = new PlanningResult
        {
            IsSuccess = false,
            OriginalQuery = query,
            Error = $"当前区域预报暂不支持 {regionLabel} 的交付模式：{regionalViewMode}。",
            Reasoning = $"Regional forecast capability does not support delivery mode '{regionalViewMode}'."
        };
        return false;
    }

    private static bool TryBuildRuleBasedPlan(string query, out PlanningResult plan)
    {
        plan = new PlanningResult();
        var lowerQuery = query.ToLowerInvariant();
        if (!ContainsWeatherIntent(lowerQuery) || ContainsSchedulerIntent(lowerQuery))
        {
            return false;
        }

        var cityQueries = ExtractCityWeatherQueries(query);
        var explicitDates = ExtractExplicitDatePoints(query, DateTime.Now.Date);
        if (cityQueries.Count < 2)
        {
            if (cityQueries.Count == 1 && explicitDates.Count >= 2
                && TryBuildSingleCityMultiDateWeatherPlan(query, lowerQuery, cityQueries[0].City, explicitDates, out plan))
            {
                return true;
            }

            if (TryBuildSingleDatasetChartPlan(query, lowerQuery, cityQueries, out plan))
            {
                return true;
            }

            if (TryBuildSingleDatasetAnalysisPlan(query, lowerQuery, cityQueries, out plan))
            {
                return true;
            }

            if (TryBuildSingleDatasetWeatherPlan(query, lowerQuery, cityQueries, out plan))
            {
                return true;
            }

            return false;
        }

        var steps = new List<ExecutionStep>();
        var sharedWeatherParameters = ExtractWeatherParameters(query);
        var isHistoricalWorkflow = ContainsHistoricalIntent(lowerQuery);
        var sharedDisplayTimeText = ResolveDisplayTimeText(sharedWeatherParameters);
        foreach (var cityQuery in cityQueries)
        {
            var parameters = ExtractWeatherParameters(cityQuery.ContextText);
            MergeSharedWeatherParameters(parameters, sharedWeatherParameters, string.IsNullOrWhiteSpace(cityQuery.DisplayTimeText));
            parameters["city"] = cityQuery.City;
            parameters["comparisonEnabled"] = ContainsComparisonIntent(lowerQuery);
            var displayTimeText = string.IsNullOrWhiteSpace(cityQuery.DisplayTimeText) ? sharedDisplayTimeText : cityQuery.DisplayTimeText;

            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = isHistoricalWorkflow
                    ? $"查询{cityQuery.City}{displayTimeText}历史天气"
                    : $"查询{cityQuery.City}{displayTimeText}天气",
                PluginName = "WeatherPlugin",
                Parameters = parameters
            });
        }

        var multiDatasetAnalysisType = ResolveMultiDatasetAnalysisType(lowerQuery);
        if (multiDatasetAnalysisType != null)
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = BuildMultiDatasetAnalysisDescription(multiDatasetAnalysisType),
                PluginName = "ComparePlugin",
                Parameters = new Dictionary<string, object>
                {
                    ["comparisonElements"] = new[] { ResolveAnalysisElement(lowerQuery) },
                    ["analysisType"] = multiDatasetAnalysisType
                }
            });
        }

        if (ContainsChartIntent(lowerQuery))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = "生成天气对比图",
                PluginName = "ChartPlugin",
                Parameters = BuildChartParameters(query, lowerQuery, analysisElement: ResolveAnalysisElement(lowerQuery))
            });
        }

        if (ContainsReportIntent(lowerQuery) || multiDatasetAnalysisType != null)
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = multiDatasetAnalysisType == null ? "生成天气对比报告" : "生成天气分析报告",
                PluginName = "ReportPlugin"
            });
        }

        if (ContainsExportIntent(lowerQuery))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = "导出天气数据文件",
                PluginName = "ExportPlugin",
                Parameters = new Dictionary<string, object>
                {
                    ["format"] = lowerQuery.Contains("json") ? "json" : "csv"
                    ,
                    ["exportTarget"] = multiDatasetAnalysisType is null or "comparison" ? "hourly_comparison" : "analysis_metrics"
                }
            });
        }

        plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = query,
            Reasoning = "Rule-based multi-city weather workflow plan",
            Steps = steps
        };

        return steps.Count > 0;
    }

    private static void MergeSharedWeatherParameters(
        Dictionary<string, object> cityParameters,
        IReadOnlyDictionary<string, object> sharedParameters,
        bool applySharedTimeRange)
    {
        foreach (var key in new[] { "comparisonEnabled", "comparisonGranularity", "comparisonDimension", "comparisonElements", "requiredParameters", "artifacts" })
        {
            if (!cityParameters.ContainsKey(key) && sharedParameters.TryGetValue(key, out var sharedValue))
            {
                cityParameters[key] = sharedValue;
            }
        }

        if (!applySharedTimeRange)
        {
            return;
        }

        foreach (var key in new[] { "timeType", "startTime", "endTime", "days", "timeRangeMode", "relativePreset" })
        {
            if (sharedParameters.TryGetValue(key, out var sharedValue))
            {
                cityParameters[key] = sharedValue;
            }
        }
    }

    private static string ResolveDisplayTimeText(IReadOnlyDictionary<string, object> parameters)
    {
        var relativePreset = parameters.TryGetValue("relativePreset", out var value) ? value?.ToString() : null;
        return relativePreset switch
        {
            "last_week" => "上周",
            "last_7_days" => "最近7天",
            "yesterday" => "昨天",
            _ => string.Empty
        };
    }

    private static bool TryBuildSingleDatasetAnalysisPlan(string query, string lowerQuery, IReadOnlyList<CityWeatherQuery> cityQueries, out PlanningResult plan)
    {
        plan = new PlanningResult();
        if (!ContainsSingleDatasetAnalysisIntent(lowerQuery))
        {
            return false;
        }

        var analysisCity = cityQueries.FirstOrDefault()?.City
            ?? LocationCatalog.ResolveCanonicalCityName(KnownCities.FirstOrDefault(query.Contains));
        var weatherParameters = ExtractWeatherParameters(query);
        if (!string.IsNullOrWhiteSpace(analysisCity))
        {
            weatherParameters["city"] = analysisCity;
        }

        var analysisType = ResolveAnalysisType(lowerQuery);
        var analysisElement = ResolveAnalysisElement(lowerQuery);
        var steps = new List<ExecutionStep>
        {
            new()
            {
                Order = 1,
                Description = !string.IsNullOrWhiteSpace(analysisCity)
                    ? $"查询{analysisCity}统计分析所需天气数据"
                    : "查询统计分析所需天气数据",
                PluginName = "WeatherPlugin",
                Parameters = weatherParameters
            },
            new()
            {
                Order = 2,
                Description = BuildAnalysisDescription(analysisCity, analysisType),
                PluginName = "AnalysisPlugin",
                Parameters = BuildAnalysisParameters(analysisType, analysisElement, query)
            }
        };

        if (ContainsChartIntent(lowerQuery))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = "生成统计分析图表",
                PluginName = "ChartPlugin",
                Parameters = BuildChartParameters(query, lowerQuery, analysisType, analysisElement)
            });
        }

        if (ContainsReportIntent(lowerQuery))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = "生成统计分析报告",
                PluginName = "ReportPlugin"
            });
        }

        if (ContainsExportIntent(lowerQuery))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = "导出统计分析结果文件",
                PluginName = "ExportPlugin",
                Parameters = new Dictionary<string, object>
                {
                    ["format"] = lowerQuery.Contains("json") ? "json" : "csv",
                    ["exportTarget"] = analysisType == "comparison" ? "hourly_comparison" : "analysis_metrics"
                }
            });
        }

        plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = query,
            Reasoning = "Rule-based single-dataset weather analysis plan",
            Steps = steps
        };
        return true;
    }

    private static bool TryBuildSingleCityMultiDateWeatherPlan(
        string query,
        string lowerQuery,
        string city,
        IReadOnlyList<DateTime> explicitDates,
        out PlanningResult plan)
    {
        plan = new PlanningResult();
        if (!ContainsReportIntent(lowerQuery) && !ContainsComparisonIntent(lowerQuery) && !query.Contains('和'))
        {
            return false;
        }

        var distinctDates = explicitDates
            .Select(static item => item.Date)
            .Distinct()
            .OrderBy(static item => item)
            .ToList();

        if (distinctDates.Count < 2)
        {
            return false;
        }

        var steps = new List<ExecutionStep>();
        foreach (var date in distinctDates)
        {
            var parameters = ExtractWeatherParameters($"{city}{date:yyyy年M月d日}天气");
            parameters["city"] = city;
            parameters["startTime"] = date.ToString("O");
            parameters["endTime"] = date.ToString("O");
            parameters["days"] = 1;
            parameters["timeRangeMode"] = "explicit_range";
            parameters["timeType"] = date < DateTime.Now.Date ? "historical"
                : date > DateTime.Now.Date ? "forecast"
                : "realtime";
            parameters.Remove("relativePreset");

            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = $"查询{city}{date:yyyy年M月d日}的天气数据",
                PluginName = "WeatherPlugin",
                Parameters = parameters
            });
        }

        if (ContainsReportIntent(lowerQuery) || ContainsComparisonIntent(lowerQuery))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = "生成多日期天气对比报告",
                PluginName = "ReportPlugin"
            });
        }

        plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = query,
            Reasoning = "Rule-based single-city multi-date weather workflow plan",
            Steps = steps
        };
        return true;
    }

    private static bool TryBuildSingleDatasetWeatherPlan(string query, string lowerQuery, IReadOnlyList<CityWeatherQuery> cityQueries, out PlanningResult plan)
    {
        plan = new PlanningResult();
        var weatherParameters = ExtractWeatherParameters(query);
        var weatherCity = cityQueries.FirstOrDefault()?.City
            ?? LocationCatalog.ResolveCanonicalCityName(KnownCities.FirstOrDefault(query.Contains))
            ?? GetStringParameter(weatherParameters, "city");
        var hasCoordinates = weatherParameters.ContainsKey("latitude") && weatherParameters.ContainsKey("longitude");
        if (string.IsNullOrWhiteSpace(weatherCity) && !hasCoordinates)
        {
            return false;
        }

        var needsStructuredFollowUp = ContainsReportIntent(lowerQuery)
            || ContainsExportIntent(lowerQuery)
            || ContainsChartIntent(lowerQuery);
        if (!string.IsNullOrWhiteSpace(weatherCity))
        {
            weatherParameters["city"] = weatherCity;
        }

        var targetLabel = !string.IsNullOrWhiteSpace(weatherCity)
            ? weatherCity
            : $"{weatherParameters["latitude"]},{weatherParameters["longitude"]}";

        var steps = new List<ExecutionStep>
        {
            new()
            {
                Order = 1,
                Description = $"查询{targetLabel}天气",
                PluginName = "WeatherPlugin",
                Parameters = weatherParameters
            }
        };

        if (ContainsChartIntent(lowerQuery))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = BuildChartStepDescription(ResolveRequestedChartType(lowerQuery), weatherCity ?? targetLabel),
                PluginName = "ChartPlugin",
                Parameters = BuildChartParameters(query, lowerQuery, analysisElement: ResolveAnalysisElement(lowerQuery))
            });
        }

        if (ContainsReportIntent(lowerQuery))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = "生成天气报告",
                PluginName = "ReportPlugin"
            });
        }

        if (ContainsExportIntent(lowerQuery))
        {
            steps.Add(new ExecutionStep
            {
                Order = steps.Count + 1,
                Description = "导出天气结果文件",
                PluginName = "ExportPlugin",
                Parameters = new Dictionary<string, object>
                {
                    ["format"] = lowerQuery.Contains("json") ? "json" : "csv",
                    ["exportTarget"] = "raw_hourly_weather"
                }
            });
        }

        plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = query,
            Reasoning = needsStructuredFollowUp
                ? "Rule-based single-city weather workflow plan"
                : "Rule-based single-target weather query plan",
            Steps = steps
        };
        return true;
    }

    private static string? GetStringParameter(IReadOnlyDictionary<string, object> parameters, string key)
    {
        return parameters.TryGetValue(key, out var value) ? value?.ToString() : null;
    }

    private static IReadOnlyList<string> GetStringArrayParameter(IReadOnlyDictionary<string, object> parameters, string key)
    {
        if (!parameters.TryGetValue(key, out var value) || value is null)
        {
            return [];
        }

        return value switch
        {
            string text when !string.IsNullOrWhiteSpace(text) => [text],
            string[] items => items.Where(static item => !string.IsNullOrWhiteSpace(item)).ToArray(),
            IEnumerable<string> items => items.Where(static item => !string.IsNullOrWhiteSpace(item)).ToArray(),
            IEnumerable<object> items => items.Select(static item => item?.ToString())
                .Where(static item => !string.IsNullOrWhiteSpace(item))
                .Cast<string>()
                .ToArray(),
            _ => []
        };
    }

    private static int? GetIntParameter(IReadOnlyDictionary<string, object> parameters, string key)
    {
        if (!parameters.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            int intValue => intValue,
            long longValue => (int)longValue,
            double doubleValue => (int)doubleValue,
            string text when int.TryParse(text, out var parsed) => parsed,
            _ => null
        };
    }

    private static bool TryBuildSingleDatasetChartPlan(string query, string lowerQuery, IReadOnlyList<CityWeatherQuery> cityQueries, out PlanningResult plan)
    {
        plan = new PlanningResult();
        if (!ContainsChartIntent(lowerQuery) || ContainsSingleDatasetAnalysisIntent(lowerQuery) || ContainsComparisonIntent(lowerQuery))
        {
            return false;
        }

        var chartType = ResolveRequestedChartType(lowerQuery);
        if (chartType != "gauge_card" && chartType != "line_chart" && chartType != "pie_chart" && chartType != "histogram_chart")
        {
            return false;
        }

        var chartCity = cityQueries.FirstOrDefault()?.City
            ?? LocationCatalog.ResolveCanonicalCityName(KnownCities.FirstOrDefault(query.Contains));
        var weatherParameters = ExtractWeatherParameters(query);
        if (!string.IsNullOrWhiteSpace(chartCity))
        {
            weatherParameters["city"] = chartCity;
        }

        var analysisElement = ResolveAnalysisElement(lowerQuery);
        var steps = new List<ExecutionStep>
        {
            new()
            {
                Order = 1,
                Description = !string.IsNullOrWhiteSpace(chartCity)
                    ? $"查询{chartCity}图表展示所需天气数据"
                    : "查询图表展示所需天气数据",
                PluginName = "WeatherPlugin",
                Parameters = weatherParameters
            },
            new()
            {
                Order = 2,
                Description = BuildChartStepDescription(chartType, chartCity),
                PluginName = "ChartPlugin",
                Parameters = BuildChartParameters(query, lowerQuery, analysisElement: analysisElement)
            }
        };

        plan = new PlanningResult
        {
            IsSuccess = true,
            OriginalQuery = query,
            Reasoning = "Rule-based single-dataset chart visualization plan",
            Steps = steps
        };

        return true;
    }

    private static Dictionary<string, object> ExtractWeatherParameters(string query)
    {
        var parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var lowerQuery = query.ToLowerInvariant();
        var today = DateTime.Now.Date;

        if (TryExtractTimeRange(query, today, out var startTime, out var endTime))
        {
            parameters["timeType"] = endTime < today ? "historical" : "forecast";
            parameters["days"] = Math.Max((endTime.Date - startTime.Date).Days + 1, 1);
            parameters["startTime"] = startTime.ToString("O");
            parameters["endTime"] = endTime.ToString("O");
            parameters["timeRangeMode"] = "explicit_range";
        }
        else if (TryExtractCalendarMonthRange(query, today, out startTime, out endTime, out var relativePreset))
        {
            parameters["timeType"] = endTime < today ? "historical" : "forecast";
            parameters["days"] = Math.Max((endTime.Date - startTime.Date).Days + 1, 1);
            parameters["startTime"] = startTime.ToString("O");
            parameters["endTime"] = endTime.ToString("O");
            parameters["timeRangeMode"] = "calendar_period";
            parameters["relativePreset"] = relativePreset;
        }
        else if (TryExtractSingleTimePoint(query, today, out var singlePoint))
        {
            parameters["timeType"] = singlePoint < DateTime.Now ? "historical"
                : singlePoint > DateTime.Now ? "forecast"
                : "realtime";
            parameters["days"] = 1;
            parameters["startTime"] = singlePoint.Date.ToString("O");
            parameters["endTime"] = singlePoint.Date.ToString("O");
            parameters["timeRangeMode"] = "single_time_point";
            parameters["processingMode"] = "fixed_time_slice";
            parameters["fixedTimeSlice"] = singlePoint.ToString("HH:mm");
            var singlePointPreset = ResolveRelativePresetForSingleTimePoint(query);
            if (!string.IsNullOrWhiteSpace(singlePointPreset))
            {
                parameters["relativePreset"] = singlePointPreset;
            }
        }
        else if (TryExtractSingleDatePoint(query, today, out var singleDate))
        {
            parameters["timeType"] = singleDate.Date < today ? "historical"
                : singleDate.Date > today ? "forecast"
                : "realtime";
            parameters["days"] = 1;
            parameters["startTime"] = singleDate.Date.ToString("O");
            parameters["endTime"] = singleDate.Date.ToString("O");
            parameters["timeRangeMode"] = "explicit_range";
        }
        else if (lowerQuery.Contains("上周"))
        {
            var (weekStart, weekEnd) = GetLastFullWeekRange(today);
            parameters["timeType"] = "historical";
            parameters["days"] = 7;
            parameters["startTime"] = weekStart.ToString("O");
            parameters["endTime"] = weekEnd.ToString("O");
            parameters["timeRangeMode"] = "calendar_period";
            parameters["relativePreset"] = "last_week";
        }
        else if (lowerQuery.Contains("最近7天") || lowerQuery.Contains("最近七天"))
        {
            parameters["timeType"] = "historical";
            parameters["days"] = 7;
            parameters["startTime"] = today.AddDays(-6).ToString("O");
            parameters["endTime"] = today.ToString("O");
            parameters["timeRangeMode"] = "relative_period";
            parameters["relativePreset"] = "last_7_days";
        }
        else if (lowerQuery.Contains("昨天") || lowerQuery.Contains("昨日"))
        {
            var targetDate = today.AddDays(-1);
            parameters["timeType"] = "historical";
            parameters["days"] = 1;
            parameters["startTime"] = targetDate.ToString("O");
            parameters["endTime"] = targetDate.ToString("O");
            parameters["timeRangeMode"] = "relative_period";
            parameters["relativePreset"] = "yesterday";
        }
        else if (lowerQuery.Contains("明日") || lowerQuery.Contains("明天"))
        {
            var targetDate = today.AddDays(1);
            parameters["timeType"] = "forecast";
            parameters["days"] = 1;
            parameters["startTime"] = targetDate.ToString("O");
            parameters["endTime"] = targetDate.ToString("O");
            parameters["timeRangeMode"] = "relative_period";
        }
        else if (lowerQuery.Contains("后天"))
        {
            var targetDate = today.AddDays(2);
            parameters["timeType"] = "forecast";
            parameters["days"] = 1;
            parameters["startTime"] = targetDate.ToString("O");
            parameters["endTime"] = targetDate.ToString("O");
            parameters["timeRangeMode"] = "relative_period";
        }
        else if (lowerQuery.Contains("今天") || lowerQuery.Contains("今日"))
        {
            parameters["timeType"] = "realtime";
            parameters["days"] = 1;
            parameters["startTime"] = today.ToString("O");
            parameters["endTime"] = today.ToString("O");
            parameters["timeRangeMode"] = "relative_period";
        }
        else if (TryExtractRelativeHistoricalWindowDays(query, out var requestedHistoricalDays))
        {
            parameters["timeType"] = "historical";
            parameters["days"] = requestedHistoricalDays;
            parameters["startTime"] = today.AddDays(-requestedHistoricalDays + 1).ToString("O");
            parameters["endTime"] = today.ToString("O");
            parameters["timeRangeMode"] = "relative_period";
            parameters["relativePreset"] = $"past_{requestedHistoricalDays}_days";
        }
        else if (lowerQuery.Contains("历史") || lowerQuery.Contains("过去") || lowerQuery.Contains("上周") || lowerQuery.Contains("去年"))
        {
            parameters["timeType"] = "historical";
            parameters["days"] = lowerQuery.Contains("去年") ? 365 : 7;
        }
        else if (ContainsSingleDatasetAnalysisIntent(lowerQuery))
        {
            parameters["timeType"] = "historical";
            parameters["days"] = 7;
            parameters["startTime"] = today.AddDays(-6).ToString("O");
            parameters["endTime"] = today.ToString("O");
            parameters["timeRangeMode"] = "relative_period";
        }
        else if (TryExtractRelativeForecastWindowDays(query, out var requestedForecastDays))
        {
            parameters["timeType"] = "forecast";
            parameters["days"] = requestedForecastDays;
            parameters["startTime"] = today.ToString("O");
            parameters["endTime"] = today.AddDays(requestedForecastDays - 1).ToString("O");
            parameters["timeRangeMode"] = "relative_period";
            parameters["relativePreset"] = $"forecast_{requestedForecastDays}_days";
        }
        else if (lowerQuery.Contains("预报") || lowerQuery.Contains("未来") || lowerQuery.Contains("下周"))
        {
            parameters["timeType"] = "forecast";
            parameters["days"] = lowerQuery.Contains("下周") ? 7 : 3;
        }
        else
        {
            parameters["timeType"] = "realtime";
            parameters["days"] = 1;
        }

        var city = LocationCatalog.ResolveCanonicalCityName(KnownCities.FirstOrDefault(query.Contains));
        if (!string.IsNullOrWhiteSpace(city))
        {
            parameters["city"] = city;
        }
        else if (TryExtractCoordinates(query, out var latitude, out var longitude))
        {
            parameters["latitude"] = latitude;
            parameters["longitude"] = longitude;
            parameters["city"] = $"{latitude.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)},{longitude.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}";
        }

        var requiredParameters = new List<string>();
        if (lowerQuery.Contains("湿度")) requiredParameters.Add("humidity");
        if (lowerQuery.Contains("气压")) requiredParameters.Add("pressure");
        if (lowerQuery.Contains("风")) requiredParameters.Add("wind_speed");
        if (lowerQuery.Contains("降水") || lowerQuery.Contains("下雨")) requiredParameters.Add("precipitation");
        if (lowerQuery.Contains("体感") || lowerQuery.Contains("体感温度")) requiredParameters.Add("apparent_temperature");
        if (lowerQuery.Contains("露点")) requiredParameters.Add("dew_point");
        if (lowerQuery.Contains("热指数")) requiredParameters.Add("heat_index");
        if (lowerQuery.Contains("风寒")) requiredParameters.Add("wind_chill");
        if (lowerQuery.Contains("能见度")) requiredParameters.Add("visibility");
        if (lowerQuery.Contains("紫外线") || lowerQuery.Contains("uv")) requiredParameters.Add("uv_index");
        if (lowerQuery.Contains("云量") || lowerQuery.Contains("云层") || lowerQuery.Contains("云覆盖")) requiredParameters.Add("cloud_cover");
        if (lowerQuery.Contains("空气质量") || lowerQuery.Contains("aqi")) requiredParameters.Add("air_quality");
        if (lowerQuery.Contains("花粉")) requiredParameters.Add("pollen");
        if (lowerQuery.Contains("蒸散") || lowerQuery.Contains("蒸散量") || lowerQuery.Contains("et0")) requiredParameters.Add("evapotranspiration");
        if (requiredParameters.Count > 0)
        {
            parameters["requiredParameters"] = requiredParameters.ToArray();
        }

        if (ContainsComparisonIntent(lowerQuery))
        {
            parameters["comparisonEnabled"] = true;
            parameters["comparisonGranularity"] = "hourly";
            parameters["comparisonDimension"] = "city";
            parameters["comparisonElements"] = new[] { "temperature" };
        }
        else if (ContainsSingleDatasetAnalysisIntent(lowerQuery))
        {
            parameters["comparisonEnabled"] = false;
            parameters["comparisonGranularity"] = "hourly";
            parameters["comparisonDimension"] = "city";
            parameters["comparisonElements"] = new[] { ResolveAnalysisElement(lowerQuery) };
        }

        if (ContainsChartIntent(lowerQuery))
        {
            parameters["artifacts"] = new[] { "summary", "json", "csv", "chart_png" };
        }

        var processing = WeatherTaskRequestFactory.InferProcessingOptions(query);
        if (!string.IsNullOrWhiteSpace(processing.Mode) &&
            !string.Equals(processing.Mode, "raw", StringComparison.OrdinalIgnoreCase))
        {
            parameters["processingMode"] = processing.Mode;
        }

        if (!string.IsNullOrWhiteSpace(processing.FixedTimeSlice))
        {
            parameters["fixedTimeSlice"] = processing.FixedTimeSlice!;
        }

        if (!string.IsNullOrWhiteSpace(processing.RequestedAggregation))
        {
            parameters["requestedAggregation"] = processing.RequestedAggregation!;
        }

        if (string.Equals(processing.Mode, "aggregate_daily", StringComparison.OrdinalIgnoreCase))
        {
            parameters["granularity"] = "daily";
        }
        else if (string.Equals(processing.Mode, "aggregate_weekly", StringComparison.OrdinalIgnoreCase))
        {
            parameters["granularity"] = "weekly";
        }

        var unitPreferences = WeatherTaskRequestFactory.InferUnitPreferences(query, requiredParameters);
        if (unitPreferences.PreferredUnitByElement.Count > 0)
        {
            parameters["preferredUnits"] = new Dictionary<string, string>(unitPreferences.PreferredUnitByElement, StringComparer.OrdinalIgnoreCase);
            parameters["applyUnitsToArtifacts"] = unitPreferences.ApplyToArtifacts;
            parameters["applyUnitsToVisualizations"] = unitPreferences.ApplyToVisualizations;
            parameters["applyUnitsToSummaries"] = unitPreferences.ApplyToSummaries;
        }

        return parameters;
    }

    private static Dictionary<string, object> BuildChartParameters(
        string query,
        string lowerQuery,
        string? analysisType = null,
        string? analysisElement = null)
    {
        var chartType = ResolveRequestedChartType(lowerQuery);

        var outputMode = lowerQuery.Contains("像前端", StringComparison.Ordinal)
            ? "interactive"
            : ContainsExportIntent(lowerQuery) || lowerQuery.Contains("发给我", StringComparison.Ordinal)
                ? "both"
                : "interactive";

        return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["chartType"] = chartType,
            ["outputMode"] = outputMode,
            ["metric"] = analysisElement ?? ResolveAnalysisElement(lowerQuery),
            ["analysisType"] = analysisType ?? ResolveAnalysisType(lowerQuery)
        };
    }

    private static string ResolveRequestedChartType(string lowerQuery)
    {
        return lowerQuery.Contains("直方图", StringComparison.Ordinal) || lowerQuery.Contains("柱状图", StringComparison.Ordinal)
            ? "histogram_chart"
            : lowerQuery.Contains("饼图", StringComparison.Ordinal)
            ? "pie_chart"
            : lowerQuery.Contains("仪表盘", StringComparison.Ordinal) || lowerQuery.Contains("表盘", StringComparison.Ordinal)
                ? "gauge_card"
                : lowerQuery.Contains("折线图", StringComparison.Ordinal) || lowerQuery.Contains("趋势图", StringComparison.Ordinal)
                    ? "line_chart"
                    : "line_chart";
    }

    private static UnsupportedChartRequest? DetectUnsupportedChartRequest(string lowerQuery)
    {
        if (lowerQuery.Contains("散点图", StringComparison.Ordinal))
        {
            return new UnsupportedChartRequest("散点图", "当前暂不支持“散点图”。建议改用折线图查看趋势，或改用直方图查看分布。");
        }

        if (lowerQuery.Contains("热力图", StringComparison.Ordinal))
        {
            return new UnsupportedChartRequest("热力图", "当前暂不支持“热力图”。建议先改用折线图、直方图或表格查看同一组数据。");
        }

        if (lowerQuery.Contains("箱线图", StringComparison.Ordinal))
        {
            return new UnsupportedChartRequest("箱线图", "当前暂不支持“箱线图”。建议先改用直方图查看分布，或改用折线图查看变化趋势。");
        }

        if (lowerQuery.Contains("雷达图", StringComparison.Ordinal))
        {
            return new UnsupportedChartRequest("雷达图", "当前暂不支持“雷达图”。建议先改用仪表卡展示单指标状态，或改用折线图展示趋势。");
        }

        if (lowerQuery.Contains("气泡图", StringComparison.Ordinal))
        {
            return new UnsupportedChartRequest("气泡图", "当前暂不支持“气泡图”。建议先改用折线图或直方图展示相同数据。");
        }

        if (lowerQuery.Contains("地图", StringComparison.Ordinal) || lowerQuery.Contains("地理图", StringComparison.Ordinal))
        {
            return new UnsupportedChartRequest("地图", "当前暂不支持“地图”类可视化。建议先改用折线图、饼图或结果表格查看数据。");
        }

        return null;
    }

    private static string BuildChartStepDescription(string chartType, string? city)
    {
        var cityPrefix = string.IsNullOrWhiteSpace(city) ? string.Empty : $"{city}";
        return chartType switch
        {
            "gauge_card" => $"{cityPrefix}天气仪表盘展示",
            "pie_chart" => $"{cityPrefix}天气饼图展示",
            "histogram_chart" => $"{cityPrefix}天气直方图展示",
            _ => $"{cityPrefix}天气折线图展示"
        };
    }

    private static void EnrichWeatherStepParameters(IEnumerable<ExecutionStep> steps, string query)
    {
        var extracted = ExtractWeatherParameters(query);
        foreach (var step in steps.Where(static step => string.Equals(step.PluginName, "WeatherPlugin", StringComparison.OrdinalIgnoreCase)))
        {
            step.Parameters ??= new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            foreach (var key in new[] { "city", "latitude", "longitude", "timeType", "startTime", "endTime", "days", "requiredParameters", "relativePreset", "timeRangeMode", "comparisonEnabled", "comparisonGranularity", "comparisonDimension", "comparisonElements", "artifacts", "granularity", "processingMode", "fixedTimeSlice", "requestedAggregation", "preferredUnits", "applyUnitsToArtifacts", "applyUnitsToVisualizations", "applyUnitsToSummaries" })
            {
                if (extracted.TryGetValue(key, out var value))
                {
                    step.Parameters[key] = value;
                }
            }
        }
    }

    private static List<ExecutionStep> NormalizeAndDeduplicateSteps(IEnumerable<ExecutionStep> steps)
    {
        var uniqueSteps = new List<ExecutionStep>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var step in steps.OrderBy(step => step.Order))
        {
            step.Parameters ??= new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var key = BuildStepKey(step);
            if (!seenKeys.Add(key))
            {
                continue;
            }

            uniqueSteps.Add(step);
        }

        for (var i = 0; i < uniqueSteps.Count; i++)
        {
            uniqueSteps[i].Order = i + 1;
        }

        return uniqueSteps;
    }

    private static string BuildStepKey(ExecutionStep step)
    {
        var normalizedParameters = string.Join(
            "|",
            step.Parameters
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => $"{pair.Key}={NormalizeParameterValue(pair.Value)}"));

        return $"{step.PluginName.Trim()}::{normalizedParameters}";
    }

    private static string NormalizeParameterValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            string text => text.Trim(),
            IEnumerable<string> texts => string.Join(",", texts.OrderBy(text => text, StringComparer.OrdinalIgnoreCase)),
            Array array => string.Join(",", array.Cast<object?>().Select(NormalizeParameterValue)),
            _ => value.ToString()?.Trim() ?? string.Empty
        };
    }

    private static string BuildRawDataRef(string pluginName, string stepId)
    {
        var normalizedPluginName = string.IsNullOrWhiteSpace(pluginName)
            ? "plugin"
            : pluginName.Replace("Plugin", string.Empty, StringComparison.OrdinalIgnoreCase).ToLowerInvariant();

        return $"{normalizedPluginName}://step/{stepId}";
    }

    private static SummaryResult CreateSummaryResult(string summary, object? data)
    {
        var result = new SummaryResult { Content = summary };
        if (data == null)
        {
            return result;
        }

        var dataType = data.GetType();
        if (!string.Equals(dataType.Name, "WeatherQueryResult", StringComparison.Ordinal))
        {
            return result;
        }

        TryAddMetric(result.Metrics, "sourceName", data, dataType, "SourceName");
        TryAddMetric(result.Metrics, "queryMode", data, dataType, "TimeType");
        TryAddMetric(result.Metrics, "returnedPointCount", data, dataType, "ReturnedPointCount");
        TryAddMetric(result.Metrics, "requestedPointCount", data, dataType, "RequestedPointCount");
        TryAddMetric(result.Metrics, "hasCompleteCoverage", data, dataType, "HasCompleteCoverage");
        TryAddMetric(result.Metrics, "rawDataRefType", data, dataType, "ResultType");
        return result;
    }

    private static void TryAddMetric(Dictionary<string, object> metrics, string key, object instance, Type dataType, string propertyName)
    {
        var property = dataType.GetProperty(propertyName);
        var value = property?.GetValue(instance);
        if (value != null)
        {
            metrics[key] = value;
        }
    }

    private static bool TryExtractTimeRange(string query, DateTime baseDate, out DateTime startTime, out DateTime endTime)
    {
        startTime = default;
        endTime = default;

        foreach (var separator in RangeSeparators)
        {
            var separatorIndex = query.IndexOf(separator, StringComparison.Ordinal);
            if (separatorIndex < 0)
            {
                continue;
            }

            var left = query[..separatorIndex];
            var right = query[(separatorIndex + separator.Length)..];
            if (TryExtractDateTimeFromSegment(left, baseDate, preferLastMatch: true, out startTime)
                && TryExtractDateTimeFromSegment(right, baseDate, preferLastMatch: false, out endTime)
                && endTime >= startTime)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryExtractSingleDatePoint(string query, DateTime baseDate, out DateTime value)
    {
        return TryExtractDateTimeFromSegment(query, baseDate, preferLastMatch: false, out value);
    }

    private static bool TryExtractSingleTimePoint(string query, DateTime baseDate, out DateTime value)
    {
        value = default;
        if (WeatherTaskRequestFactory.TryExtractFixedTimeSlice(query, out _))
        {
            return false;
        }

        if (TryExtractRelativeHourOffsetTimePoint(query, out var relativeHourValue))
        {
            value = relativeHourValue;
            return true;
        }

        if (TryExtractDateToken(query, baseDate, out var date)
            && TryExtractClockTime(query, out var hour, out var minute))
        {
            value = date.AddHours(hour).AddMinutes(minute);
            return true;
        }

        if (TryExtractDateToken(query, baseDate, out date)
            && TryExtractApproximateClockTime(query, out hour, out minute))
        {
            value = date.AddHours(hour).AddMinutes(minute);
            return true;
        }

        if (!TryExtractDateTimeFromSegment(query, baseDate, preferLastMatch: false, out var candidate) || candidate.TimeOfDay == TimeSpan.Zero)
        {
            return false;
        }

        value = candidate;
        return true;
    }

    private static string? ResolveRelativePresetForSingleTimePoint(string query)
    {
        var lowerQuery = query.ToLowerInvariant();
        if (lowerQuery.Contains("昨天") || lowerQuery.Contains("昨日"))
        {
            return "yesterday";
        }

        if (lowerQuery.Contains("明日") || lowerQuery.Contains("明天"))
        {
            return "tomorrow";
        }

        if (lowerQuery.Contains("后天"))
        {
            return "day_after_tomorrow";
        }

        if (lowerQuery.Contains("今天") || lowerQuery.Contains("今日"))
        {
            return "today";
        }

        if (TryExtractRelativeHourOffset(query, out var hoursOffset))
        {
            return hoursOffset >= 0
                ? $"plus_{hoursOffset}_hours"
                : $"minus_{Math.Abs(hoursOffset)}_hours";
        }

        return null;
    }

    private static bool TryExtractRelativeHourOffsetTimePoint(string query, out DateTime value)
    {
        value = default;
        if (!TryExtractRelativeHourOffset(query, out var hoursOffset))
        {
            return false;
        }

        var now = DateTime.Now;
        var snapped = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Kind);
        value = snapped.AddHours(hoursOffset);
        return true;
    }

    private static bool TryExtractRelativeHourOffset(string query, out int hoursOffset)
    {
        hoursOffset = 0;
        var match = Regex.Match(
            query,
            @"(?<count>\d+|[一二两三四五六七八九十百]+)\s*个?\s*小时\s*(?<direction>后|之后|前)",
            RegexOptions.IgnoreCase);

        if (!match.Success || !TryParseChineseOrArabicNumber(match.Groups["count"].Value, out var count) || count <= 0)
        {
            return false;
        }

        hoursOffset = match.Groups["direction"].Value switch
        {
            "前" => -count,
            _ => count
        };

        return true;
    }

    private static bool TryExtractCalendarMonthRange(string query, DateTime baseDate, out DateTime startTime, out DateTime endTime, out string relativePreset)
    {
        startTime = default;
        endTime = default;
        relativePreset = string.Empty;

        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        var match = Regex.Match(
            query,
            @"(?:(?<year>\d{4})年|(?<relative>去年|今年|明年))\s*(?<month>\d{1,2})月(?!\d)",
            RegexOptions.IgnoreCase);

        if (!match.Success || !int.TryParse(match.Groups["month"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var month))
        {
            return false;
        }

        if (month < 1 || month > 12)
        {
            return false;
        }

        int year;
        if (int.TryParse(match.Groups["year"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var explicitYear))
        {
            year = explicitYear;
            relativePreset = $"calendar_month_{year}_{month:00}";
        }
        else
        {
            var relative = match.Groups["relative"].Value;
            year = relative switch
            {
                "去年" => baseDate.Year - 1,
                "明年" => baseDate.Year + 1,
                _ => baseDate.Year
            };

            relativePreset = relative switch
            {
                "去年" => $"last_year_month_{month:00}",
                "明年" => $"next_year_month_{month:00}",
                _ => $"this_year_month_{month:00}"
            };
        }

        startTime = new DateTime(year, month, 1, 0, 0, 0, baseDate.Kind);
        endTime = new DateTime(year, month, DateTime.DaysInMonth(year, month), 23, 0, 0, baseDate.Kind);
        return true;
    }

    private static IReadOnlyList<DateTime> ExtractExplicitDates(string query, DateTime baseDate)
    {
        var tokens = Regex.Matches(query, @"\d{4}年\d{1,2}月\d{1,2}日|\d{4}-\d{1,2}-\d{1,2}|\d{1,2}月\d{1,2}日")
            .Cast<Match>()
            .Select(static match => match.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var dates = new List<DateTime>(tokens.Count);
        foreach (var token in tokens)
        {
            if (TryResolveExplicitDateToken(token, baseDate, out var date))
            {
                dates.Add(date.Date);
            }
        }

        return dates;
    }

    private static bool TryResolveExplicitDateToken(string token, DateTime baseDate, out DateTime date)
    {
        date = default;

        if (DateTime.TryParseExact(
                token,
                "yyyy-M-d",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out var isoDate))
        {
            date = isoDate.Date;
            return true;
        }

        if (Regex.IsMatch(token, @"^\d{4}年\d{1,2}月\d{1,2}日$") || Regex.IsMatch(token, @"^\d{1,2}月\d{1,2}日$"))
        {
            date = ResolveDayOfMonth(token, baseDate).Date;
            return true;
        }

        return false;
    }

    private static bool TryExtractDateTimeFromSegment(string segment, DateTime baseDate, bool preferLastMatch, out DateTime value)
    {
        value = default;
        var extendedPattern = @"(?<date>\d{4}年\d{1,2}月\d{1,2}日|\d{1,2}月\d{1,2}日|今天|今日|昨天|昨日|明天|明日|后天|大后天|\d{1,2}日)?\s*(?<period>凌晨|早上|早晨|清晨|上午|中午|下午|傍晚|晚上|夜里|晚间)?\s*(?<hour>\d{1,2})?\s*(?:点|时|:)?\s*(?<minute>\d{1,2})?";
        var extendedMatches = Regex.Matches(segment, extendedPattern)
            .Cast<Match>()
            .Where(match => match.Success && IsMeaningfulTemporalMatch(match))
            .ToList();

        if (extendedMatches.Count > 0)
        {
            var orderedExtendedMatches = preferLastMatch ? extendedMatches.AsEnumerable().Reverse() : extendedMatches;
            foreach (var match in orderedExtendedMatches)
            {
                if (TryBuildDateTime(match, baseDate, out value))
                {
                    return true;
                }
            }
        }

        var pattern = @"(?<date>今天|今日|明天|明日|后天|\d{1,2}日)?\s*(?<period>凌晨|早上|早晨|清晨|上午|中午|下午|傍晚|晚上|夜里|晚间)?\s*(?<hour>\d{1,2})?\s*(?:点|时|:)?\s*(?<minute>\d{1,2})?";
        var matches = Regex.Matches(segment, pattern)
            .Cast<Match>()
            .Where(match => match.Success && IsMeaningfulTemporalMatch(match))
            .ToList();

        if (matches.Count == 0)
        {
            return false;
        }

        var orderedMatches = preferLastMatch ? matches.AsEnumerable().Reverse() : matches;
        foreach (var match in orderedMatches)
        {
            if (TryBuildDateTime(match, baseDate, out value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryExtractDateToken(string segment, DateTime baseDate, out DateTime date)
    {
        date = default;
        var match = Regex.Match(segment, @"(?<date>\d{4}年\d{1,2}月\d{1,2}日|\d{1,2}月\d{1,2}日|今天|今日|昨天|昨日|明天|明日|后天|大后天|\d{1,2}日)");
        if (!match.Success)
        {
            return false;
        }

        date = ResolveDateToken(match.Groups["date"].Value, baseDate);
        return true;
    }

    private static bool TryExtractClockTime(string segment, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        var match = Regex.Match(segment, @"(?<hour>\d{1,2})\s*(?:[:：时点](?<minute>\d{1,2}))?\s*(?:点|时)?");
        if (!match.Success || !int.TryParse(match.Groups["hour"].Value, out hour))
        {
            return false;
        }

        minute = match.Groups["minute"].Success && int.TryParse(match.Groups["minute"].Value, out var parsedMinute)
            ? parsedMinute
            : 0;
        return hour is >= 0 and <= 23 && minute is >= 0 and <= 59;
    }

    private static bool TryExtractApproximateClockTime(string segment, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        if (string.IsNullOrWhiteSpace(segment))
        {
            return false;
        }

        if (ContainsAny(segment, "中午", "noon"))
        {
            hour = 12;
            return true;
        }

        if (ContainsAny(segment, "凌晨"))
        {
            hour = 3;
            return true;
        }

        if (ContainsAny(segment, "清晨", "早晨", "早上", "上午", "morning"))
        {
            hour = 9;
            return true;
        }

        if (ContainsAny(segment, "下午", "afternoon"))
        {
            hour = 15;
            return true;
        }

        if (ContainsAny(segment, "傍晚", "evening"))
        {
            hour = 18;
            return true;
        }

        if (ContainsAny(segment, "晚上", "夜里", "晚间", "tonight"))
        {
            hour = 20;
            return true;
        }

        return false;
    }

    private static bool ContainsAny(string? value, params string[] tokens)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        foreach (var token in tokens)
        {
            if (!string.IsNullOrWhiteSpace(token) && value.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryBuildDateTime(Match match, DateTime baseDate, out DateTime value)
    {
        value = default;
        var dateToken = match.Groups["date"].Value;
        var periodToken = match.Groups["period"].Value;
        var hourToken = match.Groups["hour"].Value;
        var minuteToken = match.Groups["minute"].Value;

        if (string.IsNullOrWhiteSpace(dateToken) && string.IsNullOrWhiteSpace(hourToken))
        {
            return false;
        }

        var date = ResolveDateToken(dateToken, baseDate);
        var hour = 0;
        var minute = 0;

        if (!string.IsNullOrWhiteSpace(hourToken))
        {
            hour = int.Parse(hourToken);
            minute = string.IsNullOrWhiteSpace(minuteToken) ? 0 : int.Parse(minuteToken);
            hour = NormalizeHour(periodToken, hour);
        }

        value = date.AddHours(hour).AddMinutes(minute);
        return true;
    }

    private static bool IsMeaningfulTemporalMatch(Match match)
    {
        var dateToken = match.Groups["date"].Value;
        if (!string.IsNullOrWhiteSpace(dateToken))
        {
            return true;
        }

        var periodToken = match.Groups["period"].Value;
        if (!string.IsNullOrWhiteSpace(periodToken))
        {
            return true;
        }

        var value = match.Value;
        return value.Contains("点", StringComparison.Ordinal)
            || value.Contains("时", StringComparison.Ordinal)
            || value.Contains(':', StringComparison.Ordinal)
            || value.Contains('：', StringComparison.Ordinal);
    }

    private static DateTime ResolveDateToken(string dateToken, DateTime baseDate)
    {
        return dateToken switch
        {
            "今天" or "今日" or "" => baseDate,
            "昨天" or "昨日" => baseDate.AddDays(-1),
            "明天" or "明日" => baseDate.AddDays(1),
            "后天" => baseDate.AddDays(2),
            "大后天" => baseDate.AddDays(3),
            _ => ResolveDayOfMonth(dateToken, baseDate)
        };
    }

    private static DateTime ResolveDayOfMonth(string dateToken, DateTime baseDate)
    {
        var fullDateMatch = Regex.Match(dateToken, @"^(?<year>\d{4})年(?<month>\d{1,2})月(?<day>\d{1,2})日$");
        if (fullDateMatch.Success
            && int.TryParse(fullDateMatch.Groups["year"].Value, out var explicitYear)
            && int.TryParse(fullDateMatch.Groups["month"].Value, out var explicitMonth)
            && int.TryParse(fullDateMatch.Groups["day"].Value, out var explicitDay))
        {
            explicitDay = Math.Min(explicitDay, DateTime.DaysInMonth(explicitYear, explicitMonth));
            return new DateTime(explicitYear, explicitMonth, explicitDay);
        }

        var monthDayMatch = Regex.Match(dateToken, @"^(?<month>\d{1,2})月(?<day>\d{1,2})日$");
        if (monthDayMatch.Success
            && int.TryParse(monthDayMatch.Groups["month"].Value, out var month)
            && int.TryParse(monthDayMatch.Groups["day"].Value, out var monthDay))
        {
            var resolvedYear = baseDate.Year;
            if (month < baseDate.Month || (month == baseDate.Month && monthDay < baseDate.Day))
            {
                resolvedYear += 1;
            }

            monthDay = Math.Min(monthDay, DateTime.DaysInMonth(resolvedYear, month));
            return new DateTime(resolvedYear, month, monthDay);
        }

        var dayText = dateToken.Replace("日", string.Empty, StringComparison.Ordinal);
        if (!int.TryParse(dayText, out var day))
        {
            return baseDate;
        }

        var resolvedFallbackYear = baseDate.Year;
        var resolvedFallbackMonth = baseDate.Month;
        if (day < baseDate.Day)
        {
            var nextMonth = baseDate.AddMonths(1);
            resolvedFallbackYear = nextMonth.Year;
            resolvedFallbackMonth = nextMonth.Month;
        }

        day = Math.Min(day, DateTime.DaysInMonth(resolvedFallbackYear, resolvedFallbackMonth));
        return new DateTime(resolvedFallbackYear, resolvedFallbackMonth, day);
    }

    private static int NormalizeHour(string periodToken, int hour)
    {
        return periodToken switch
        {
            "中午" when hour is >= 1 and < 11 => hour + 12,
            "下午" or "傍晚" or "晚上" or "夜里" or "晚间" when hour < 12 => hour + 12,
            "凌晨" when hour == 12 => 0,
            _ => hour
        };
    }

    private static bool TryExtractCoordinates(string query, out double latitude, out double longitude)
    {
        latitude = default;
        longitude = default;

        var directionalPatterns = new[]
        {
            @"(?:东经|西经|经度|longitude)\s*(?<lon>-?\d+(?:\.\d+)?)\s*°?\s*(?<lonDir>[EeWw])?[\s,，、]*(?:北纬|南纬|纬度|latitude)\s*(?<lat>-?\d+(?:\.\d+)?)\s*°?\s*(?<latDir>[NnSs])?",
            @"(?:北纬|南纬|纬度|latitude)\s*(?<lat>-?\d+(?:\.\d+)?)\s*°?\s*(?<latDir>[NnSs])?[\s,，、]*(?:东经|西经|经度|longitude)\s*(?<lon>-?\d+(?:\.\d+)?)\s*°?\s*(?<lonDir>[EeWw])?"
        };

        foreach (var pattern in directionalPatterns)
        {
            var explicitMatch = Regex.Match(query, pattern, RegexOptions.IgnoreCase);
            if (explicitMatch.Success
                && double.TryParse(explicitMatch.Groups["lat"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out latitude)
                && double.TryParse(explicitMatch.Groups["lon"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out longitude))
            {
                latitude = ApplyDirection(latitude, explicitMatch.Groups["latDir"].Value);
                longitude = ApplyDirection(longitude, explicitMatch.Groups["lonDir"].Value);
                return true;
            }
        }

        if ((query.Contains('年') || query.Contains('月') || query.Contains('日'))
            && !query.Contains("东经", StringComparison.Ordinal)
            && !query.Contains("西经", StringComparison.Ordinal)
            && !query.Contains("北纬", StringComparison.Ordinal)
            && !query.Contains("南纬", StringComparison.Ordinal)
            && !query.Contains("经度", StringComparison.Ordinal)
            && !query.Contains("纬度", StringComparison.Ordinal)
            && !query.Contains("longitude", StringComparison.OrdinalIgnoreCase)
            && !query.Contains("latitude", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var directionalPattern = @"经度\s*(?<lon>-?\d+(?:\.\d+)?)\s*°?\s*(?<lonDir>[EeWw])?[\s,，]*纬度\s*(?<lat>-?\d+(?:\.\d+)?)\s*°?\s*(?<latDir>[NnSs])?";
        var directionalMatch = Regex.Match(query, directionalPattern, RegexOptions.IgnoreCase);
        if (directionalMatch.Success
            && double.TryParse(directionalMatch.Groups["lat"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out latitude)
            && double.TryParse(directionalMatch.Groups["lon"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out longitude))
        {
            latitude = ApplyDirection(latitude, directionalMatch.Groups["latDir"].Value);
            longitude = ApplyDirection(longitude, directionalMatch.Groups["lonDir"].Value);
            return true;
        }

        var pairPattern = @"(?<first>-?\d+(?:\.\d+)?)\s*[,，、]\s*(?<second>-?\d+(?:\.\d+)?)";
        var pairMatch = Regex.Match(query, pairPattern);
        if (pairMatch.Success
            && double.TryParse(pairMatch.Groups["first"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var first)
            && double.TryParse(pairMatch.Groups["second"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var second))
        {
            latitude = Math.Abs(first) <= 90 ? first : second;
            longitude = Math.Abs(first) <= 90 ? second : first;
            return true;
        }

        return false;
    }

    private static double ApplyDirection(double value, string direction)
    {
        return direction.ToUpperInvariant() switch
        {
            "S" or "W" => -Math.Abs(value),
            _ => value
        };
    }

    private static bool ContainsWeatherIntent(string lowerQuery)
    {
        return lowerQuery.Contains("天气")
            || lowerQuery.Contains("weather")
            || lowerQuery.Contains("温度")
            || lowerQuery.Contains("气温")
            || lowerQuery.Contains("高温")
            || lowerQuery.Contains("低温")
            || lowerQuery.Contains("湿度")
            || lowerQuery.Contains("humidity")
            || lowerQuery.Contains("风速")
            || lowerQuery.Contains("风力")
            || lowerQuery.Contains("wind")
            || lowerQuery.Contains("降水")
            || lowerQuery.Contains("降雨")
            || lowerQuery.Contains("雨量")
            || lowerQuery.Contains("precipitation")
            || lowerQuery.Contains("气压")
            || lowerQuery.Contains("pressure")
            || lowerQuery.Contains("能见度")
            || lowerQuery.Contains("visibility")
            || lowerQuery.Contains("紫外线")
            || lowerQuery.Contains("uv")
            || lowerQuery.Contains("云量")
            || lowerQuery.Contains("云层")
            || lowerQuery.Contains("云覆盖")
            || lowerQuery.Contains("cloud cover")
            || lowerQuery.Contains("cloud_cover")
            || lowerQuery.Contains("体感")
            || lowerQuery.Contains("空气质量")
            || lowerQuery.Contains("aqi")
            || lowerQuery.Contains("花粉")
            || lowerQuery.Contains("蒸散")
            || lowerQuery.Contains("蒸散量")
            || lowerQuery.Contains("et0")
            || lowerQuery.Contains("apparent temperature")
            || lowerQuery.Contains("historical")
            || lowerQuery.Contains("forecast");
    }

    private static bool ContainsRegionalIntent(string lowerQuery)
    {
        if (!ContainsWeatherIntent(lowerQuery))
        {
            return false;
        }

        return lowerQuery.Contains("区域")
            || lowerQuery.Contains("全市")
            || lowerQuery.Contains("全省")
            || lowerQuery.Contains("行政区")
            || lowerQuery.Contains("bbox")
            || lowerQuery.Contains("包围盒")
            || lowerQuery.Contains("region_pack")
            || lowerQuery.Contains("区域包")
            || lowerQuery.Contains("排行")
            || lowerQuery.Contains("排名")
            || lowerQuery.Contains("网格")
            || lowerQuery.Contains("格点")
            || lowerQuery.Contains("快照")
            || lowerQuery.Contains("分布");
    }

    private static bool ContainsExportIntent(string lowerQuery)
    {
        return lowerQuery.Contains("导出") || lowerQuery.Contains("csv") || lowerQuery.Contains("excel") || lowerQuery.Contains("export") || lowerQuery.Contains("文件") || lowerQuery.Contains("表格");
    }

    private static bool ContainsSchedulerIntent(string lowerQuery)
    {
        return lowerQuery.Contains("每周")
            || lowerQuery.Contains("每月")
            || lowerQuery.Contains("定时")
            || lowerQuery.Contains("提醒");
    }

    private static bool ContainsReportIntent(string lowerQuery)
    {
        return lowerQuery.Contains("报告")
            || lowerQuery.Contains("对比")
            || lowerQuery.Contains("分析");
    }

    private static bool ContainsComparisonIntent(string lowerQuery)
    {
        return lowerQuery.Contains("对比")
            || lowerQuery.Contains("比较")
            || lowerQuery.Contains("逐小时");
    }

    private static bool ContainsChartIntent(string lowerQuery)
    {
        return lowerQuery.Contains("图")
            || lowerQuery.Contains("图表")
            || lowerQuery.Contains("趋势图")
            || lowerQuery.Contains("仪表盘")
            || lowerQuery.Contains("表盘")
            || lowerQuery.Contains("chart");
    }

    private static bool TryExtractRegionParameters(
        string query,
        string lowerQuery,
        out Dictionary<string, object> parameters,
        out string regionLabel)
    {
        parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        regionLabel = "目标区域";

        if (TryExtractBoundingBox(query, out var bbox))
        {
            parameters["regionType"] = RegionTypes.BoundingBox;
            parameters["bbox"] = bbox;
            parameters["regionName"] = $"bbox({bbox})";
            regionLabel = (string)parameters["regionName"];
            return true;
        }

        if (TryExtractRegionPack(query, out var regionPackCode, out var regionPackName))
        {
            parameters["regionType"] = RegionTypes.RegionPack;
            parameters["regionPackCode"] = regionPackCode;
            parameters["regionName"] = regionPackName;
            regionLabel = regionPackName;
            return true;
        }

        var regionName = ExtractAdministrativeRegionName(query);
        if (!string.IsNullOrWhiteSpace(regionName) &&
            (lowerQuery.Contains("区域")
             || lowerQuery.Contains("全市")
             || lowerQuery.Contains("全省")
             || lowerQuery.Contains("行政区")
             || lowerQuery.Contains("排行")
             || lowerQuery.Contains("排名")
             || lowerQuery.Contains("网格")
             || lowerQuery.Contains("格点")
             || lowerQuery.Contains("快照")
             || lowerQuery.Contains("分布")))
        {
            parameters["regionType"] = RegionTypes.Administrative;
            parameters["regionName"] = regionName;
            regionLabel = regionName;
            return true;
        }

        return false;
    }

    private static string ResolveRegionalViewMode(string lowerQuery)
    {
        if (lowerQuery.Contains("排行") || lowerQuery.Contains("排名"))
        {
            return "regional_ranking";
        }

        if (lowerQuery.Contains("时间序列") || lowerQuery.Contains("趋势"))
        {
            return "regional_timeseries";
        }

        if (lowerQuery.Contains("快照")
            || lowerQuery.Contains("网格")
            || lowerQuery.Contains("格点")
            || lowerQuery.Contains("分布"))
        {
            return "regional_snapshot";
        }

        return "regional_summary";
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
        foreach (var prefix in new[] { "查询", "查看", "请查", "请查询", "帮我查", "帮我查询", "给我查", "给我查询" })
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed[prefix.Length..];
                break;
            }
        }

        return trimmed;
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

    private static bool TryExtractRegionPack(string query, out string regionPackCode, out string regionPackName)
    {
        regionPackCode = string.Empty;
        regionPackName = string.Empty;
        var match = Regex.Match(query, @"region_pack\s*[:=：]\s*(?<value>[\w\-\u4e00-\u9fa5]+)", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            match = Regex.Match(query, @"区域包\s*[:：]?\s*(?<value>[\w\-\u4e00-\u9fa5]+)", RegexOptions.IgnoreCase);
        }

        if (match.Success)
        {
            var rawValue = match.Groups["value"].Value;
            var resolved = RegionPackCatalog.GetByCode(rawValue)
                ?? (RegionPackCatalog.TryResolve(rawValue, out var explicitRecord) ? explicitRecord : null);
            if (resolved is not null)
            {
                regionPackCode = resolved.Code;
                regionPackName = resolved.DisplayName;
                return true;
            }

            regionPackCode = rawValue;
            regionPackName = rawValue;
            return !string.IsNullOrWhiteSpace(regionPackCode);
        }

        if (!RegionPackCatalog.TryResolve(query, out var inferredRecord) || inferredRecord is null)
        {
            return false;
        }

        regionPackCode = inferredRecord.Code;
        regionPackName = inferredRecord.DisplayName;
        return true;
    }

    private static bool TryExtractTopN(string query, out int topN)
    {
        topN = 0;
        var match = Regex.Match(query, @"前\s*(?<value>\d+)");
        return match.Success && int.TryParse(match.Groups["value"].Value, out topN) && topN > 0;
    }

    private static bool ContainsHistoricalIntent(string lowerQuery)
    {
        return lowerQuery.Contains("历史")
            || lowerQuery.Contains("过去")
            || lowerQuery.Contains("上周")
            || lowerQuery.Contains("去年")
            || lowerQuery.Contains("最近7天")
            || lowerQuery.Contains("最近七天");
    }

    private static bool ContainsSingleDatasetAnalysisIntent(string lowerQuery)
    {
        return lowerQuery.Contains("滑动平均")
            || lowerQuery.Contains("移动平均")
            || lowerQuery.Contains("均线")
            || lowerQuery.Contains("标准差")
            || lowerQuery.Contains("离散度")
            || lowerQuery.Contains("波动")
            || lowerQuery.Contains("趋势")
            || lowerQuery.Contains("变化趋势")
            || lowerQuery.Contains("斜率")
            || lowerQuery.Contains("阈值次数")
            || lowerQuery.Contains("超阈值")
            || lowerQuery.Contains("超过")
            || lowerQuery.Contains("高于")
            || lowerQuery.Contains("持续时长")
            || lowerQuery.Contains("持续时间")
            || lowerQuery.Contains("连续多久")
            || lowerQuery.Contains("连续多少小时")
            || lowerQuery.Contains("持续多少小时")
            || lowerQuery.Contains("分位数")
            || lowerQuery.Contains("百分位")
            || lowerQuery.Contains("p90")
            || lowerQuery.Contains("p95")
            || lowerQuery.Contains("p75")
            || lowerQuery.Contains("异常")
            || lowerQuery.Contains("距平")
            || lowerQuery.Contains("偏差")
            || lowerQuery.Contains("偏离均值")
            || lowerQuery.Contains("累计降水")
            || lowerQuery.Contains("累计雨量")
            || lowerQuery.Contains("累计降雨")
            || lowerQuery.Contains("极值")
            || lowerQuery.Contains("最高")
            || lowerQuery.Contains("最低")
            || lowerQuery.Contains("峰值")
            || lowerQuery.Contains("插值")
            || lowerQuery.Contains("补齐缺测")
            || lowerQuery.Contains("补点");
    }

    private static string ResolveAnalysisType(string lowerQuery)
    {
        if (lowerQuery.Contains("滑动平均") || lowerQuery.Contains("移动平均") || lowerQuery.Contains("均线"))
        {
            return "moving_average";
        }

        if (lowerQuery.Contains("标准差") || lowerQuery.Contains("离散度") || lowerQuery.Contains("波动"))
        {
            return "standard_deviation";
        }

        if (lowerQuery.Contains("趋势") || lowerQuery.Contains("变化趋势") || lowerQuery.Contains("斜率"))
        {
            return "trend";
        }

        if (lowerQuery.Contains("持续时长") || lowerQuery.Contains("持续时间") || lowerQuery.Contains("连续多久") || lowerQuery.Contains("连续多少小时") || lowerQuery.Contains("持续多少小时"))
        {
            return "threshold_duration";
        }

        if (lowerQuery.Contains("阈值次数") || lowerQuery.Contains("超阈值") || lowerQuery.Contains("超过") || lowerQuery.Contains("高于"))
        {
            return "threshold_count";
        }

        if (lowerQuery.Contains("分位数") || lowerQuery.Contains("百分位") || lowerQuery.Contains("p90") || lowerQuery.Contains("p95") || lowerQuery.Contains("p75"))
        {
            return "percentile";
        }

        if (lowerQuery.Contains("异常") || lowerQuery.Contains("距平") || lowerQuery.Contains("偏差") || lowerQuery.Contains("偏离均值"))
        {
            return "anomaly";
        }

        if (lowerQuery.Contains("累计降水") || lowerQuery.Contains("累计雨量") || lowerQuery.Contains("累计降雨"))
        {
            return "accumulated_precipitation";
        }

        if (lowerQuery.Contains("极值") || lowerQuery.Contains("最高") || lowerQuery.Contains("最低") || lowerQuery.Contains("峰值"))
        {
            return "extremes";
        }

        if (lowerQuery.Contains("插值") || lowerQuery.Contains("补齐缺测") || lowerQuery.Contains("补点"))
        {
            return "interpolation";
        }

        if (lowerQuery.Contains("环比") || lowerQuery.Contains("同比"))
        {
            return "period_over_period";
        }

        if (lowerQuery.Contains("相关性") || lowerQuery.Contains("相关系数") || lowerQuery.Contains("相关分析"))
        {
            return "correlation";
        }

        return "comparison";
    }

    private static string ResolveAnalysisElement(string lowerQuery)
    {
        if (lowerQuery.Contains("湿度"))
        {
            return "humidity";
        }

        if (lowerQuery.Contains("风速") || lowerQuery.Contains("风力"))
        {
            return "wind_speed";
        }

        if (lowerQuery.Contains("降水") || lowerQuery.Contains("降雨") || lowerQuery.Contains("雨量"))
        {
            return "precipitation";
        }

        return "temperature";
    }

    private static string BuildAnalysisDescription(string? city, string analysisType)
    {
        var target = string.IsNullOrWhiteSpace(city) ? "天气数据" : $"{city}天气数据";
        return analysisType switch
        {
            "moving_average" => $"对{target}执行滑动平均分析",
            "standard_deviation" => $"对{target}执行标准差分析",
            "trend" => $"对{target}执行趋势分析",
            "threshold_count" => $"统计{target}超阈值次数",
            "threshold_duration" => $"统计{target}超阈值持续时长",
            "percentile" => $"对{target}执行分位数分析",
            "anomaly" => $"对{target}执行异常分析",
            "accumulated_precipitation" => $"统计{target}累计降水",
            "extremes" => $"对{target}执行极值分析",
            "interpolation" => $"对{target}执行插值分析",
            "period_over_period" => $"对{target}执行环比分析",
            _ => $"对{target}执行统计分析"
        };
    }

    private static Dictionary<string, object> BuildAnalysisParameters(string analysisType, string analysisElement, string query)
    {
        var parameters = new Dictionary<string, object>
        {
            ["analysisType"] = analysisType,
            ["comparisonElements"] = new[] { analysisElement }
        };

        if (analysisType == "threshold_count")
        {
            var thresholdMatch = Regex.Match(query, @"(?<threshold>\d+(?:\.\d+)?)");
            if (thresholdMatch.Success && double.TryParse(thresholdMatch.Groups["threshold"].Value, out var threshold))
            {
                parameters["thresholdValue"] = threshold;
            }
        }

        if (analysisType == "threshold_duration")
        {
            var thresholdMatch = Regex.Match(query, @"(?<threshold>\d+(?:\.\d+)?)");
            if (thresholdMatch.Success && double.TryParse(thresholdMatch.Groups["threshold"].Value, out var threshold))
            {
                parameters["thresholdValue"] = threshold;
            }
        }

        return parameters;
    }

    private static string? ResolveMultiDatasetAnalysisType(string lowerQuery)
    {
        var analysisType = ResolveAnalysisType(lowerQuery);
        if (analysisType != "comparison" && analysisType != "threshold_count" && analysisType != "threshold_duration" && analysisType != "trend" && analysisType != "correlation"
            && analysisType != "period_over_period" && analysisType != "extremes" && analysisType != "interpolation"
            && analysisType != "moving_average" && analysisType != "standard_deviation" && analysisType != "percentile"
            && analysisType != "anomaly" && analysisType != "accumulated_precipitation")
        {
            return null;
        }

        return ContainsComparisonIntent(lowerQuery) || analysisType is "correlation" or "trend" ? analysisType : null;
    }

    private static string BuildMultiDatasetAnalysisDescription(string analysisType)
    {
        return analysisType switch
        {
            "period_over_period" => "生成多城市环比分析结果",
            "extremes" => "生成多城市极值分析结果",
            "interpolation" => "生成多城市插值分析结果",
            "moving_average" => "生成多城市滑动平均结果",
            "standard_deviation" => "生成多城市标准差分析结果",
            "threshold_count" => "统计多城市超阈值次数",
            "threshold_duration" => "统计多城市超阈值持续时长",
            "trend" => "生成多城市趋势分析结果",
            "correlation" => "生成多城市相关性分析结果",
            "percentile" => "生成多城市分位数分析结果",
            "anomaly" => "生成多城市异常分析结果",
            "accumulated_precipitation" => "统计多城市累计降水",
            _ => "生成逐小时天气对比结果"
        };
    }

    private static List<CityWeatherQuery> ExtractCityWeatherQueries(string query)
    {
        var matches = LocationCatalog.FindMentions(query)
            .Select(static mention => (City: mention.CanonicalCityName, MatchedText: mention.MatchedText, mention.Index))
            .OrderBy(static item => item.Index)
            .ToList();

        var cityQueries = new List<CityWeatherQuery>();
        for (var i = 0; i < matches.Count; i++)
        {
            var current = matches[i];
            var previousBoundary = i == 0 ? 0 : matches[i - 1].Index + matches[i - 1].MatchedText.Length;
            var nextBoundary = i == matches.Count - 1 ? query.Length : matches[i + 1].Index;
            var segmentStart = Math.Max(previousBoundary, current.Index - 12);
            var segmentLength = Math.Max(nextBoundary - segmentStart, current.MatchedText.Length);
            var segment = query.Substring(segmentStart, segmentLength);
            var displayTimeText = ExtractNearestTimeToken(segment, current.MatchedText);

            cityQueries.Add(new CityWeatherQuery
            {
                City = current.City,
                ContextText = segment,
                DisplayTimeText = displayTimeText
            });
        }

        return cityQueries;
    }

    private static List<DateTime> ExtractExplicitDatePoints(string query, DateTime baseDate)
    {
        var pattern = @"\d{4}年\d{1,2}月\d{1,2}日|\d{1,2}月\d{1,2}日|今天|今日|昨天|昨日|明天|明日|后天|大后天";
        return Regex.Matches(query, pattern)
            .Cast<Match>()
            .Select(match => ResolveDateToken(match.Value, baseDate).Date)
            .Distinct()
            .OrderBy(static value => value)
            .ToList();
    }

    private static string ExtractNearestTimeToken(string segment, string city)
    {
        var cityIndex = segment.IndexOf(city, StringComparison.Ordinal);
        if (cityIndex < 0)
        {
            return string.Empty;
        }

        var candidates = new[] { "上周", "最近7天", "最近七天", "大后天", "后天", "明天", "明日", "今天", "今日" }
            .Select(token => new
            {
                Token = token,
                Index = segment.IndexOf(token, StringComparison.Ordinal)
            })
            .Where(item => item.Index >= 0)
            .OrderBy(item => Math.Abs(item.Index - cityIndex))
            .ThenBy(item => item.Index)
            .ToList();

        return candidates.FirstOrDefault()?.Token ?? string.Empty;
    }

    private static (DateTime StartTime, DateTime EndTime) GetLastFullWeekRange(DateTime today)
    {
        var daysSinceMonday = ((int)today.DayOfWeek + 6) % 7;
        var currentWeekMonday = today.AddDays(-daysSinceMonday);
        var lastWeekMonday = currentWeekMonday.AddDays(-7);
        var lastWeekSunday = currentWeekMonday.AddDays(-1);
        return (lastWeekMonday, lastWeekSunday);
    }

    private static bool TryExtractRelativeForecastWindowDays(string query, out int days)
    {
        days = 0;
        var match = Regex.Match(query, @"(?<prefix>未来|接下来|之后)\s*(?<count>\d+|[一二两三四五六七八九十百]+)\s*(?<unit>周|星期|天)");
        if (!match.Success)
        {
            return false;
        }

        if (!TryParseChineseOrArabicNumber(match.Groups["count"].Value, out var count) || count <= 0)
        {
            return false;
        }

        days = match.Groups["unit"].Value switch
        {
            "周" or "星期" => count * 7,
            "天" => count,
            _ => 0
        };

        return days > 0;
    }

    private static bool TryExtractRelativeHistoricalWindowDays(string query, out int days)
    {
        days = 0;
        var match = Regex.Match(query, @"(?<prefix>过去|最近)\s*(?<count>\d+|[一二两三四五六七八九十百]+)\s*(?<unit>个月|月|周|星期|天)");
        if (!match.Success)
        {
            return false;
        }

        if (!TryParseChineseOrArabicNumber(match.Groups["count"].Value, out var count) || count <= 0)
        {
            return false;
        }

        days = match.Groups["unit"].Value switch
        {
            "个月" or "月" => count * 30,
            "周" or "星期" => count * 7,
            "天" => count,
            _ => 0
        };

        return days > 0;
    }

    private static bool TryParseChineseOrArabicNumber(string token, out int value)
    {
        if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        value = token switch
        {
            "一" => 1,
            "二" => 2,
            "两" => 2,
            "三" => 3,
            "四" => 4,
            "五" => 5,
            "六" => 6,
            "七" => 7,
            "八" => 8,
            "九" => 9,
            "十" => 10,
            "十一" => 11,
            "十二" => 12,
            "十三" => 13,
            "十四" => 14,
            _ => 0
        };

        return value > 0;
    }

    private sealed class CityWeatherQuery
    {
        public string City { get; init; } = string.Empty;
        public string ContextText { get; init; } = string.Empty;
        public string DisplayTimeText { get; init; } = string.Empty;
    }

    private sealed record UnsupportedChartRequest(string ChartLabel, string Message);
}
