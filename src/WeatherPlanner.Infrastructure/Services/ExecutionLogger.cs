using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public interface IExecutionLogger
{
    void LogStepStart(string executionId, string stepId, string description);
    void LogStepResult(string executionId, string stepId, StepResult result);
    void LogDataTransfer(string executionId, string fromStep, string toStep, string dataRef);
    void LogPlanning(string executionId, string query, PlanningResult result);
}

public class ExecutionLogger : IExecutionLogger
{
    private readonly ILogger<ExecutionLogger> _logger;

    public ExecutionLogger(ILogger<ExecutionLogger> logger)
    {
        _logger = logger;
    }

    public void LogStepStart(string executionId, string stepId, string description)
    {
        _logger.LogInformation("[Execution:{ExecutionId}] Step {StepId} started: {Description}",
            executionId, stepId, description);
    }

    public void LogStepResult(string executionId, string stepId, StepResult result)
    {
        if (result.IsSuccess)
        {
            _logger.LogInformation("[Execution:{ExecutionId}] Step {StepId} completed: {Description}",
                executionId, stepId, result.Description);
        }
        else
        {
            _logger.LogError("[Execution:{ExecutionId}] Step {StepId} failed: {Error}",
                executionId, stepId, result.Error);
        }
    }

    public void LogDataTransfer(string executionId, string fromStep, string toStep, string dataRef)
    {
        _logger.LogDebug("[Execution:{ExecutionId}] Data transfer: {From} -> {To} via {Ref}",
            executionId, fromStep, toStep, dataRef);
    }

    public void LogPlanning(string executionId, string query, PlanningResult result)
    {
        _logger.LogInformation("[Execution:{ExecutionId}] Planning for query '{Query}': {StepCount} steps generated",
            executionId, query, result.Steps.Count);
    }
}