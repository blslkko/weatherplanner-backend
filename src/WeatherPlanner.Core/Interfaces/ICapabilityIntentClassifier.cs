using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface ICapabilityIntentClassifier
{
    Task<CapabilityIntentClassificationResult> ClassifyAsync(
        string currentUserMessage,
        ChatSession? session,
        CancellationToken cancellationToken = default);
}
