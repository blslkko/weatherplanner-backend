using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public class JsonFileSessionStore : ISessionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly ConcurrentDictionary<string, ChatSession> _sessions = new();
    private readonly string _sessionsDirectory;
    private readonly ILogger<JsonFileSessionStore> _logger;

    public JsonFileSessionStore(string sessionsDirectory, ILogger<JsonFileSessionStore> logger)
    {
        _sessionsDirectory = sessionsDirectory;
        _logger = logger;
        Directory.CreateDirectory(_sessionsDirectory);
    }

    public async Task<ChatSession?> GetSessionAsync(string sessionId)
    {
        if (_sessions.TryGetValue(sessionId, out var session))
        {
            return session;
        }

        var path = GetSessionPath(sessionId);
        if (!File.Exists(path))
        {
            return null;
        }

        await using var stream = File.OpenRead(path);
        var persisted = await JsonSerializer.DeserializeAsync<ChatSession>(stream, JsonOptions);
        if (persisted == null)
        {
            return null;
        }

        _sessions[sessionId] = persisted;
        return persisted;
    }

    public async Task<IReadOnlyList<ChatSessionHistorySummary>> ListSessionsAsync(int limit = 50)
    {
        Directory.CreateDirectory(_sessionsDirectory);
        var summaries = new List<ChatSessionHistorySummary>();

        foreach (var path in Directory.EnumerateFiles(_sessionsDirectory, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                await using var stream = File.OpenRead(path);
                var session = await JsonSerializer.DeserializeAsync<ChatSession>(stream, JsonOptions);
                if (session == null)
                {
                    continue;
                }

                summaries.Add(BuildSummary(session));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read session snapshot from {Path}", path);
            }
        }

        return summaries
            .OrderByDescending(static summary => summary.LastAccessedAt)
            .Take(limit)
            .ToList();
    }

    public async Task SaveSessionAsync(ChatSession session)
    {
        session.LastAccessedAt = DateTime.UtcNow;
        _sessions[session.SessionId] = session;

        Directory.CreateDirectory(_sessionsDirectory);
        var targetPath = GetSessionPath(session.SessionId);
        var tempPath = $"{targetPath}.tmp";
        var json = JsonSerializer.Serialize(session, JsonOptions);

        await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8);
        File.Move(tempPath, targetPath, overwrite: true);
        _logger.LogDebug("Session saved to disk: {SessionId}", session.SessionId);
    }

    public Task DeleteSessionAsync(string sessionId)
    {
        _sessions.TryRemove(sessionId, out _);
        var path = GetSessionPath(sessionId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        _logger.LogDebug("Session deleted: {SessionId}", sessionId);
        return Task.CompletedTask;
    }

    public Task<bool> SessionExistsAsync(string sessionId)
    {
        if (_sessions.ContainsKey(sessionId))
        {
            return Task.FromResult(true);
        }

        return Task.FromResult(File.Exists(GetSessionPath(sessionId)));
    }

    private string GetSessionPath(string sessionId) => Path.Combine(_sessionsDirectory, $"{sessionId}.json");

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
