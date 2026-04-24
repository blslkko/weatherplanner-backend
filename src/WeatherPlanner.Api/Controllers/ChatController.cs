using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Text;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ChatController : ControllerBase
{
    private readonly IChatService _chatService;
    private readonly ISkillLoader _skillLoader;
    private readonly ILogger<ChatController> _logger;

    public ChatController(
        IChatService chatService,
        ISkillLoader skillLoader,
        ILogger<ChatController> logger)
    {
        _chatService = chatService;
        _skillLoader = skillLoader;
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> SendMessage([FromBody] ChatRequest request)
    {
        try
        {
            request.Message = ResolveIncomingMessage(request);
            _logger.LogInformation("Received chat request: {Message}", request.Message);

            var response = await _chatService.ProcessMessageAsync(request);

            return Ok(response);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing chat request");
            return StatusCode(500, new { error = ex.Message });
        }
    }

    [HttpGet("skills")]
    public async Task<IActionResult> GetSkills()
    {
        var skills = await _skillLoader.LoadAllSkillsAsync();
        return Ok(skills.Select(s => new { s.Name, s.Description, s.Triggers }));
    }

    private static string ResolveIncomingMessage(ChatRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.MessageBase64))
        {
            try
            {
                var bytes = Convert.FromBase64String(request.MessageBase64);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (FormatException)
            {
                // Fall back to the plain message field if the optional base64 payload is malformed.
            }
        }

        return request.Message;
    }
}
