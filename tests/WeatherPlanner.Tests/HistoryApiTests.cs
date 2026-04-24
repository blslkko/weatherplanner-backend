using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Api.Controllers;
using WeatherPlanner.Core.Models;
using WeatherPlanner.Infrastructure.Services;

namespace WeatherPlanner.Tests;

public class HistoryApiTests : IDisposable
{
    private readonly string _rootDirectory = Path.Combine(Path.GetTempPath(), "weatherplanner-history-api-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ListSessionsShouldReturnPersistedSessionSummaries()
    {
        Directory.CreateDirectory(_rootDirectory);
        var store = CreateStore();
        await store.SaveSessionAsync(CreateSession("session-a", "completed"));
        await store.SaveSessionAsync(CreateSession("session-b", "needs_clarification"));
        var controller = new HistoryController(store);

        var actionResult = await controller.ListSessions();
        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var payload = okResult.Value;
        var sessionsProperty = payload!.GetType().GetProperty("sessions");
        var sessions = Assert.IsAssignableFrom<IReadOnlyList<ChatSessionHistorySummary>>(sessionsProperty!.GetValue(payload));

        Assert.Equal(2, sessions.Count);
        Assert.Contains(sessions, static session => session.SessionId == "session-a");
        Assert.Contains(sessions, static session => session.SessionId == "session-b");
    }

    [Fact]
    public async Task GetSessionDetailShouldReturnOrderedTurns()
    {
        Directory.CreateDirectory(_rootDirectory);
        var store = CreateStore();
        var session = CreateSession("session-detail", "completed");
        session.Turns.Add(new ChatTurn
        {
            UserMessage = "继续导出报表",
            AssistantMessage = "已经导出结果。",
            Status = "completed",
            CreatedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            IsSuccess = true
        });
        await store.SaveSessionAsync(session);
        var controller = new HistoryController(store);

        var actionResult = await controller.GetSessionDetail("session-detail");
        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var detail = Assert.IsType<ChatSessionHistoryDetail>(okResult.Value);

        Assert.Equal("session-detail", detail.SessionId);
        Assert.Equal(2, detail.Turns.Count);
        Assert.True(detail.Turns[0].CreatedAt <= detail.Turns[1].CreatedAt);
    }

    [Fact]
    public async Task GetSessionDetailShouldReturnNotFoundForUnknownSession()
    {
        Directory.CreateDirectory(_rootDirectory);
        var controller = new HistoryController(CreateStore());

        var actionResult = await controller.GetSessionDetail("missing-session");

        Assert.IsType<NotFoundObjectResult>(actionResult);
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
            CreatedAt = DateTime.UtcNow.AddHours(-2),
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
                    CreatedAt = DateTime.UtcNow.AddMinutes(-5),
                    CompletedAt = DateTime.UtcNow.AddMinutes(-4),
                    IsSuccess = string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase)
                }
            ]
        };
    }
}
