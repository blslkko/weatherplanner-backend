using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface IIntentGateService
{
    IntentGateResult Analyze(string message, ChatSession? session = null);
}
