using System.Net;
using System.Security.Authentication;
using System.Text;
using OpenTelemetry.Resources;
using Serilog;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;
using WeatherPlanner.DataSources;
using WeatherPlanner.DataSources.Grib2;
using WeatherPlanner.DataSources.RegionGeometry;
using WeatherPlanner.Infrastructure.Services;

var builder = WebApplication.CreateBuilder(args);

var repoAppSettingsPath = Path.Combine(builder.Environment.ContentRootPath, "src", "WeatherPlanner.Api", "appsettings.json");
if (File.Exists(repoAppSettingsPath))
{
    builder.Configuration.AddJsonFile(repoAppSettingsPath, optional: false, reloadOnChange: true);
}

var logDir = @"H:\WeatherPlanner\logs";
Directory.CreateDirectory(logDir);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console()
    .WriteTo.File(
        path: Path.Combine(logDir, "app-.log"),
        rollingInterval: RollingInterval.Hour,
        retainedFileCountLimit: 24,
        encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
        outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(
        path: Path.Combine(logDir, "execution-.log"),
        rollingInterval: RollingInterval.Day,
        encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
        outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .Enrich.FromLogContext()
    .CreateLogger();

builder.Host.UseSerilog();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var appSettings = new AppSettings();
builder.Configuration.GetSection("App").Bind(appSettings);
builder.Services.AddSingleton(appSettings);

var llmSettings = new LlmSettings();
builder.Configuration.GetSection("Llm").Bind(llmSettings);
llmSettings.ResolvePlaceholders();
builder.Services.AddSingleton(llmSettings);

var weatherDataSourcesConfig = new WeatherDataSourcesConfiguration();
builder.Configuration.GetSection("WeatherDataSources").Bind(weatherDataSourcesConfig);
builder.Services.AddSingleton(weatherDataSourcesConfig);

var weatherDataSourcePriorities = new WeatherDataSourcePrioritiesConfiguration();
builder.Configuration.GetSection("WeatherDataSourcePriorities").Bind(weatherDataSourcePriorities);
builder.Services.AddSingleton(weatherDataSourcePriorities);

var regionGeometryOptions = new RegionGeometryCatalogOptions();
builder.Configuration.GetSection("RegionGeometry").Bind(regionGeometryOptions);
builder.Services.AddSingleton(regionGeometryOptions);

var llmLoggingOptions = new LlmLoggingOptions
{
    JsonLogPath = Path.Combine(logDir, "llm-.jsonl")
};
builder.Configuration.GetSection("Llm:Logging").Bind(llmLoggingOptions);
builder.Services.AddSingleton(llmLoggingOptions);

if (llmLoggingOptions.Enabled)
{
    builder.Services.AddSingleton<ILlmObservationService, LlmObservationService>();
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(resource => resource.AddService("WeatherPlanner.Api"))
        .WithTracing(tracing =>
        {
            tracing.AddSource(LlmObservationService.ActivitySourceName);
        })
        .WithMetrics(metrics =>
        {
            metrics.AddMeter(LlmObservationService.MeterName);
        });
}

builder.Services.AddSingleton<IExecutionLogger, ExecutionLogger>();
builder.Services.AddSingleton<IRetryPolicy, RetryPolicy>();
builder.Services.AddSingleton<IKernelService, KernelService>();
builder.Services.AddSingleton<CityCoordinatesService>();

static HttpClientHandler CreateWeatherApiHandler()
{
    return new HttpClientHandler
    {
        ClientCertificateOptions = ClientCertificateOption.Manual,
        SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    };
}

builder.Services.AddHttpClient("WeatherAPI", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestVersion = HttpVersion.Version11;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
})
.ConfigurePrimaryHttpMessageHandler(CreateWeatherApiHandler);
builder.Services.AddHttpClient("OpenMeteo", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestVersion = HttpVersion.Version11;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
})
.ConfigurePrimaryHttpMessageHandler(CreateWeatherApiHandler);

