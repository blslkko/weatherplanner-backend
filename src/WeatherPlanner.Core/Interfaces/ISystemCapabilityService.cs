using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface ISystemCapabilityService
{
    SystemCapabilitySnapshot GetSnapshot();
    bool TryCreateAnswer(string userQuery, out SystemCapabilityAnswer answer);
    bool TryCreateAnswer(string userQuery, CapabilityIntentTopic preferredTopic, out SystemCapabilityAnswer answer);
}
