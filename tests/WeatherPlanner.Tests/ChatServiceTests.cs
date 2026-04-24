using Microsoft.Extensions.Logging.Abstractions;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.Infrastructure.Services;
using WeatherPlanner.Plugins;
using ExecutionContextModel = WeatherPlanner.Core.Models.ExecutionContext;

namespace WeatherPlanner.Tests;

public class ChatServiceTests
{
    [Fact]
    public async Task ProcessMessageAsyncShouldSaveExecutionContextAndSupportFollowUpExport()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new FakePlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u5e2e\u6211\u67e5\u8be2\u5317\u4eac\u660e\u65e5\u5929\u6c14"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u5236\u4f5c\u6210\u8868\u683c\u6587\u4ef6",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.Contains(second.Artifacts, artifact => artifact.Type == "data_csv");
        Assert.Equal(2, second.Context!.StepResults.Count);
        var exportStep = second.Context.StepResults[^1];
        Assert.Contains("raw_hourly_weather", exportStep.Data!.ToString());
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldPersistLatestWeatherContextAfterSuccessfulWeatherQuery()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new WeatherFollowUpPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询石家庄明天天气"
        });

        var session = await sessionStore.GetSessionAsync(response.SessionId!);

        Assert.True(response.IsSuccess);
        Assert.NotNull(session);
        Assert.NotNull(session!.WorkMemory.LatestWeatherContext);
        Assert.Equal("石家庄", session.WorkMemory.LatestWeatherContext!.City);
        Assert.Equal("forecast", session.WorkMemory.LatestWeatherContext.QueryMode);
        Assert.Contains("temperature", session.WorkMemory.LatestWeatherContext.Elements);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReuseLatestWeatherContextForHumidityFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new WeatherFollowUpPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询石家庄明天天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "再查一下湿度",
            SessionId = first.SessionId
        });

        var weatherResult = Assert.IsType<WeatherQueryResult>(Assert.Single(second.Context!.StepResults).Data);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.Equal(1, planner.PlanCalls);
        Assert.Equal("石家庄", weatherResult.City);
        Assert.Contains("humidity", weatherResult.RequestedElements);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldRewriteLatestTurnAndRestorePreviousWeatherContext()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new EditableWeatherTurnPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询石家庄明天天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询上海明天天气",
            SessionId = first.SessionId
        });

        var rewritten = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "再查一下湿度",
            SessionId = first.SessionId,
            RewriteFromTurnId = second.TurnId
        });

        var session = await sessionStore.GetSessionAsync(first.SessionId!);
        var weatherResult = Assert.IsType<WeatherQueryResult>(Assert.Single(rewritten.Context!.StepResults).Data);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(rewritten.IsSuccess);
        Assert.NotEqual(second.TurnId, rewritten.TurnId);
        Assert.Equal("石家庄", weatherResult.City);
        Assert.NotNull(session);
        Assert.Equal(2, session!.Turns.Count);
        Assert.Equal(4, session.Messages.Count);
        Assert.Equal("再查一下湿度", session.Turns[^1].UserMessage);
        Assert.Contains("humidity", weatherResult.RequestedElements);
        Assert.Equal("石家庄", session.WorkMemory.LatestWeatherContext!.City);
        Assert.Contains("humidity", session.WorkMemory.LatestWeatherContext.Elements);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldPersistLatestRegionalWeatherContextAfterSuccessfulRegionalQuery()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京市区域概况"
        });

        var session = await sessionStore.GetSessionAsync(response.SessionId!);

        Assert.True(response.IsSuccess);
        Assert.NotNull(session);
        Assert.NotNull(session!.WorkMemory.LatestRegionalWeatherContext);
        Assert.Equal("北京市", session.WorkMemory.LatestRegionalWeatherContext!.Region.Name);
        Assert.Equal("regional_summary", session.WorkMemory.LatestRegionalWeatherContext.DeliveryMode);
        Assert.Contains("temperature", session.WorkMemory.LatestRegionalWeatherContext.Elements);
        Assert.NotNull(response.RegionalResult);
        Assert.Equal("regional_summary", response.RegionalResult!.Mode);
        Assert.Equal("北京市", response.RegionalResult.RegionLabel);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReuseLatestRegionalWeatherContextForRankingFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京市区域概况"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "看下行政区排行前5",
            SessionId = first.SessionId
        });

        var regionalResult = Assert.IsType<RegionalWeatherQueryResult>(Assert.Single(second.Context!.StepResults).Data);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.Equal(1, planner.PlanCalls);
        Assert.NotNull(regionalResult.RequestedTask);
        Assert.Equal("北京市", regionalResult.RequestedTask!.Region.Name);
        Assert.Equal("regional_ranking", regionalResult.RequestedTask.DeliveryMode);
        Assert.Equal("regional_ranking", regionalResult.RequestedTask.Processing.Mode);
        Assert.True(regionalResult.RequestedTask.Processing.IncludeSubregions);
        Assert.Equal(5, regionalResult.RequestedTask.Processing.RankingTopN);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReuseLatestRegionalWeatherContextForEnglishRankingFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京市区域概况"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "Show the regional ranking top 5",
            SessionId = first.SessionId
        });

        var regionalResult = Assert.IsType<RegionalWeatherQueryResult>(Assert.Single(second.Context!.StepResults).Data);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.Equal(1, planner.PlanCalls);
        Assert.NotNull(regionalResult.RequestedTask);
        Assert.Equal("北京市", regionalResult.RequestedTask!.Region.Name);
        Assert.Equal("regional_ranking", regionalResult.RequestedTask.DeliveryMode);
        Assert.Equal("regional_ranking", regionalResult.RequestedTask.Processing.Mode);
        Assert.True(regionalResult.RequestedTask.Processing.IncludeSubregions);
        Assert.Equal(5, regionalResult.RequestedTask.Processing.RankingTopN);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReuseRegionalContextForChineseStructuredRankingSuggestedAction()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "请把当前区域结果切到行政区排行视图。",
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, second);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        Assert.Equal("regional_ranking", outcome.RegionalResult.RequestedTask!.DeliveryMode);
        Assert.Equal("regional_ranking", outcome.RegionalResult.RequestedTask.Processing.Mode);
        Assert.Equal(["temperature"], outcome.RegionalResult.RequestedTask.Elements);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCarryFocusedMemberForRankingDraftFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "Please focus the current regional forecast result on Dongcheng and show its administrative ranking context.",
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, second);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertFocusedRegionalFollowUp(outcome, "regional_ranking", "东城区", "dongcheng");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCarryFocusedMemberForSnapshotDraftFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "Please focus the current regional forecast result on Chaoyang and keep the grid snapshot view.",
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, second);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertFocusedRegionalFollowUp(outcome, "regional_snapshot", "朝阳区", "chaoyang");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldKeepRegionalSnapshotViewForChineseStructuredMemberPrompt()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "请聚焦Chaoyang，并保持当前网格快照视图",
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, second);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertFocusedRegionalFollowUp(outcome, "regional_snapshot", "朝阳区", "chaoyang");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldMatchKnownMemberAliasForChineseRankingFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "只看朝阳排行",
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, second);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertFocusedRegionalFollowUp(outcome, "regional_ranking", "朝阳区", "chaoyang");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReuseRegionalContextForKnownMemberShortFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "朝阳区呢",
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, second);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertFocusedRegionalFollowUp(outcome, "regional_summary", "朝阳区", "chaoyang");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldClearFocusedMemberAndKeepCurrentRegionalView()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "只看朝阳排行",
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "恢复全区域",
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, third);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(third.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertClearedRegionalFollowUp(outcome, "regional_ranking");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldKeepCurrentRegionalViewWhenSwitchingFocusedMember()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "Please focus the current regional forecast result on Chaoyang and keep the grid snapshot view.",
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "保持当前视图，只切到东城区",
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, third);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(third.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertFocusedRegionalFollowUp(outcome, "regional_snapshot", "东城区", "dongcheng");
    }

    [Theory]
    [InlineData("Please focus the current regional forecast result on Chaoyang and show its administrative ranking context.", "regional_ranking")]
    [InlineData("Please focus the current regional forecast result on Chaoyang and show its regional time series.", "regional_timeseries")]
    [InlineData("Please focus the current regional forecast result on Chaoyang and keep the grid snapshot view.", "regional_snapshot")]
    public async Task ProcessMessageAsyncShouldClearFocusedMemberAndPreserveRegionalModeAcrossStructuredFollowUps(
        string focusPrompt,
        string expectedDeliveryMode)
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = focusPrompt,
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "恢复全区域",
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, third);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(third.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertClearedRegionalFollowUp(outcome, expectedDeliveryMode);
    }

    [Theory]
    [InlineData("Please focus the current regional forecast result on Chaoyang and show its administrative ranking context.", "regional_ranking")]
    [InlineData("Please focus the current regional forecast result on Chaoyang and show its regional time series.", "regional_timeseries")]
    [InlineData("Please focus the current regional forecast result on Chaoyang and keep the grid snapshot view.", "regional_snapshot")]
    public async Task ProcessMessageAsyncShouldKeepCurrentRegionalViewWhenSwitchingFocusedMemberAcrossStructuredFollowUps(
        string focusPrompt,
        string expectedDeliveryMode)
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = focusPrompt,
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "保持当前视图，只切到东城区",
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, third);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(third.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertFocusedRegionalFollowUp(outcome, expectedDeliveryMode, "东城区", "dongcheng");
    }

    [Theory]
    [InlineData("Please focus the current regional forecast result on Chaoyang and show its administrative ranking context.", "别只看朝阳了", "regional_ranking")]
    [InlineData("Please focus the current regional forecast result on Chaoyang and keep the grid snapshot view.", "回到全区域，但还是看快照", "regional_snapshot")]
    public async Task ProcessMessageAsyncShouldHandleChineseNaturalClearFocusFollowUps(
        string focusPrompt,
        string naturalFollowUp,
        string expectedDeliveryMode)
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = focusPrompt,
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = naturalFollowUp,
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, third);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(third.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertClearedRegionalFollowUp(outcome, expectedDeliveryMode);
    }

    [Theory]
    [InlineData("Please focus the current regional forecast result on Chaoyang and keep the grid snapshot view.", "切到东城，保持时间序列", "regional_timeseries")]
    [InlineData("Please focus the current regional forecast result on Chaoyang and show its administrative ranking context.", "切到东城，还是看排行", "regional_ranking")]
    public async Task ProcessMessageAsyncShouldHandleChineseNaturalSwitchMemberFollowUps(
        string focusPrompt,
        string naturalFollowUp,
        string expectedDeliveryMode)
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);
        var first = await StartRegionalConversationAsync(service);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = focusPrompt,
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = naturalFollowUp,
            SessionId = first.SessionId
        });

        var outcome = await CaptureRegionalFollowUpAsync(sessionStore, third);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(third.IsSuccess);
        Assert.Equal(1, planner.PlanCalls);
        AssertFocusedRegionalFollowUp(outcome, expectedDeliveryMode, "东城区", "dongcheng");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldPopulateDeliveryExecutionAndPrimaryArtifact()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new FakePlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询北京明日天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "制作成表格文件",
            SessionId = first.SessionId
        });

        Assert.True(second.IsSuccess);
        Assert.NotNull(second.Delivery);
        Assert.Equal("workflow_completed", second.Delivery!.Type);
        Assert.NotNull(second.Execution);
        Assert.Equal("completed", second.Execution!.Status);
        Assert.NotNull(second.Execution.ExecutionId);
        var primaryArtifact = Assert.Single(second.Artifacts, static artifact => artifact.Role == "primary");
        Assert.Equal("text/csv", primaryArtifact.MediaType);
        Assert.NotNull(primaryArtifact.Preview);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCarryLatestWeatherElementIntoChartFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new PrecipitationChartFollowUpPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询上海地区未来48小时降水情况"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "请把当前结果画成图表，并告诉我你使用了什么粒度。",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        var chartStep = second.Context!.StepResults[^1];
        Assert.Equal("Generate chart from the latest result set", chartStep.Description);
        Assert.Equal("precipitation", GetAnonymousProperty<string>(chartStep.Data, "Metric"));
        Assert.Equal("hourly", GetAnonymousProperty<string>(chartStep.Data, "Granularity"));
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReturnClarificationWhenRequestedForLastWeek()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京上周天气",
            PreferClarification = true
        });

        Assert.False(response.IsSuccess);
        Assert.Equal("needs_clarification", response.Status);
        Assert.NotNull(response.Clarification);
        Assert.Contains("上周", response.Message);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldBuildCompareThenChartForChartFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new MultiCityPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u67e5\u8be2\u5317\u4eac\u660e\u5929\u5929\u6c14\uff0c\u518d\u67e5\u8be2\u4e0a\u6d77\u660e\u5929\u5929\u6c14"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u751f\u6210\u5bf9\u6bd4\u56fe",
            SessionId = first.SessionId
        });

        Assert.True(second.IsSuccess);
        Assert.Equal(4, second.Context!.StepResults.Count);
        Assert.Equal("Compare the latest weather result set", second.Context.StepResults[2].Description);
        Assert.Equal("Generate chart from the latest result set", second.Context.StepResults[3].Description);
        Assert.Contains(second.Artifacts, artifact => artifact.Type == "chart_png");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCarryLatestWeatherElementIntoComparisonStepForMultiCityChartFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new PrecipitationMultiCityPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京和上海未来48小时降水情况"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "请把当前结果画成图表",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        var compareStep = second.Context!.StepResults[2];
        Assert.Equal("Compare the latest weather result set", compareStep.Description);
        Assert.Equal("precipitation", GetAnonymousProperty<string>(compareStep.Data, "ComparisonElement"));
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldRebuildRegionalSnapshotViewBeforeExportFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new RegionalFollowUpPlannerService();
        var service = CreateRegionalFollowUpChatService(sessionStore, planner);

        var first = await StartRegionalConversationAsync(service);
        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "Please focus the current regional forecast result on Chaoyang and keep the grid snapshot view.",
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "导出数据",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(third.IsSuccess);
        Assert.Equal("completed", third.Status);
        Assert.True(third.Context!.StepResults.Count >= 2);
        Assert.Equal("Rebuild the latest regional result using the current delivery semantics", third.Context.StepResults[^2].Description);
        Assert.Equal("Export the rebuilt regional result to a file", third.Context.StepResults[^1].Description);
        Assert.Contains("regional_snapshot", third.Context.StepResults[^1].Data!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(third.Artifacts, artifact => artifact.Type == "data_csv");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldBuildArtifactBundleForMultiArtifactAnalysis()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new MultiCityPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京明天天气，再查询上海明天天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "生成对比图",
            SessionId = first.SessionId
        });

        Assert.True(second.IsSuccess);
        Assert.NotNull(second.ArtifactBundle);
        Assert.NotNull(second.ArtifactBundle!.PrimaryArtifact);
        Assert.NotEmpty(second.ArtifactBundle.Summary);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReturnClarificationForMissingAnalysisTimeRange()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "分析北京和上海温度相关性并生成报告"
        });

        Assert.False(response.IsSuccess);
        Assert.Equal("needs_clarification", response.Status);
        Assert.NotNull(response.Clarification);
        Assert.Equal("time_range", response.Clarification!.Slot);
        Assert.Contains("I understand you want to run", response.Message);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReturnClarificationForMissingQueryTarget()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u5e2e\u6211\u67e5\u5929\u6c14"
        });

        Assert.False(response.IsSuccess);
        Assert.Equal("needs_clarification", response.Status);
        Assert.NotNull(response.Clarification);
        Assert.Equal("target", response.Clarification!.Slot);
        Assert.Contains("I understand", response.Message);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldAnswerCapabilityQuestionsWithoutPlannerExecution()
    {
        var planner = new ThrowingPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance,
            CreateSystemCapabilityService());

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "你有什么功能"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.Contains("天气查询", response.Message, StringComparison.Ordinal);
        Assert.Contains("图表能力", response.Message, StringComparison.Ordinal);
        Assert.Contains("WeatherAPI", response.Message, StringComparison.Ordinal);
        Assert.NotNull(response.Capability);
        Assert.Equal("General", response.Capability!.QuestionType);
        Assert.NotNull(response.Capability.Snapshot.RegionalForecast);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldAnswerEnabledDataSourcesFromSystemCapabilityService()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new ThrowingPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance,
            CreateSystemCapabilityService());

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "支持哪些数据源"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.Contains("WeatherAPI", response.Message, StringComparison.Ordinal);
        Assert.Contains("Open-Meteo", response.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("GRIB2", response.Message, StringComparison.Ordinal);
        Assert.NotNull(response.Capability);
        Assert.Equal("DataSources", response.Capability!.QuestionType);
        Assert.Contains(response.Capability.Snapshot.DataSources, static source => source.Name == "WeatherAPI");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldUseClassifierForCapabilityFollowUpInsteadOfClarification()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var classifier = new StubCapabilityIntentClassifier(message =>
        {
            return message switch
            {
                "你有什么功能" => new CapabilityIntentClassificationResult
                {
                    Intent = CapabilityIntentKind.CapabilityQuery,
                    Topic = CapabilityIntentTopic.General,
                    Confidence = 0.95,
                    Reason = "general_capability"
                },
                "你能做哪些图" => new CapabilityIntentClassificationResult
                {
                    Intent = CapabilityIntentKind.CapabilityQuery,
                    Topic = CapabilityIntentTopic.Charts,
                    IsFollowUpToPreviousTurn = true,
                    Confidence = 0.96,
                    Reason = "capability_follow_up"
                },
                _ => new CapabilityIntentClassificationResult()
            };
        });

        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new ThrowingPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance,
            CreateSystemCapabilityService(),
            classifier);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "你有什么功能"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "你能做哪些图",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.Contains("line_chart", second.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("哪个城市", second.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldBypassClassifierForObviousCapabilityQuestion()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new ThrowingPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance,
            CreateSystemCapabilityService(),
            new ThrowingCapabilityIntentClassifier());

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "支持哪些数据源"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.Contains("WeatherAPI", response.Message, StringComparison.Ordinal);
        Assert.Contains("Open-Meteo", response.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldBypassClassifierForObviousWeatherElementsCapabilityQuestion()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new ThrowingPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance,
            CreateSystemCapabilityService(),
            new ThrowingCapabilityIntentClassifier());

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "你还可以查询哪些气象要素"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.Contains("温度", response.Message, StringComparison.Ordinal);
        Assert.Contains("空气质量", response.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("HttpClient.Timeout", response.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldBypassClassifierForWeatherElementsQuestionWithFollowUpWording()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new ThrowingPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance,
            CreateSystemCapabilityService(),
            new ThrowingCapabilityIntentClassifier());

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "你还能查询哪些气象要素？"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.Contains("温度", response.Message, StringComparison.Ordinal);
        Assert.Contains("湿度", response.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("The operation was canceled", response.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldUseClassifierForWeatherElementsFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var classifier = new StubCapabilityIntentClassifier(message =>
        {
            return message switch
            {
                "帮我查询石家庄明天天气" => new CapabilityIntentClassificationResult(),
                "你还可以查询哪些气象要素" => new CapabilityIntentClassificationResult
                {
                    Intent = CapabilityIntentKind.CapabilityQuery,
                    Topic = CapabilityIntentTopic.WeatherElements,
                    IsFollowUpToPreviousTurn = true,
                    Confidence = 0.92,
                    Reason = "weather_elements_follow_up"
                },
                _ => new CapabilityIntentClassificationResult()
            };
        });

        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new WeatherFollowUpPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance,
            CreateSystemCapabilityService(),
            classifier);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询石家庄明天天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "你还可以查询哪些气象要素",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.Contains("温度", second.Message, StringComparison.Ordinal);
        Assert.Contains("湿度", second.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("哪个城市", second.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldFallBackToNormalFlowWhenClassifierConfidenceIsLow()
    {
        var planner = new CapturingPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance,
            CreateSystemCapabilityService(),
            new StubCapabilityIntentClassifier(_ => new CapabilityIntentClassificationResult
            {
                Intent = CapabilityIntentKind.CapabilityQuery,
                Topic = CapabilityIntentTopic.Charts,
                Confidence = 0.35,
                Reason = "low_confidence"
            }));

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "给我画北京明天温度图"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.Equal("给我画北京明天温度图", planner.LastPlannedQuery);
    }

    [Fact]
    public void ProcessMessageAsyncShouldNormalizeMojibakeBeforePlanning()
    {
        var sanitizerType = typeof(ChatService).Assembly.GetType("WeatherPlanner.Infrastructure.Services.QueryTextSanitizer");
        Assert.NotNull(sanitizerType);
        var normalizeMethod = sanitizerType!.GetMethod("Normalize", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        Assert.NotNull(normalizeMethod);

        var normalized = normalizeMethod!.Invoke(null, ["鏌ヨ鍞愬北鏈潵涓€鍛ㄩ檷姘撮噺"]);

        Assert.Equal("查询唐山未来一周降水量", normalized);
    }

    [Fact]
    public void ProcessMessageAsyncShouldNormalizeCapabilityQuestionMojibake()
    {
        var sanitizerType = typeof(ChatService).Assembly.GetType("WeatherPlanner.Infrastructure.Services.QueryTextSanitizer");
        Assert.NotNull(sanitizerType);
        var normalizeMethod = sanitizerType!.GetMethod("Normalize", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        Assert.NotNull(normalizeMethod);

        var normalized = normalizeMethod!.Invoke(null, ["浣犺繕鑳芥煡璇㈠摢浜涙皵璞¤绱狅紵"]);

        Assert.Equal("你还能查询哪些气象要素？", normalized);
    }

    [Fact]
    public void ProcessMessageAsyncShouldNormalizeAlternativeCapabilityQuestionMojibake()
    {
        var sanitizerType = typeof(ChatService).Assembly.GetType("WeatherPlanner.Infrastructure.Services.QueryTextSanitizer");
        Assert.NotNull(sanitizerType);
        var normalizeMethod = sanitizerType!.GetMethod("Normalize", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        Assert.NotNull(normalizeMethod);

        var normalized = normalizeMethod!.Invoke(null, ["杩樿兘鏌ヨ鍝簺姘旇薄瑕佺礌锛?"]);

        Assert.Equal("还能查询哪些气象要素？", normalized);
    }

    [Fact]
    public void ProcessMessageAsyncShouldNormalizeShijiazhuangWeatherQueryMojibake()
    {
        var sanitizerType = typeof(ChatService).Assembly.GetType("WeatherPlanner.Infrastructure.Services.QueryTextSanitizer");
        Assert.NotNull(sanitizerType);
        var normalizeMethod = sanitizerType!.GetMethod("Normalize", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        Assert.NotNull(normalizeMethod);

        var normalized = normalizeMethod!.Invoke(null, ["鏌ヨ鐭冲搴勬槑鏃ュぉ姘?"]);

        Assert.Equal("查询石家庄明日天气", normalized);
    }

    [Fact]
    public void ProcessMessageAsyncShouldNormalizePressureQueryMojibake()
    {
        var sanitizerType = typeof(ChatService).Assembly.GetType("WeatherPlanner.Infrastructure.Services.QueryTextSanitizer");
        Assert.NotNull(sanitizerType);
        var normalizeMethod = sanitizerType!.GetMethod("Normalize", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        Assert.NotNull(normalizeMethod);

        var normalized = normalizeMethod!.Invoke(null, ["鏌ヨ涓嬪懆鍖椾含鐨勬皵鍘?"]);

        Assert.Equal("查询下周北京的气压", normalized);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReturnClarificationForMissingThresholdValue()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u7edf\u8ba1\u6df1\u5733\u4e0a\u5468\u9ad8\u6e29\u6301\u7eed\u65f6\u957f\u5e76\u5bfc\u51fa"
        });

        Assert.False(response.IsSuccess);
        Assert.Equal("needs_clarification", response.Status);
        Assert.NotNull(response.Clarification);
        Assert.Equal("threshold_value", response.Clarification!.Slot);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldAskNextMissingSlotAcrossMultipleTurns()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "分析相关性并生成报告"
        });

        Assert.False(first.IsSuccess);
        Assert.Equal("needs_clarification", first.Status);
        Assert.NotNull(first.Clarification);
        Assert.Equal("target", first.Clarification!.Slot);

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u5317\u4eac\u548c\u4e0a\u6d77",
            SessionId = first.SessionId
        });

        Assert.False(second.IsSuccess);
        Assert.Equal("needs_clarification", second.Status);
        Assert.NotNull(second.Clarification);
        Assert.Equal("time_range", second.Clarification!.Slot);
        Assert.Contains("I understand you want to run", second.Message);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCompleteAfterMultipleClarificationTurns()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "分析相关性并生成报告"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u5317\u4eac\u548c\u4e0a\u6d77",
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u4e0a\u5468\uff0c\u9010\u5c0f\u65f6",
            SessionId = first.SessionId
        });

        Assert.Equal("needs_clarification", first.Status);
        Assert.Equal("needs_clarification", second.Status);
        Assert.True(third.IsSuccess);
        Assert.Equal("completed", third.Status);
        Assert.NotNull(third.Context);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldSendMergedMultiSlotQueryToPlanner()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new CapturingPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u5206\u6790\u76f8\u5173\u6027\u5e76\u751f\u6210\u62a5\u544a"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u5317\u4eac\u548c\u4e0a\u6d77",
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "\u4e0a\u5468\uff0c\u9010\u5c0f\u65f6",
            SessionId = first.SessionId
        });

        Assert.Equal("needs_clarification", first.Status);
        Assert.Equal("needs_clarification", second.Status);
        Assert.True(third.IsSuccess);
        Assert.NotNull(planner.LastPlannedQuery);
        Assert.Contains("\u5317\u4eac", planner.LastPlannedQuery!, StringComparison.Ordinal);
        Assert.Contains("\u4e0a\u6d77", planner.LastPlannedQuery!, StringComparison.Ordinal);
        Assert.Contains("\u4e0a\u5468", planner.LastPlannedQuery!, StringComparison.Ordinal);
        Assert.Contains("\u9010\u5c0f\u65f6", planner.LastPlannedQuery!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCreateScheduledTaskFromSingleTurnWorkflowRequest()
    {
        var scheduler = new FakeSchedulerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京和上海上周天气，做相关性分析，以后每周一早上8点都这样做"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.ScheduledTask);
        Assert.NotNull(response.ScheduledTaskSummary);
        Assert.Contains("每周一", response.ScheduledTaskSummary!.ScheduleDescription);
        Assert.Equal("0 0 8 ? * MON", response.ScheduledTask!.CronExpression);
        Assert.Contains("北京", response.ScheduledTask.WorkflowQuery);
        Assert.DoesNotContain("每周一", response.ScheduledTask.WorkflowQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCreateScheduledTaskFromSingleTurnDailyWorkflowRequest()
    {
        var scheduler = new FakeSchedulerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京明日早上8点天气，并设置成任务每天晚上20时执行"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.ScheduledTask);
        Assert.NotNull(response.ScheduledTaskSummary);
        Assert.Equal("0 0 20 * * ?", response.ScheduledTask!.CronExpression);
        Assert.Contains("每天", response.ScheduledTaskSummary!.ScheduleDescription);
        Assert.Contains("查询北京明日早上8点天气", response.ScheduledTask.WorkflowQuery);
        Assert.DoesNotContain("设置成任务", response.ScheduledTask.WorkflowQuery, StringComparison.Ordinal);
        Assert.DoesNotContain("每天晚上20时执行", response.ScheduledTask.WorkflowQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldClarifyThenCreateScheduledTaskFromFollowUpRequest()
    {
        var scheduler = new FakeSchedulerService();
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new MultiCityPlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "分析北京和上海上周逐小时温度相关性并生成报告"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "以后每周一这样做",
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "早上8点",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.Equal("needs_clarification", second.Status);
        Assert.Equal("schedule_time", second.Clarification!.Slot);
        Assert.True(third.IsSuccess);
        Assert.NotNull(third.ScheduledTask);
        Assert.Equal("0 0 8 ? * MON", third.ScheduledTask!.CronExpression);
        Assert.Contains("分析北京和上海上周逐小时温度相关性并生成报告", third.ScheduledTask.WorkflowQuery);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCreateDailyScheduledTaskFromFollowUpWorkflowReference()
    {
        var scheduler = new FakeSchedulerService();
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询北京明日天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "把刚才这条查询设成每天晚上20点执行",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.NotNull(second.ScheduledTask);
        Assert.Equal("0 0 20 * * ?", second.ScheduledTask!.CronExpression);
        Assert.Contains("帮我查询北京明日天气", second.ScheduledTask.WorkflowQuery);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCreateWorkdayScheduledTaskFromFollowUpWorkflowReference()
    {
        var scheduler = new FakeSchedulerService();
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询北京明日天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "把刚才这条查询设成工作日早上8点执行",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.NotNull(second.ScheduledTask);
        Assert.Equal("0 0 8 ? * MON-FRI", second.ScheduledTask!.CronExpression);
        Assert.Contains("帮我查询北京明日天气", second.ScheduledTask.WorkflowQuery);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCreateColloquialDailyScheduledTaskFromSingleTurnRequest()
    {
        var scheduler = new FakeSchedulerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京明日天气，以后晚8点自动查"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.ScheduledTask);
        Assert.Equal("0 0 20 * * ?", response.ScheduledTask!.CronExpression);
        Assert.Contains("查询北京明日天气", response.ScheduledTask.WorkflowQuery);
        Assert.DoesNotContain("晚8点自动查", response.ScheduledTask.WorkflowQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldClarifyScheduleTimeForWorkdayMorningRequestWithoutConcreteHour()
    {
        var scheduler = new FakeSchedulerService();
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询北京明日天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "把刚才这条查询设成工作日早上执行",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.Equal("needs_clarification", second.Status);
        Assert.Equal("schedule_time", second.Clarification!.Slot);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldClarifyScheduleTimeForColloquialDailyRunOncePromptWithoutConcreteHour()
    {
        var scheduler = new FakeSchedulerService();
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询北京明日天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "以后每天帮我跑一次",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.Equal("needs_clarification", second.Status);
        Assert.Equal("schedule_time", second.Clarification!.Slot);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCreateDailyScheduledTaskFromRepeatExecutionPrompt()
    {
        var scheduler = new FakeSchedulerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京明日天气，以后晚8点重复执行"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.ScheduledTask);
        Assert.Equal("0 0 20 * * ?", response.ScheduledTask!.CronExpression);
        Assert.Contains("查询北京明日天气", response.ScheduledTask.WorkflowQuery);
        Assert.DoesNotContain("晚8点重复执行", response.ScheduledTask.WorkflowQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCreateWorkdayScheduledTaskFromAutoSendPrompt()
    {
        var scheduler = new FakeSchedulerService();
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询北京明日天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "把刚才这条查询设成每周一到周五晚上8点自动发我",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.NotNull(second.ScheduledTask);
        Assert.Equal("0 0 20 ? * MON-FRI", second.ScheduledTask!.CronExpression);
        Assert.Contains("帮我查询北京明日天气", second.ScheduledTask.WorkflowQuery);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldClarifyWorkflowReferenceWhenMultipleSchedulableFlowsExist()
    {
        var scheduler = new FakeSchedulerService();
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询北京明日天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "帮我查询上海明日天气",
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "以后每周一早上8点这样做",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("needs_clarification", third.Status);
        Assert.Equal("schedule_target_ref", third.Clarification!.Slot);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldPersistCompletedTurnToSessionHistory()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京明日天气"
        });

        var session = await sessionStore.GetSessionAsync(response.SessionId!);

        Assert.NotNull(session);
        var turn = Assert.Single(session!.Turns);
        Assert.Equal("completed", turn.Status);
        Assert.Equal("查询北京明日天气", turn.UserMessage);
        Assert.False(string.IsNullOrWhiteSpace(turn.AssistantMessage));
        Assert.True(turn.IsSuccess);
        Assert.NotNull(turn.CompletedAt);
        Assert.NotNull(turn.Execution);
        Assert.NotNull(turn.Delivery);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldPersistClarificationTurnToSessionHistory()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new FakePlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "分析北京和上海温度相关性并生成报告"
        });

        var session = await sessionStore.GetSessionAsync(response.SessionId!);

        Assert.NotNull(session);
        var turn = Assert.Single(session!.Turns);
        Assert.Equal("needs_clarification", turn.Status);
        Assert.Equal("分析北京和上海温度相关性并生成报告", turn.UserMessage);
        Assert.Equal(response.PendingActionRef, turn.PendingActionRef);
        Assert.NotNull(turn.Clarification);
        Assert.False(turn.IsSuccess);
        Assert.NotNull(turn.CompletedAt);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldPersistFailedTurnToSessionHistory()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new ThrowingPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京明日天气"
        });

        var session = await sessionStore.GetSessionAsync(response.SessionId!);

        Assert.NotNull(session);
        var turn = Assert.Single(session!.Turns);
        Assert.Equal("failed", turn.Status);
        Assert.Equal("查询北京明日天气", turn.UserMessage);
        Assert.False(turn.IsSuccess);
        Assert.Equal("planner exploded", turn.Error);
        Assert.NotNull(turn.CompletedAt);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReturnSummaryFirstHistoricalMonthDecision()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new HistoricalDeliveryPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京过去1个月的能见度"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.DeliveryDecision);
        Assert.Equal("medium", response.DeliveryDecision!.ResultSize);
        Assert.Equal("hourly", response.DeliveryDecision.EffectiveGranularity);
        Assert.False(response.DeliveryDecision.AutoVisualizationIncluded);
        Assert.Contains("chart", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("export", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("slice_by_time", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("aggregate_daily", response.DeliveryDecision.SuggestedNextActions);
        Assert.DoesNotContain("aggregate_weekly", response.DeliveryDecision.SuggestedNextActions);
        Assert.Equal(24 * 30, response.DeliveryDecision.PointCount);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReturnWeeklySummaryFirstDecisionForHistoricalYearRange()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new HistoricalDeliveryPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京过去1年的降水"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.DeliveryDecision);
        Assert.Equal("weekly", response.DeliveryDecision!.EffectiveGranularity);
        Assert.False(response.DeliveryDecision.AutoVisualizationIncluded);
        Assert.Contains("aggregate_weekly", response.DeliveryDecision.AppliedTransformations);
        Assert.Contains("chart", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("export", response.DeliveryDecision.SuggestedNextActions);
        Assert.DoesNotContain("slice_by_time", response.DeliveryDecision.SuggestedNextActions);
        Assert.DoesNotContain("aggregate_weekly", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("one year", response.DeliveryDecision.Reason ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldAggregateHistoricalThreeMonthRangeToDailySummaryFirst()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new HistoricalDeliveryPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京过去3个月的气温"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.DeliveryDecision);
        Assert.Equal("large", response.DeliveryDecision!.ResultSize);
        Assert.Equal("daily", response.DeliveryDecision.EffectiveGranularity);
        Assert.False(response.DeliveryDecision.AutoVisualizationIncluded);
        Assert.Contains("resample_daily", response.DeliveryDecision.AppliedTransformations);
        Assert.Contains("chart", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("export", response.DeliveryDecision.SuggestedNextActions);
        Assert.DoesNotContain("slice_by_time", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("aggregate_weekly", response.DeliveryDecision.SuggestedNextActions);
        Assert.DoesNotContain("aggregate_daily", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("90 days", response.DeliveryDecision.Reason ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("run", response.DeliveryDecision.SuggestedActionModes["export"]);
        Assert.Equal("run", response.DeliveryDecision.SuggestedActionModes["aggregate_weekly"]);
        Assert.Equal("draft", response.DeliveryDecision.SuggestedActionModes["chart"]);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldKeepHistoricalSixMonthRangeSummaryFirstWithDailyGranularity()
    {
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new HistoricalDeliveryPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance),
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京过去6个月的气温"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.NotNull(response.DeliveryDecision);
        Assert.Equal("large", response.DeliveryDecision!.ResultSize);
        Assert.Equal("daily", response.DeliveryDecision.EffectiveGranularity);
        Assert.False(response.DeliveryDecision.AutoVisualizationIncluded);
        Assert.Contains("resample_daily", response.DeliveryDecision.AppliedTransformations);
        Assert.Contains("chart", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("export", response.DeliveryDecision.SuggestedNextActions);
        Assert.DoesNotContain("slice_by_time", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("aggregate_weekly", response.DeliveryDecision.SuggestedNextActions);
        Assert.DoesNotContain("aggregate_daily", response.DeliveryDecision.SuggestedNextActions);
        Assert.Contains("90 days", response.DeliveryDecision.Reason ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldRebuildHistoricalDailyViewBeforeExportFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new HistoricalDeliveryPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京过去3个月的气温"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "导出当前结果",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.True(second.Context!.StepResults.Count >= 2);
        var rebuildStep = second.Context.StepResults[^2];
        var exportStep = second.Context.StepResults[^1];
        Assert.Equal("Rebuild the latest weather result using the current delivery semantics", rebuildStep.Description);
        Assert.Equal("Export the rebuilt weather result to a file", exportStep.Description);
        Assert.Contains("raw_daily_weather", exportStep.Data!.ToString());
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldBypassCapabilityAnswerForConcreteExportFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new HistoricalDeliveryPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance,
            CreateSystemCapabilityService());

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京过去3个月的气温"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "请把刚才这份“上海市温度结果”结果当前的日级结果导出成 CSV。",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.True(second.Context!.StepResults.Count >= 2);
        Assert.Equal("Rebuild the latest weather result using the current delivery semantics", second.Context.StepResults[^2].Description);
        Assert.Equal("Export the rebuilt weather result to a file", second.Context.StepResults[^1].Description);
        Assert.Contains(second.Artifacts, artifact => artifact.Type == "data_csv");
        Assert.DoesNotContain("当前和报告、导出相关的能力有", second.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldRebuildHistoricalDailyViewBeforeChartFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new HistoricalDeliveryPlannerService(),
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京过去3个月的气温"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "请把刚才这份“东城区温度结果”结果画成图表，并告诉我你使用了什么粒度。",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.True(second.Context!.StepResults.Count >= 2);
        var rebuildStep = second.Context.StepResults[^2];
        var chartStep = second.Context.StepResults[^1];
        Assert.Equal("Rebuild the latest weather result using the current delivery semantics", rebuildStep.Description);
        Assert.Equal("Generate chart from the latest result set", chartStep.Description);
        Assert.Contains(second.Artifacts, artifact => artifact.Type == "chart_png");
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldCreateScheduledTaskFromCurrentResultSchedulePromptUsingOriginalWorkflowQuery()
    {
        var scheduler = new FakeSchedulerService();
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            new HistoricalDeliveryPlannerService(),
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询下周北京天气"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "请把刚才这份“东城区温度结果”结果整理成一个可重复执行的调度任务。",
            SessionId = first.SessionId
        });

        var third = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "每天15时执行",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.Equal("needs_clarification", second.Status);
        Assert.True(third.IsSuccess);
        Assert.NotNull(third.ScheduledTask);
        Assert.Equal("0 0 15 * * ?", third.ScheduledTask!.CronExpression);
        Assert.Contains("查询下周北京天气", third.ScheduledTask.WorkflowQuery);
        Assert.DoesNotContain("整理成一个可重复执行的调度任务", third.ScheduledTask.WorkflowQuery, StringComparison.Ordinal);
        Assert.DoesNotContain("执行频率为", third.ScheduledTask.WorkflowQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReuseLatestHistoricalWeatherContextForAggregateDailyFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new HistoricalProcessingFollowUpPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询2026年3月1日-2026年3月31日北京的气温"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "请按日平均重新整理刚才这份“东城区温度结果”结果。",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.Equal(1, planner.PlanCalls);

        var weatherResult = Assert.IsType<WeatherQueryResult>(Assert.Single(second.Context!.StepResults).Data);
        Assert.NotNull(weatherResult.RequestedTask);
        Assert.Equal("historical", weatherResult.RequestedTask!.QueryMode);
        Assert.Equal("daily", weatherResult.RequestedTask.Granularity);
        Assert.Equal("aggregate_daily", weatherResult.RequestedTask.Processing.Mode);
        Assert.Equal("mean", weatherResult.RequestedTask.Processing.RequestedAggregation);
        Assert.Equal(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), weatherResult.RequestedTask.TimeRange.StartTime?.ToUniversalTime());
        Assert.Equal(new DateTime(2026, 3, 31, 23, 0, 0, DateTimeKind.Utc), weatherResult.RequestedTask.TimeRange.EndTime?.ToUniversalTime());
        Assert.Contains("temperature", weatherResult.RequestedTask.Elements);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReuseLatestHistoricalWeatherContextForAggregateDailyCurrentResultFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new HistoricalProcessingFollowUpPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询2026年3月1日-2026年3月31日北京的气温"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "请按日平均重新整理当前结果。",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.Equal(1, planner.PlanCalls);

        var weatherResult = Assert.IsType<WeatherQueryResult>(Assert.Single(second.Context!.StepResults).Data);
        Assert.NotNull(weatherResult.RequestedTask);
        Assert.Equal("historical", weatherResult.RequestedTask!.QueryMode);
        Assert.Equal("daily", weatherResult.RequestedTask.Granularity);
        Assert.Equal("aggregate_daily", weatherResult.RequestedTask.Processing.Mode);
        Assert.Equal("mean", weatherResult.RequestedTask.Processing.RequestedAggregation);
        Assert.Equal(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), weatherResult.RequestedTask.TimeRange.StartTime?.ToUniversalTime());
        Assert.Equal(new DateTime(2026, 3, 31, 23, 0, 0, DateTimeKind.Utc), weatherResult.RequestedTask.TimeRange.EndTime?.ToUniversalTime());
        Assert.Contains("temperature", weatherResult.RequestedTask.Elements);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldReuseLatestHistoricalWeatherContextForCustomSliceCurrentResultFollowUp()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new HistoricalProcessingFollowUpPlannerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var first = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询2026年3月1日-2026年3月31日北京的气温"
        });

        var second = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "Please keep only the data at 09:30 each day from the current result and show the result again.",
            SessionId = first.SessionId
        });

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal("completed", second.Status);
        Assert.Equal(1, planner.PlanCalls);

        var weatherResult = Assert.IsType<WeatherQueryResult>(Assert.Single(second.Context!.StepResults).Data);
        Assert.NotNull(weatherResult.RequestedTask);
        Assert.Equal("historical", weatherResult.RequestedTask!.QueryMode);
        Assert.Equal("hourly", weatherResult.RequestedTask.Granularity);
        Assert.Equal("fixed_time_slice", weatherResult.RequestedTask.Processing.Mode);
        Assert.Equal("09:30", weatherResult.RequestedTask.Processing.FixedTimeSlice);
        Assert.Equal(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), weatherResult.RequestedTask.TimeRange.StartTime?.ToUniversalTime());
        Assert.Equal(new DateTime(2026, 3, 31, 23, 0, 0, DateTimeKind.Utc), weatherResult.RequestedTask.TimeRange.EndTime?.ToUniversalTime());
        Assert.Contains("temperature", weatherResult.RequestedTask.Elements);
    }

    [Fact]
    public async Task ProcessMessageAsyncShouldTreatDailyFixedTimeWeatherQueryAsWeatherWorkflowInsteadOfSchedule()
    {
        var sessionStore = new InMemorySessionStore(NullLogger<InMemorySessionStore>.Instance);
        var planner = new CapturingPlannerService();
        var scheduler = new FakeSchedulerService();
        var service = new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            scheduler,
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);

        var response = await service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询上海去年2月的天气，取每天14时的温度"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal("completed", response.Status);
        Assert.Equal("查询上海去年2月的天气，取每天14时的温度", planner.LastPlannedQuery);
        Assert.Empty(await scheduler.GetAllTasksAsync());
        Assert.DoesNotContain("Created scheduled task", response.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("打开任务详情", response.Message, StringComparison.Ordinal);
    }

    private class FakePlannerService : IPlannerService
    {
        public virtual Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            return Task.FromResult(new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = userQuery,
                Reasoning = "fake plan",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = "鏌ヨ鍖椾含鏄庢棩澶╂皵",
                        PluginName = "WeatherPlugin",
                        Parameters = new Dictionary<string, object>
                        {
                            ["city"] = "鍖椾含",
                            ["timeType"] = "forecast"
                        }
                    }
                ]
            });
        }

        public Task<ExecutionResult> ExecuteAsync(PlanningResult plan, ExecutionContextModel context)
        {
            var result = new ExecutionResult
            {
                ExecutionId = context.ExecutionId,
                IsSuccess = true,
                StartedAt = DateTime.UtcNow.AddSeconds(-1),
                CompletedAt = DateTime.UtcNow
            };

            foreach (var step in plan.Steps.OrderBy(static step => step.Order))
            {
                result.StepResults.Add(CreateStepResult(step));
            }

            context.StepResults.AddRange(result.StepResults);
            return Task.FromResult(result);
        }

        protected virtual StepResult CreateStepResult(ExecutionStep step)
        {
            if (step.PluginName == "ExportPlugin")
            {
                var exportPath = Path.Combine(Path.GetTempPath(), $"weatherplanner-export-{Guid.NewGuid():N}.csv");
                File.WriteAllText(exportPath, "city,temperature");
                return new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = step.Description,
                    IsSuccess = true,
                    Data = new
                    {
                        Format = "csv",
                        FilePath = exportPath,
                        ExportTarget = step.Parameters.TryGetValue("exportTarget", out var exportTarget) ? exportTarget : null
                    },
                    Artifacts =
                    [
                        new ChatArtifact
                        {
                            Type = "data_csv",
                            FilePath = exportPath,
                            Label = Path.GetFileName(exportPath)
                        }
                    ],
                    Summary = new SummaryResult { Content = "瀵煎嚭鎴愬姛" }
                };
            }

            if (step.PluginName == "ChartPlugin")
            {
                var chartPath = Path.Combine(Path.GetTempPath(), $"weatherplanner-chart-{Guid.NewGuid():N}.png");
                File.WriteAllText(chartPath, "png");
                return new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = step.Description,
                    IsSuccess = true,
                    Data = new
                    {
                        ChartType = "hourly_line_png",
                        FilePath = chartPath,
                        Metric = step.Parameters.TryGetValue("metric", out var metric) ? metric?.ToString() : null,
                        Granularity = step.Parameters.TryGetValue("granularity", out var granularity) ? granularity?.ToString() : null
                    },
                    Artifacts =
                    [
                        new ChatArtifact
                        {
                            Type = "chart_png",
                            FilePath = chartPath,
                            Label = Path.GetFileName(chartPath)
                        }
                    ],
                    Summary = new SummaryResult { Content = "鍥捐〃鐢熸垚鎴愬姛" }
                };
            }

            if (step.PluginName == "ComparePlugin")
            {
                return new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = step.Description,
                    IsSuccess = true,
                    Data = new
                    {
                        ResultType = "weather.compare.series",
                        ComparisonElement = step.Parameters.TryGetValue("comparisonElements", out var comparisonElements) ? comparisonElements?.ToString() : null
                    },
                    Summary = new SummaryResult { Content = "瀵规瘮鍒嗘瀽瀹屾垚" }
                };
            }

            return new StepResult
            {
                StepId = Guid.NewGuid().ToString(),
                Description = step.Description,
                IsSuccess = true,
                RawDataRef = "weather://step/fake",
                Data = new WeatherQueryResult
                {
                    Success = true,
                    City = "鍖椾含",
                    LocationName = "鍖椾含",
                    SourceName = "Open-Meteo",
                    Summary = "鍖椾含澶╂皵"
                },
                Summary = new SummaryResult { Content = "鍖椾含澶╂皵" }
            };
        }
    }

    private sealed class MultiCityPlannerService : FakePlannerService
    {
        public override Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            return Task.FromResult(new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = userQuery,
                Reasoning = "fake multi-city plan",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = "鏌ヨ鍖椾含鏄庢棩澶╂皵",
                        PluginName = "WeatherPlugin",
                        Parameters = new Dictionary<string, object> { ["city"] = "鍖椾含", ["timeType"] = "forecast" }
                    },
                    new ExecutionStep
                    {
                        Order = 2,
                        Description = "鏌ヨ涓婃捣鏄庢棩澶╂皵",
                        PluginName = "WeatherPlugin",
                        Parameters = new Dictionary<string, object> { ["city"] = "涓婃捣", ["timeType"] = "forecast" }
                    }
                ]
            });
        }

        protected override StepResult CreateStepResult(ExecutionStep step)
        {
            if (step.PluginName == "WeatherPlugin")
            {
                var city = step.Parameters.TryGetValue("city", out var cityValue) ? cityValue?.ToString() ?? "Unknown" : "Unknown";
                return new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = step.Description,
                    IsSuccess = true,
                    RawDataRef = $"weather://step/{city}",
                    Data = new WeatherQueryResult
                    {
                        Success = true,
                        City = city,
                        LocationName = city,
                        SourceName = "Open-Meteo",
                        Summary = $"{city}澶╂皵"
                    },
                    Summary = new SummaryResult { Content = $"{city}澶╂皵" }
                };
            }

            return base.CreateStepResult(step);
        }
    }

    private sealed class PrecipitationMultiCityPlannerService : FakePlannerService
    {
        public override Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            return Task.FromResult(new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = userQuery,
                Reasoning = "fake multi-city precipitation plan",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = "查询北京市未来48小时降水",
                        PluginName = "WeatherPlugin",
                        Parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["city"] = "北京市",
                            ["locationName"] = "北京市",
                            ["timeType"] = "forecast",
                            ["days"] = 2,
                            ["requiredParameters"] = new[] { "precipitation" }
                        }
                    },
                    new ExecutionStep
                    {
                        Order = 2,
                        Description = "查询上海市未来48小时降水",
                        PluginName = "WeatherPlugin",
                        Parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["city"] = "上海市",
                            ["locationName"] = "上海市",
                            ["timeType"] = "forecast",
                            ["days"] = 2,
                            ["requiredParameters"] = new[] { "precipitation" }
                        }
                    }
                ]
            });
        }

        protected override StepResult CreateStepResult(ExecutionStep step)
        {
            if (!string.Equals(step.PluginName, "WeatherPlugin", StringComparison.OrdinalIgnoreCase))
            {
                return base.CreateStepResult(step);
            }

            var taskRequest = WeatherTaskRequestFactory.FromParameters(step.Parameters, userQuery: "多城市降水");
            var city = taskRequest.Target.City ?? step.Parameters["city"]?.ToString() ?? "Unknown";
            var start = new DateTime(2026, 4, 23, 0, 0, 0, DateTimeKind.Utc);
            var hourly = Enumerable.Range(0, 48)
                .Select(index => new HourlyWeatherData
                {
                    Time = start.AddHours(index),
                    Precipitation = index % 6 == 0 ? (city.Contains("北京", StringComparison.Ordinal) ? 0.8 : 1.2) : 0
                })
                .ToList();

            var weatherResult = new WeatherQueryResult
            {
                Success = true,
                City = city,
                LocationName = city,
                SourceName = "Open-Meteo",
                TimeType = WeatherTimeType.Forecast,
                StartTime = start,
                EndTime = start.AddHours(47),
                TimeZone = "Asia/Shanghai",
                RequestedInterval = "hourly",
                RequestedTask = taskRequest,
                RequestedElements = ["precipitation"],
                HourlyData = hourly,
                Summary = $"{city}降水"
            };
            weatherResult.UpdateCoverageMetadata();

            return new StepResult
            {
                StepId = Guid.NewGuid().ToString(),
                Description = step.Description,
                IsSuccess = true,
                RawDataRef = $"weather://step/{city}",
                Data = weatherResult,
                Summary = new SummaryResult { Content = $"{city}降水" }
            };
        }
    }

    private sealed class PrecipitationChartFollowUpPlannerService : IPlannerService
    {
        public Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            return Task.FromResult(new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = userQuery,
                Reasoning = "precipitation chart follow-up test plan",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = "查询上海市天气",
                        PluginName = "WeatherPlugin",
                        Parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["city"] = "上海市",
                            ["locationName"] = "上海市",
                            ["timeType"] = "forecast",
                            ["days"] = 3,
                            ["requiredParameters"] = new[] { "precipitation" }
                        }
                    }
                ]
            });
        }

        public Task<ExecutionResult> ExecuteAsync(PlanningResult plan, ExecutionContextModel context)
        {
            var result = new ExecutionResult
            {
                ExecutionId = context.ExecutionId,
                IsSuccess = true,
                StartedAt = DateTime.UtcNow.AddSeconds(-1),
                CompletedAt = DateTime.UtcNow
            };

            foreach (var step in plan.Steps.OrderBy(static step => step.Order))
            {
                if (string.Equals(step.PluginName, "WeatherPlugin", StringComparison.OrdinalIgnoreCase))
                {
                    var taskRequest = WeatherTaskRequestFactory.FromParameters(step.Parameters, userQuery: plan.OriginalQuery);
                    var weatherResult = new WeatherQueryResult
                    {
                        Success = true,
                        City = "上海市",
                        LocationName = "上海市",
                        Latitude = 31.2304,
                        Longitude = 121.4737,
                        TimeType = WeatherTimeType.Forecast,
                        StartTime = new DateTime(2026, 4, 23, 0, 0, 0, DateTimeKind.Utc),
                        EndTime = new DateTime(2026, 4, 25, 23, 0, 0, DateTimeKind.Utc),
                        TimeZone = "Asia/Shanghai",
                        RequestedInterval = "hourly",
                        RequestedTask = taskRequest,
                        RequestedElements = ["precipitation"],
                        HourlyData = Enumerable.Range(0, 72)
                            .Select(offset => new HourlyWeatherData
                            {
                                Time = new DateTime(2026, 4, 23, 0, 0, 0, DateTimeKind.Utc).AddHours(offset),
                                Precipitation = offset % 6 == 0 ? 1.2 : 0
                            })
                            .ToList()
                    };
                    weatherResult.UpdateCoverageMetadata();

                    result.StepResults.Add(new StepResult
                    {
                        StepId = Guid.NewGuid().ToString(),
                        Description = step.Description,
                        IsSuccess = true,
                        RawDataRef = $"weather://step/{Guid.NewGuid():N}",
                        Data = weatherResult,
                        Summary = new SummaryResult { Content = "上海市 precipitation result" }
                    });
                    continue;
                }

                if (string.Equals(step.PluginName, "ChartPlugin", StringComparison.OrdinalIgnoreCase))
                {
                    var chartPath = Path.Combine(Path.GetTempPath(), $"weatherplanner-chart-{Guid.NewGuid():N}.png");
                    File.WriteAllText(chartPath, "png");
                    result.StepResults.Add(new StepResult
                    {
                        StepId = Guid.NewGuid().ToString(),
                        Description = step.Description,
                        IsSuccess = true,
                        Data = new
                        {
                            ChartType = "hourly_line_png",
                            FilePath = chartPath,
                            Metric = step.Parameters.TryGetValue("metric", out var metric) ? metric?.ToString() : null,
                            Granularity = step.Parameters.TryGetValue("granularity", out var granularity) ? granularity?.ToString() : null
                        },
                        Artifacts =
                        [
                            new ChatArtifact
                            {
                                Type = "chart_png",
                                FilePath = chartPath,
                                Label = Path.GetFileName(chartPath)
                            }
                        ],
                        Summary = new SummaryResult { Content = "chart generated" }
                    });
                }
            }

            context.StepResults.AddRange(result.StepResults);
            return Task.FromResult(result);
        }
    }

    private class HistoricalDeliveryPlannerService : FakePlannerService
    {
        public override Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            var parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["city"] = "北京"
            };

            if (userQuery.Contains("过去1个月", StringComparison.Ordinal))
            {
                parameters["timeType"] = "historical";
                parameters["startTime"] = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc).ToString("O");
                parameters["endTime"] = new DateTime(2026, 3, 30, 23, 0, 0, DateTimeKind.Utc).ToString("O");
                parameters["requiredParameters"] = new[] { "visibility" };
            }
            else if (userQuery.Contains("过去3个月", StringComparison.Ordinal))
            {
                parameters["timeType"] = "historical";
                parameters["startTime"] = new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc).ToString("O");
                parameters["endTime"] = new DateTime(2026, 2, 28, 23, 0, 0, DateTimeKind.Utc).ToString("O");
                parameters["requiredParameters"] = new[] { "temperature" };
            }
            else if (userQuery.Contains("过去6个月", StringComparison.Ordinal))
            {
                parameters["timeType"] = "historical";
                parameters["startTime"] = new DateTime(2025, 9, 1, 0, 0, 0, DateTimeKind.Utc).ToString("O");
                parameters["endTime"] = new DateTime(2026, 2, 28, 23, 0, 0, DateTimeKind.Utc).ToString("O");
                parameters["requiredParameters"] = new[] { "temperature" };
            }
            else if (userQuery.Contains("过去1年", StringComparison.Ordinal))
            {
                parameters["timeType"] = "historical";
                parameters["startTime"] = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc).ToString("O");
                parameters["endTime"] = new DateTime(2025, 1, 31, 23, 0, 0, DateTimeKind.Utc).ToString("O");
                parameters["requiredParameters"] = new[] { "precipitation" };
            }
            else
            {
                parameters["timeType"] = "forecast";
                parameters["requiredParameters"] = new[] { "temperature" };
            }

            return Task.FromResult(new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = userQuery,
                Reasoning = "historical delivery test plan",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = "历史天气查询",
                        PluginName = "WeatherPlugin",
                        Parameters = parameters
                    }
                ]
            });
        }

        protected override StepResult CreateStepResult(ExecutionStep step)
        {
            if (!string.Equals(step.PluginName, "WeatherPlugin", StringComparison.OrdinalIgnoreCase))
            {
                return base.CreateStepResult(step);
            }

            var taskRequest = WeatherTaskRequestFactory.FromParameters(step.Parameters, userQuery: "历史查询");
            var start = taskRequest.TimeRange.StartTime ?? DateTime.UtcNow.AddDays(-7);
            var end = taskRequest.TimeRange.EndTime ?? DateTime.UtcNow;
            var requestedElement = taskRequest.Elements.FirstOrDefault() ?? "temperature";
            var totalHours = (int)Math.Max(1, Math.Floor((end - start).TotalHours) + 1);

            var hourly = Enumerable.Range(0, totalHours)
                .Select(index => CreateHistoricalHour(start.AddHours(index), requestedElement))
                .ToList();

            return new StepResult
            {
                StepId = Guid.NewGuid().ToString(),
                Description = step.Description,
                IsSuccess = true,
                RawDataRef = "weather://step/historical",
                Data = new WeatherQueryResult
                {
                    Success = true,
                    City = "北京",
                    LocationName = "北京",
                    SourceName = "Open-Meteo",
                    TimeType = WeatherTimeType.Historical,
                    StartTime = start,
                    EndTime = end,
                    TimeZone = "Asia/Shanghai",
                    RequestedTask = taskRequest,
                    RequestedInterval = "hourly",
                    RequestedPointCount = totalHours,
                    ReturnedPointCount = totalHours,
                    RequestedElements = taskRequest.Elements.ToArray(),
                    ReturnedElements = taskRequest.Elements.ToArray(),
                    HourlyData = hourly,
                    Summary = $"北京历史{requestedElement}结果"
                },
                Summary = new SummaryResult { Content = $"北京历史{requestedElement}结果" }
            };
        }

        private static HourlyWeatherData CreateHistoricalHour(DateTime time, string element)
        {
            var hour = new HourlyWeatherData { Time = time };

            switch (element)
            {
                case "visibility":
                    hour.Visibility = 6 + (time.Day % 5) + (time.Hour % 3) * 0.2;
                    break;
                case "precipitation":
                    hour.Precipitation = time.Hour % 6 == 0 ? 1.2 : 0;
                    break;
                default:
                    hour.Temperature = 10 + (time.Day % 7) + (time.Hour % 4) * 0.5;
                    break;
            }

            return hour;
        }
    }

    private sealed class HistoricalProcessingFollowUpPlannerService : HistoricalDeliveryPlannerService
    {
        public int PlanCalls { get; private set; }

        public override Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            PlanCalls++;
            if (userQuery.Contains("按日平均", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("aggregate-daily follow-up should reuse the latest weather context instead of calling PlanAsync");
            }

            if (userQuery.Contains("2026年3月1日-2026年3月31日", StringComparison.Ordinal)
                && userQuery.Contains("气温", StringComparison.Ordinal))
            {
                return Task.FromResult(new PlanningResult
                {
                    IsSuccess = true,
                    OriginalQuery = userQuery,
                    Reasoning = "historical processing follow-up test plan",
                    Steps =
                    [
                        new ExecutionStep
                        {
                            Order = 1,
                            Description = "历史天气查询",
                            PluginName = "WeatherPlugin",
                            Parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["city"] = "北京",
                                ["timeType"] = "historical",
                                ["startTime"] = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc).ToString("O"),
                                ["endTime"] = new DateTime(2026, 3, 31, 23, 0, 0, DateTimeKind.Utc).ToString("O"),
                                ["requiredParameters"] = new[] { "temperature" }
                            }
                        }
                    ]
                });
            }

            return base.PlanAsync(userQuery, history);
        }
    }

    private sealed class CapturingPlannerService : FakePlannerService
    {
        public string? LastPlannedQuery { get; private set; }

        public override Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            LastPlannedQuery = userQuery;
            return base.PlanAsync(userQuery, history);
        }
    }

    private sealed class WeatherFollowUpPlannerService : IPlannerService
    {
        public int PlanCalls { get; private set; }

        public Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            PlanCalls++;
            if (userQuery.Contains("湿度", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("humidity follow-up should reuse the latest weather context instead of calling PlanAsync");
            }

            return Task.FromResult(new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = userQuery,
                Reasoning = "weather follow-up test plan",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = "查询石家庄明天天气",
                        PluginName = "WeatherPlugin",
                        Parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["city"] = "石家庄",
                            ["locationName"] = "石家庄",
                            ["timeType"] = "forecast",
                            ["days"] = 1,
                            ["requiredParameters"] = new[] { "temperature" }
                        }
                    }
                ]
            });
        }

        public Task<ExecutionResult> ExecuteAsync(PlanningResult plan, ExecutionContextModel context)
        {
            var executionResult = new ExecutionResult
            {
                ExecutionId = context.ExecutionId,
                IsSuccess = true,
                StartedAt = DateTime.UtcNow.AddSeconds(-1),
                CompletedAt = DateTime.UtcNow
            };

            foreach (var step in plan.Steps.OrderBy(static step => step.Order))
            {
                var taskRequest = WeatherTaskRequestFactory.FromParameters(step.Parameters, userQuery: plan.OriginalQuery);
                var result = new WeatherQueryResult
                {
                    Success = true,
                    City = taskRequest.Target.City ?? "Unknown",
                    LocationName = taskRequest.Target.LocationName ?? taskRequest.Target.City ?? "Unknown",
                    Latitude = taskRequest.Target.Latitude ?? 38.04,
                    Longitude = taskRequest.Target.Longitude ?? 114.51,
                    TimeType = taskRequest.QueryMode switch
                    {
                        "forecast" => WeatherTimeType.Forecast,
                        "historical" => WeatherTimeType.Historical,
                        _ => WeatherTimeType.RealTime
                    },
                    StartTime = taskRequest.TimeRange.StartTime ?? DateTime.UtcNow,
                    EndTime = taskRequest.TimeRange.EndTime ?? DateTime.UtcNow,
                    TimeZone = taskRequest.TimeRange.TimeZone,
                    RequestedTask = taskRequest,
                    RequestedElements = taskRequest.Elements.ToArray(),
                    ReturnedElements = taskRequest.Elements.ToArray(),
                    SourceName = "WeatherAPI",
                    Summary = $"{taskRequest.Target.City} 天气结果"
                };

                var stepResult = new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = step.Description,
                    IsSuccess = true,
                    RawDataRef = $"weather://step/{Guid.NewGuid()}",
                    Data = result,
                    Summary = new SummaryResult { Content = $"{taskRequest.Target.City} 天气结果" }
                };

                executionResult.StepResults.Add(stepResult);
            }

            context.StepResults.AddRange(executionResult.StepResults);
            return Task.FromResult(executionResult);
        }
    }

    private sealed class EditableWeatherTurnPlannerService : IPlannerService
    {
        public Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            if (userQuery.Contains("湿度", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("edited humidity follow-up should reuse the restored weather context instead of calling PlanAsync");
            }

            var city = userQuery.Contains("上海", StringComparison.Ordinal) ? "上海" : "石家庄";
            return Task.FromResult(new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = userQuery,
                Reasoning = "editable weather rewrite test plan",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = $"查询{city}明天天气",
                        PluginName = "WeatherPlugin",
                        Parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["city"] = city,
                            ["locationName"] = city,
                            ["timeType"] = "forecast",
                            ["days"] = 1,
                            ["requiredParameters"] = new[] { "temperature" }
                        }
                    }
                ]
            });
        }

        public Task<ExecutionResult> ExecuteAsync(PlanningResult plan, ExecutionContextModel context)
        {
            var executionResult = new ExecutionResult
            {
                ExecutionId = context.ExecutionId,
                IsSuccess = true,
                StartedAt = DateTime.UtcNow.AddSeconds(-1),
                CompletedAt = DateTime.UtcNow
            };

            foreach (var step in plan.Steps.OrderBy(static step => step.Order))
            {
                var taskRequest = WeatherTaskRequestFactory.FromParameters(step.Parameters, userQuery: plan.OriginalQuery);
                var result = new WeatherQueryResult
                {
                    Success = true,
                    City = taskRequest.Target.City ?? "Unknown",
                    LocationName = taskRequest.Target.LocationName ?? taskRequest.Target.City ?? "Unknown",
                    Latitude = taskRequest.Target.Latitude ?? 38.04,
                    Longitude = taskRequest.Target.Longitude ?? 114.51,
                    TimeType = WeatherTimeType.Forecast,
                    RequestedInterval = taskRequest.Granularity,
                    RequestedElements = taskRequest.Elements.ToList(),
                    RequestedTask = taskRequest,
                    StartTime = new DateTime(2026, 4, 23, 0, 0, 0, DateTimeKind.Utc),
                    EndTime = new DateTime(2026, 4, 24, 0, 0, 0, DateTimeKind.Utc),
                    TimeZone = taskRequest.TimeRange.TimeZone,
                    HourlyData =
                    [
                        new HourlyWeatherData
                        {
                            Time = new DateTime(2026, 4, 23, 8, 0, 0, DateTimeKind.Utc),
                            Temperature = 20,
                            Humidity = 60
                        }
                    ]
                };
                result.UpdateCoverageMetadata();

                executionResult.StepResults.Add(new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = step.Description,
                    IsSuccess = true,
                    RawDataRef = $"weather://step/{result.City}",
                    Data = result,
                    Summary = new SummaryResult { Content = $"{result.City}天气" }
                });
            }

            context.StepResults.AddRange(executionResult.StepResults);
            return Task.FromResult(executionResult);
        }
    }

    private sealed class RegionalFollowUpPlannerService : IPlannerService
    {
        public int PlanCalls { get; private set; }

        public Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            PlanCalls++;
            if (userQuery.Contains("排行", StringComparison.Ordinal)
                || userQuery.Contains("排名", StringComparison.Ordinal)
                || userQuery.Contains("ranking", StringComparison.OrdinalIgnoreCase)
                || userQuery.Contains("rank", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("regional ranking follow-up should reuse the latest regional context instead of calling PlanAsync");
            }

            return Task.FromResult(new PlanningResult
            {
                IsSuccess = true,
                OriginalQuery = userQuery,
                Reasoning = "regional follow-up test plan",
                Steps =
                [
                    new ExecutionStep
                    {
                        Order = 1,
                        Description = "查询北京市区域概况",
                        PluginName = "RegionalWeatherPlugin",
                        Parameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["regionType"] = "administrative",
                            ["regionName"] = "北京市",
                            ["adminCode"] = "beijing",
                            ["timeType"] = "forecast",
                            ["days"] = 1,
                            ["requiredParameters"] = new[] { "temperature" },
                            ["deliveryMode"] = "regional_summary",
                            ["regionalProcessingMode"] = "regional_summary"
                        }
                    }
                ]
            });
        }

        public Task<ExecutionResult> ExecuteAsync(PlanningResult plan, ExecutionContextModel context)
        {
            var executionResult = new ExecutionResult
            {
                ExecutionId = context.ExecutionId,
                IsSuccess = true,
                StartedAt = DateTime.UtcNow.AddSeconds(-1),
                CompletedAt = DateTime.UtcNow
            };

            foreach (var step in plan.Steps.OrderBy(static step => step.Order))
            {
                if (string.Equals(step.PluginName, "ExportPlugin", StringComparison.OrdinalIgnoreCase))
                {
                    var exportTarget = step.Parameters.TryGetValue("exportTarget", out var target) ? target?.ToString() : null;
                    var exportStepResult = new StepResult
                    {
                        StepId = Guid.NewGuid().ToString(),
                        Description = step.Description,
                        IsSuccess = true,
                        RawDataRef = $"export://step/{Guid.NewGuid()}",
                        Data = new
                        {
                            format = "csv",
                            exportTarget,
                            filePath = $"exports\\regional-{exportTarget}.csv",
                            recordCount = 3
                        },
                        Summary = new SummaryResult { Content = $"区域导出 {exportTarget}" },
                        Artifacts =
                        [
                            new ChatArtifact
                            {
                                Type = "data_csv",
                                FilePath = $"exports\\regional-{exportTarget}.csv",
                                Label = $"regional-{exportTarget}.csv",
                                MediaType = "text/csv",
                                Role = "primary",
                                Preview = "region_name,element,value"
                            }
                        ]
                    };

                    executionResult.StepResults.Add(exportStepResult);
                    continue;
                }

                var taskRequest = RegionalWeatherTaskRequestFactory.FromParameters(step.Parameters, userQuery: plan.OriginalQuery);
                taskRequest.Region.AdminCode ??= "beijing";
                taskRequest.Region.Members =
                [
                    new RegionMember { Name = "Dongcheng", Code = "dongcheng", MemberType = "administrative" },
                    new RegionMember { Name = "Xicheng", Code = "xicheng", MemberType = "administrative" },
                    new RegionMember { Name = "Chaoyang", Code = "chaoyang", MemberType = "administrative" },
                    new RegionMember { Name = "Haidian", Code = "haidian", MemberType = "administrative" }
                ];
                var result = new RegionalWeatherQueryResult
                {
                    Success = true,
                    SourceName = "GRIB2",
                    Region = taskRequest.Region,
                    TimeType = taskRequest.QueryMode switch
                    {
                        "historical" => WeatherTimeType.Historical,
                        _ => WeatherTimeType.Forecast
                    },
                    StartTime = taskRequest.TimeRange.StartTime ?? DateTime.UtcNow,
                    EndTime = taskRequest.TimeRange.EndTime ?? DateTime.UtcNow.AddHours(24),
                    TimeZone = taskRequest.TimeRange.TimeZone,
                    RequestedInterval = taskRequest.Granularity,
                    RequestedTask = taskRequest,
                    RequestedElements = taskRequest.Elements.ToArray(),
                    ReturnedElements = taskRequest.Elements.ToArray(),
                    Summary = $"{taskRequest.Region.Name ?? taskRequest.Region.RegionType} 区域结果",
                    Aggregations =
                    [
                        new RegionalAggregationValue
                        {
                            Element = taskRequest.Elements.FirstOrDefault() ?? "temperature",
                            Statistic = "mean",
                            Value = 22.5,
                            Unit = "C"
                        }
                    ],
                    SubregionRankings = taskRequest.Processing.Mode == "regional_ranking"
                        ? Enumerable.Range(1, taskRequest.Processing.RankingTopN ?? 5)
                            .Select(index => new RegionalSubregionRankingItem
                            {
                                Name = $"行政区{index}",
                                Element = taskRequest.Elements.FirstOrDefault() ?? "temperature",
                                Statistic = "mean",
                                Value = 20 + index,
                                Rank = index
                            })
                            .ToList()
                        : []
                };

                var stepResult = new StepResult
                {
                    StepId = Guid.NewGuid().ToString(),
                    Description = step.Description,
                    IsSuccess = true,
                    RawDataRef = $"regional://step/{Guid.NewGuid()}",
                    Data = result,
                    Summary = new SummaryResult { Content = result.Summary ?? "区域结果" }
                };

                executionResult.StepResults.Add(stepResult);
            }

            context.StepResults.AddRange(executionResult.StepResults);
            return Task.FromResult(executionResult);
        }
    }

    private static ChatService CreateRegionalFollowUpChatService(
        InMemorySessionStore sessionStore,
        RegionalFollowUpPlannerService planner)
    {
        return new ChatService(
            new IntentGateService(),
            new QueryCompletenessChecker(),
            planner,
            new FakeSchedulerService(),
            new ResultDeliveryService(),
            new FakeSkillLoader(),
            sessionStore,
            new FakeExecutionLogger(),
            NullLogger<ChatService>.Instance);
    }

    private static Task<ChatResponse> StartRegionalConversationAsync(ChatService service)
    {
        return service.ProcessMessageAsync(new ChatRequest
        {
            Message = "查询北京市区域概况"
        });
    }

    private static async Task<RegionalFollowUpOutcome> CaptureRegionalFollowUpAsync(
        InMemorySessionStore sessionStore,
        ChatResponse response)
    {
        var session = await sessionStore.GetSessionAsync(response.SessionId!);
        var regionalResult = Assert.IsType<RegionalWeatherQueryResult>(Assert.Single(response.Context!.StepResults).Data);
        return new RegionalFollowUpOutcome(response, session, regionalResult);
    }

    private static void AssertFocusedRegionalFollowUp(
        RegionalFollowUpOutcome outcome,
        string expectedDeliveryMode,
        string expectedMemberName,
        string expectedMemberCode)
    {
        Assert.Equal(expectedDeliveryMode, outcome.RegionalResult.RequestedTask!.DeliveryMode);
        Assert.Equal(expectedMemberName, outcome.RegionalResult.RequestedTask.Processing.FocusedMemberName);
        Assert.Equal(expectedMemberCode, outcome.RegionalResult.RequestedTask.Processing.FocusedMemberCode);
        Assert.Equal(expectedMemberName, outcome.RegionalResult.RequestedTask.Region.Metadata["focusedMemberName"]);
        Assert.Equal(expectedMemberCode, outcome.RegionalResult.RequestedTask.Region.Metadata["focusedMemberCode"]);
        Assert.NotNull(outcome.Session);
        Assert.Equal(expectedDeliveryMode, outcome.Session!.WorkMemory.LatestRegionalWeatherContext!.DeliveryMode);
        Assert.Equal(expectedMemberName, outcome.Session.WorkMemory.LatestRegionalWeatherContext.FocusedMemberName);
        Assert.Equal(expectedMemberCode, outcome.Session.WorkMemory.LatestRegionalWeatherContext.FocusedMemberCode);
    }

    private static void AssertClearedRegionalFollowUp(
        RegionalFollowUpOutcome outcome,
        string expectedDeliveryMode)
    {
        Assert.Equal(expectedDeliveryMode, outcome.RegionalResult.RequestedTask!.DeliveryMode);
        Assert.Null(outcome.RegionalResult.RequestedTask.Processing.FocusedMemberName);
        Assert.Null(outcome.RegionalResult.RequestedTask.Processing.FocusedMemberCode);
        Assert.False(outcome.RegionalResult.RequestedTask.Region.Metadata.ContainsKey("focusedMemberName"));
        Assert.False(outcome.RegionalResult.RequestedTask.Region.Metadata.ContainsKey("focusedMemberCode"));
        Assert.NotNull(outcome.Session);
        Assert.Equal(expectedDeliveryMode, outcome.Session!.WorkMemory.LatestRegionalWeatherContext!.DeliveryMode);
        Assert.Null(outcome.Session.WorkMemory.LatestRegionalWeatherContext.FocusedMemberName);
        Assert.Null(outcome.Session.WorkMemory.LatestRegionalWeatherContext.FocusedMemberCode);
    }

    private sealed record RegionalFollowUpOutcome(
        ChatResponse Response,
        ChatSession? Session,
        RegionalWeatherQueryResult RegionalResult);

    private sealed class ThrowingPlannerService : FakePlannerService
    {
        public override Task<PlanningResult> PlanAsync(string userQuery, ChatHistory history)
        {
            throw new InvalidOperationException("planner exploded");
        }
    }

    private static ISystemCapabilityService CreateSystemCapabilityService()
    {
        var registry = new TestPluginRegistry();
        registry.RegisterPlugin(new WeatherPlugin(new StubWeatherQueryService(), new WeatherSeriesProcessingService(), NullLogger<WeatherPlugin>.Instance));
        registry.RegisterPlugin(new AnalysisPlugin(NullLogger<AnalysisPlugin>.Instance));
        registry.RegisterPlugin(new ComparePlugin(NullLogger<ComparePlugin>.Instance));
        registry.RegisterPlugin(new ChartPlugin(NullLogger<ChartPlugin>.Instance));
        registry.RegisterPlugin(new ExportPlugin(NullLogger<ExportPlugin>.Instance));
        registry.RegisterPlugin(new ReportPlugin(NullLogger<ReportPlugin>.Instance));
        registry.RegisterPlugin(new AlertPlugin(NullLogger<AlertPlugin>.Instance));

        var dataSources = new WeatherDataSourcesConfiguration
        {
            Sources =
            [
                new WeatherDataSourceConfig
                {
                    Name = "WeatherAPI",
                    Enabled = true,
                    SupportedTimeTypes = ["Forecast", "RealTime"],
                    SupportedElements = ["temperature", "humidity", "wind_speed", "precipitation", "air_quality", "pollen"],
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["temperature", "humidity", "wind_speed", "precipitation", "air_quality", "pollen", "pressure", "visibility"],
                        ["RealTime"] = ["temperature", "humidity", "wind_speed", "precipitation", "air_quality", "pollen", "pressure"]
                    },
                    SupportedDataTypes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["Grid"],
                        ["RealTime"] = ["Grid"]
                    }
                },
                new WeatherDataSourceConfig
                {
                    Name = "Open-Meteo",
                    Enabled = true,
                    SupportedTimeTypes = ["Forecast", "Historical", "RealTime"],
                    SupportedElements = ["temperature", "humidity", "wind_speed", "precipitation"],
                    SupportedElementsByTimeType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["temperature", "humidity", "wind_speed", "precipitation", "cloud_cover", "visibility", "uv_index"],
                        ["Historical"] = ["temperature", "humidity", "wind_speed", "precipitation", "cloud_cover", "visibility", "uv_index"],
                        ["RealTime"] = ["temperature", "humidity", "wind_speed", "precipitation"]
                    },
                    SupportedDataTypes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["Grid"],
                        ["Historical"] = ["Grid"],
                        ["RealTime"] = ["Grid"]
                    }
                },
                new WeatherDataSourceConfig
                {
                    Name = "GRIB2",
                    Enabled = false,
                    SupportedTimeTypes = ["Forecast", "Historical"],
                    SupportedDataTypes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Forecast"] = ["Grid"],
                        ["Historical"] = ["Grid"]
                    }
                }
            ]
        };

        return new SystemCapabilityService(registry, dataSources, NullLogger<SystemCapabilityService>.Instance);
    }

    private static T? GetAnonymousProperty<T>(object? value, string propertyName)
    {
        if (value == null)
        {
            return default;
        }

        var property = value.GetType().GetProperty(propertyName);
        return property == null ? default : (T?)property.GetValue(value);
    }

    private sealed class FakeSkillLoader : ISkillLoader
    {
        public event EventHandler<SkillChangedEventArgs>? SkillsChanged;

        public Task<IEnumerable<Skill>> LoadAllSkillsAsync() => Task.FromResult<IEnumerable<Skill>>([]);

        public Task<Skill?> GetSkillByNameAsync(string name) => Task.FromResult<Skill?>(null);

        public Task<IEnumerable<Skill>> GetRelevantSkillsAsync(string query) => Task.FromResult<IEnumerable<Skill>>([]);
    }

    private sealed class FakeExecutionLogger : IExecutionLogger
    {
        public void LogStepStart(string executionId, string stepId, string description) { }
        public void LogStepResult(string executionId, string stepId, StepResult result) { }
        public void LogDataTransfer(string executionId, string fromStep, string toStep, string dataRef) { }
        public void LogPlanning(string executionId, string query, PlanningResult result) { }
    }

    private sealed class TestPluginRegistry : IPluginRegistry
    {
        private readonly Dictionary<string, IPlugin> _plugins = new(StringComparer.OrdinalIgnoreCase);

        public IPlugin? GetPlugin(string name) => _plugins.TryGetValue(name, out var plugin) ? plugin : null;

        public IEnumerable<IPlugin> GetAllPlugins() => _plugins.Values;

        public void RegisterPlugin(IPlugin plugin) => _plugins[plugin.Name] = plugin;
    }

    private sealed class StubWeatherQueryService : IWeatherQueryService
    {
        public WeatherTaskRequest BuildTaskRequest(
            IDictionary<string, object> parameters,
            IDictionary<string, object>? standardParameters = null,
            string? userQuery = null)
        {
            throw new NotSupportedException();
        }

        public Task<WeatherQueryResult> QueryAsync(
            IDictionary<string, object> parameters,
            IDictionary<string, object>? standardParameters = null,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<WeatherQueryResult> QueryAsync(WeatherTaskRequest taskRequest, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class StubCapabilityIntentClassifier : ICapabilityIntentClassifier
    {
        private readonly Func<string, CapabilityIntentClassificationResult> _classify;

        public StubCapabilityIntentClassifier(Func<string, CapabilityIntentClassificationResult> classify)
        {
            _classify = classify;
        }

        public Task<CapabilityIntentClassificationResult> ClassifyAsync(
            string currentUserMessage,
            ChatSession? session,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_classify(currentUserMessage));
        }
    }

    private sealed class ThrowingCapabilityIntentClassifier : ICapabilityIntentClassifier
    {
        public Task<CapabilityIntentClassificationResult> ClassifyAsync(
            string currentUserMessage,
            ChatSession? session,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("obvious capability question should bypass classifier");
        }
    }
}