foreach (var sourceConfig in weatherDataSourcesConfig.Sources.Where(source => source.Enabled))
{
    switch (sourceConfig.Name)
    {
        case "WeatherAPI":
            builder.Services.AddSingleton<IWeatherDataSource>(sp =>
                new WeatherApiDataSource(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient("WeatherAPI"),
                    sp.GetRequiredService<ILogger<WeatherApiDataSource>>(),
                    sourceConfig));
            break;
        case "Open-Meteo":
            builder.Services.AddSingleton<IWeatherDataSource>(sp =>
                new OpenMeteoDataSource(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient("OpenMeteo"),
                    sp.GetRequiredService<ILogger<OpenMeteoDataSource>>(),
                    sourceConfig));
            break;
        case "GRIB2":
            builder.Services.AddSingleton<IGridForecastDataSource>(sp =>
                new ECMWFGrib2DataSource(
                    sourceConfig,
                    sp.GetRequiredService<IGrib2InventoryReader>(),
                    sp.GetRequiredService<IGrib2ValueExtractor>(),
                    sp.GetRequiredService<IGrib2VariableMapper>()));
            break;
    }
}

builder.Services.AddSingleton<WeatherDataSourceRouter>();
builder.Services.AddSingleton<IWeatherQueryService, WeatherQueryService>();
builder.Services.AddSingleton<IWeatherUnitConversionService, WeatherUnitConversionService>();
builder.Services.AddSingleton<GridForecastRouter>();
builder.Services.AddSingleton<IRegionalProcessingService, RegionalProcessingService>();
builder.Services.AddSingleton<IRegionalWeatherQueryService, RegionalWeatherQueryService>();
builder.Services.AddSingleton<IGrib2InventoryReader, FileSystemGrib2InventoryReader>();
builder.Services.AddSingleton<IGrib2VariableMapper, EcmwfGrib2VariableMapper>();
builder.Services.AddSingleton<IRegionGeometrySource, ExplicitRegionGeometrySource>();
builder.Services.AddSingleton<IRegionGeometrySource, GeoJsonRegionGeometrySource>();
builder.Services.AddSingleton<IRegionGeometrySource, AdministrativeRegionGeometrySource>();
builder.Services.AddSingleton<IRegionGeometrySource, CatalogRegionGeometrySource>();
builder.Services.AddSingleton<RegionGeometryResolver>();
builder.Services.AddSingleton<Grib2RegionWindowResolver>();
builder.Services.AddSingleton<IGrib2ValueExtractor>(sp =>
{
    var grib2Config = weatherDataSourcesConfig.Sources.FirstOrDefault(source =>
        source.Name.Equals("GRIB2", StringComparison.OrdinalIgnoreCase));

    return grib2Config is null
        ? new NullGrib2ValueExtractor()
        : new PythonCfgribValueExtractor(
            grib2Config,
            sp.GetRequiredService<Grib2RegionWindowResolver>(),
            sp.GetRequiredService<ILogger<PythonCfgribValueExtractor>>());
});

var skillsDir = builder.Configuration["Skills:Directory"];
if (string.IsNullOrWhiteSpace(skillsDir))
{
    skillsDir = @"H:\WeatherPlanner\skills";
}
else if (!Path.IsPathRooted(skillsDir))
{
    skillsDir = Path.GetFullPath(Path.Combine(@"H:\WeatherPlanner", skillsDir));
}

builder.Services.AddSingleton<ISkillLoader>(sp =>
    new SkillLoader(
        sp.GetRequiredService<ILogger<SkillLoader>>(),
        skillsDir));
var sessionsDir = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "sessions");
builder.Services.AddSingleton<ISessionStore>(sp =>
    new JsonFileSessionStore(
        sessionsDir,
        sp.GetRequiredService<ILogger<JsonFileSessionStore>>()));
var schedulerStoreDir = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "scheduler");
builder.Services.AddSingleton<ITaskStore>(sp =>
    new JsonFileTaskStore(
        schedulerStoreDir,
        sp.GetRequiredService<ILogger<JsonFileTaskStore>>()));
