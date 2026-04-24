using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface ISessionStore
{
    Task<ChatSession?> GetSessionAsync(string sessionId);
    Task<IReadOnlyList<ChatSessionHistorySummary>> ListSessionsAsync(int limit = 50);
    Task SaveSessionAsync(ChatSession session);
    Task DeleteSessionAsync(string sessionId);
    Task<bool> SessionExistsAsync(string sessionId);
}
