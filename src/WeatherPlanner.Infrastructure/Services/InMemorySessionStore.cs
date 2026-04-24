using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public class InMemorySessionStore : ISessionStore
{
    private readonly ConcurrentDictionary<string, ChatSession> _sessions = new();
    private readonly ILogger<InMemorySessionStore> _logger;

    public InMemorySessionStore(ILogger<InMemorySessionStore> logger)
    {
        _logger = logger;
    }

    public Task<ChatSession?> GetSessionAsync(string sessionId)
    {
        _sessions.TryGetValue(sessionId, out var session);
        return Task.FromResult(session);
    }

    public Task<IReadOnlyList<ChatSessionHistorySummary>> ListSessionsAsync(int limit = 50)
    {
        var summaries = _sessions.Values
            .OrderByDescending(static session => session.LastAccessedAt)
            .Take(limit)
            .Select(BuildSummary)
            .ToList();

        return Task.FromResult<IReadOnlyList<ChatSessionHistorySummary>>(summaries);
    }

    public Task SaveSessionAsync(ChatSession session)
    {
        session.LastAccessedAt = DateTime.UtcNow;
        _sessions[session.SessionId] = session;
        _logger.LogDebug("Session saved: {SessionId}", session.SessionId);
        return Task.CompletedTask;
    }

    public Task DeleteSessionAsync(string sessionId)
    {
        _sessions.TryRemove(sessionId, out _);
        _logger.LogDebug("Session deleted: {SessionId}", sessionId);
        return Task.CompletedTask;
    }

    public Task<bool> SessionExistsAsync(string sessionId)
    {
        return Task.FromResult(_sessions.ContainsKey(sessionId));
    }

    private static ChatSessionHistorySummary BuildSummary(ChatSession session)
    {
        var latestTurn = session.Turns.LastOrDefault();
        return new ChatSessionHistorySummary
        {
            SessionId = session.SessionId,
            CreatedAt = session.CreatedAt,
            LastAccessedAt = session.LastAccessedAt,
            TurnCount = session.Turns.Count,
            LatestUserMessage = latestTurn?.UserMessage ?? string.Empty,
            LatestAssistantMessage = latestTurn?.AssistantMessage ?? string.Empty,
            LatestStatus = latestTurn?.Status ?? "completed",
            HasPendingAction = session.PendingAction != null,
            LatestBundleName = latestTurn?.ArtifactBundle?.BundleName
        };
    }
}
