using Microsoft.AspNetCore.Mvc;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class HistoryController : ControllerBase
{
    private readonly ISessionStore _sessionStore;

    public HistoryController(ISessionStore sessionStore)
    {
        _sessionStore = sessionStore;
    }

    [HttpGet("sessions")]
    public async Task<IActionResult> ListSessions([FromQuery] int limit = 50)
    {
        var sessions = await _sessionStore.ListSessionsAsync(limit <= 0 ? 50 : limit);
        return Ok(new
        {
            sessions
        });
    }

    [HttpGet("sessions/{sessionId}")]
    public async Task<IActionResult> GetSessionDetail(string sessionId)
    {
        var session = await _sessionStore.GetSessionAsync(sessionId);
        if (session == null)
        {
            return NotFound(new { error = "Chat session not found." });
        }

        return Ok(new ChatSessionHistoryDetail
        {
            SessionId = session.SessionId,
            CreatedAt = session.CreatedAt,
            LastAccessedAt = session.LastAccessedAt,
            Metadata = session.Metadata,
            PendingAction = session.PendingAction,
            Turns = session.Turns
                .OrderBy(static turn => turn.CreatedAt)
                .ToList()
        });
    }
}