builder.Services.AddSingleton<IIntentGateService, IntentGateService>();
builder.Services.AddSingleton<IQueryCompletenessChecker, QueryCompletenessChecker>();
builder.Services.AddSingleton<ICapabilityIntentClassifier, LlmCapabilityIntentClassifier>();
builder.Services.AddSingleton<IWeatherCapabilityProvider, WeatherCapabilityProvider>();
builder.Services.AddSingleton<IWeatherSeriesProcessingService, WeatherSeriesProcessingService>();
builder.Services.AddSingleton<ISystemCapabilityService, SystemCapabilityService>();
builder.Services.AddSingleton<IResultDeliveryService, ResultDeliveryService>();
builder.Services.AddSingleton<IPlannerService, PlannerService>();
builder.Services.AddSingleton<IChatService, ChatService>();
builder.Services.AddSingleton<ISchedulerService, SchedulerService>();
builder.Services.AddSingleton<IScheduledWorkflowRunner, ScheduledWorkflowRunner>();
builder.Services.AddSingleton<ISkillGenerator, SkillGenerator>();
builder.Services.AddSingleton<IWorkflowTemplateService, WorkflowTemplateService>();

builder.Services.AddSingleton<WeatherPlanner.Plugins.WeatherPlugin>();
builder.Services.AddSingleton<WeatherPlanner.Plugins.RegionalWeatherPlugin>();
builder.Services.AddSingleton<WeatherPlanner.Plugins.AlertPlugin>();
builder.Services.AddSingleton<WeatherPlanner.Plugins.ExportPlugin>();
builder.Services.AddSingleton<WeatherPlanner.Plugins.ComparePlugin>();
builder.Services.AddSingleton<WeatherPlanner.Plugins.AnalysisPlugin>();
builder.Services.AddSingleton<WeatherPlanner.Plugins.ChartPlugin>();
builder.Services.AddSingleton<WeatherPlanner.Plugins.ReportPlugin>();

builder.Services.AddSingleton<IPluginRegistry>(sp =>
{
    var registry = new PluginRegistry(sp.GetRequiredService<ILogger<PluginRegistry>>());
    registry.RegisterPlugin(sp.GetRequiredService<WeatherPlanner.Plugins.WeatherPlugin>());
    registry.RegisterPlugin(sp.GetRequiredService<WeatherPlanner.Plugins.RegionalWeatherPlugin>());
    registry.RegisterPlugin(sp.GetRequiredService<WeatherPlanner.Plugins.AlertPlugin>());
    registry.RegisterPlugin(sp.GetRequiredService<WeatherPlanner.Plugins.ExportPlugin>());
    registry.RegisterPlugin(sp.GetRequiredService<WeatherPlanner.Plugins.ComparePlugin>());
    registry.RegisterPlugin(sp.GetRequiredService<WeatherPlanner.Plugins.AnalysisPlugin>());
    registry.RegisterPlugin(sp.GetRequiredService<WeatherPlanner.Plugins.ChartPlugin>());
    registry.RegisterPlugin(sp.GetRequiredService<WeatherPlanner.Plugins.ReportPlugin>());
    return registry;
});

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
            .AllowAnyMethod()
            .AllowAnyHeader();
    });
});

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseCors();

app.Use(async (context, next) =>
{
    if (HttpMethods.IsPost(context.Request.Method)
        && context.Request.Path.Equals("/api/chat", StringComparison.OrdinalIgnoreCase))
    {
        context.Request.EnableBuffering();

        using var reader = new StreamReader(
            context.Request.Body,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true,
            leaveOpen: true);

        var rawBody = await reader.ReadToEndAsync();
        context.Request.Body.Position = 0;

        var rawBytes = Encoding.UTF8.GetBytes(rawBody);
        var bytePreview = BitConverter.ToString(rawBytes.Take(48).ToArray());
        Log.Information(
            "Chat raw request body preview (utf8): {RawBody}; bytes={BytePreview}; length={Length}",
            rawBody,
            bytePreview,
            rawBytes.Length);
    }

    await next();
});

app.UseAuthorization();
app.MapControllers();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }));

const string urls = "http://0.0.0.0:5003";
Log.Information("WeatherPlanner API starting on {Urls}", urls);

app.Run(urls);

public partial class Program;
