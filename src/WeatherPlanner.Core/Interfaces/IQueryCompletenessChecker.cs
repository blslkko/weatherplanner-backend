using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IQueryCompletenessChecker
{
    QueryCompletenessResult Evaluate(string message, IntentGateResult intentGate, ChatSession? session = null, bool preferClarification = false);
}
