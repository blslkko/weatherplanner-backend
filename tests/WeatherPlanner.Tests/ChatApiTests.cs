using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Api.Controllers;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Tests;

public class ChatApiTests
{
    [Fact]
    public async Task PostChatShouldReturnSuccessfulResponse()
    {
        var controller = new ChatController(
            new FakeChatService(),
            new FakeSkillLoader(),
            NullLogger<ChatController>.Instance);

        var actionResult = await controller.SendMessage(new ChatRequest { Message = "北京天气" });
        var okResult = Assert.IsType<OkObjectResult>(actionResult);
        var body = Assert.IsType<ChatResponse>(okResult.Value);

        Assert.True(body.IsSuccess);
        Assert.Equal("stub response", body.Message);
    }

    private sealed class FakeChatService : IChatService
    {
        public Task<ChatResponse> ProcessMessageAsync(ChatRequest request)
        {
            return Task.FromResult(new ChatResponse
            {
                IsSuccess = true,
                Message = "stub response",
                SessionId = "test-session"
            });
        }
    }

    private sealed class FakeSkillLoader : ISkillLoader
    {
        public event EventHandler<SkillChangedEventArgs>? SkillsChanged;

        public Task<IEnumerable<Skill>> LoadAllSkillsAsync() => Task.FromResult<IEnumerable<Skill>>([]);

        public Task<Skill?> GetSkillByNameAsync(string name) => Task.FromResult<Skill?>(null);

        public Task<IEnumerable<Skill>> GetRelevantSkillsAsync(string query) => Task.FromResult<IEnumerable<Skill>>([]);
    }
}
