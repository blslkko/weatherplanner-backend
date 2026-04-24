using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Api.Controllers;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Tests;

public class ChatControllerTests
{
    [Fact]
    public async Task SendMessageShouldPreferUtf8Base64PayloadWhenProvided()
    {
        var chatService = new RecordingChatService();
        var controller = new ChatController(
            chatService,
            new EmptySkillLoader(),
            NullLogger<ChatController>.Instance);

        var request = new ChatRequest
        {
            Message = "garbled-placeholder",
            MessageBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("查询北京下周能见度"))
        };

        var result = await controller.SendMessage(request);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("查询北京下周能见度", chatService.LastRequest?.Message);
    }

    private sealed class RecordingChatService : IChatService
    {
        public ChatRequest? LastRequest { get; private set; }

        public Task<ChatResponse> ProcessMessageAsync(ChatRequest request)
        {
            LastRequest = request;
            return Task.FromResult(new ChatResponse
            {
                Status = "completed",
                Message = request.Message,
                IsSuccess = true
            });
        }
    }

    private sealed class EmptySkillLoader : ISkillLoader
    {
        public event EventHandler<SkillChangedEventArgs>? SkillsChanged;

        public Task<IEnumerable<Skill>> LoadAllSkillsAsync() => Task.FromResult<IEnumerable<Skill>>([]);

        public Task<Skill?> GetSkillByNameAsync(string name) => Task.FromResult<Skill?>(null);

        public Task<IEnumerable<Skill>> GetRelevantSkillsAsync(string query) => Task.FromResult<IEnumerable<Skill>>([]);
    }
}
