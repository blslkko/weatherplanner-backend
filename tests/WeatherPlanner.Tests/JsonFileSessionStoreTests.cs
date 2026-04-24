using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class JsonFileSessionStoreTests : IDisposable
{
    private readonly string _rootDirectory = Path.Combine(Path.GetTempPath(), "weatherplanner-sessionstore-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveAndGetSessionAsyncShouldRoundTripTurnsFromDisk()
    {
        Directory.CreateDirectory(_rootDirectory);
        var store = CreateStore();
        var session = CreateSession("session-roundtrip", "completed");

        await store.SaveSessionAsync(session);

        var restored = await store.GetSessionAsync(session.SessionId);

        Assert.NotNull(restored);
        Assert.Equal(session.SessionId, restored!.SessionId);
        Assert.Single(restored.Turns);
        Assert.Equal("completed", restored.Turns[0].Status);
        Assert.Equal("查询北京明日天气", restored.Turns[0].UserMessage);
    }

    [Fact]
    public async Task ListSessionsAsyncShouldReturnLatestSessionsFirst()
    {
        Directory.CreateDirectory(_rootDirectory);
        var store = CreateStore();
        var older = CreateSession("session-older", "completed");
        older.LastAccessedAt = DateTime.UtcNow.AddMinutes(-30);
        var newer = CreateSession("session-newer", "needs_clarification");
        newer.LastAccessedAt = DateTime.UtcNow;

        await store.SaveSessionAsync(older);
        await Task.Delay(20);
        await store.SaveSessionAsync(newer);

        var summaries = await store.ListSessionsAsync();

        Assert.Equal(2, summaries.Count);
        Assert.Equal("session-newer", summaries[0].SessionId);
        Assert.Equal("needs_clarification", summaries[0].LatestStatus);
        Assert.Equal("session-older", summaries[1].SessionId);
    }

    [Fact]
    public async Task DeleteSessionAsyncShouldRemoveSessionFromDisk()
    {
        Directory.CreateDirectory(_rootDirectory);
        var store = CreateStore();
        var session = CreateSession("session-delete", "completed");

        await store.SaveSessionAsync(session);
        await store.DeleteSessionAsync(session.SessionId);

        var exists = await store.SessionExistsAsync(session.SessionId);
        var restored = await store.GetSessionAsync(session.SessionId);

        Assert.False(exists);
        Assert.Null(restored);
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDirectory))
        {
            Directory.Delete(_rootDirectory, recursive: true);
        }
    }

    private JsonFileSessionStore CreateStore() =>
        new(_rootDirectory, NullLogger<JsonFileSessionStore>.Instance);

    private static ChatSession CreateSession(string sessionId, string status)
    {
        return new ChatSession
        {
            SessionId = sessionId,
            CreatedAt = DateTime.UtcNow.AddHours(-1),
            LastAccessedAt = DateTime.UtcNow,
            Metadata = new SessionMetadata
            {
                TurnCount = 1,
                MaxTurnCount = 10
            },
            Turns =
            [
                new ChatTurn
                {
                    UserMessage = "查询北京明日天气",
                    AssistantMessage = "这是天气结果。",
                    Status = status,
                    CreatedAt = DateTime.UtcNow.AddMinutes(-2),
                    CompletedAt = DateTime.UtcNow.AddMinutes(-1),
                    IsSuccess = string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase)
                }
            ]
        };
    }
}
