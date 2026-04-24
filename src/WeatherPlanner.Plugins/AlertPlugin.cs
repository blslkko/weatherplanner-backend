using Microsoft.Extensions.Logging;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Plugins;

public class AlertPlugin : BasePlugin
{
    private static readonly Dictionary<string, AlertRecord> _alerts = new();
    private static int _alertIdCounter = 1;

    public AlertPlugin(ILogger<AlertPlugin>? logger = null) : base(logger) { }

    public override string Name => "AlertPlugin";
    public override string Description => "Alert/reminder management plugin - supports creating, querying, and deleting alerts";
    public override PluginCapabilityDescriptor Capability => new()
    {
        PluginName = Name,
        DisplayName = "提醒与告警",
        Category = PluginCategory.Alert,
        Summary = "管理提醒或告警记录。",
        UserFacingCapabilities =
        [
            "支持创建、查询、更新和删除提醒",
            "支持按触发时间保存提醒内容"
        ]
    };

    public override async Task<PluginResult> ExecuteAsync(PluginContext context)
    {
        try
        {
            var action = context.Parameters.TryGetValue("action", out var a) ? a?.ToString() : "create";
            var alertId = context.Parameters.TryGetValue("alertId", out var id) ? id?.ToString() : null;
            var content = context.Parameters.TryGetValue("content", out var c) ? c?.ToString() : null;
            var triggerTime = context.Parameters.TryGetValue("triggerTime", out var t) ? t?.ToString() : null;

            Logger?.LogInformation("Alert action: {Action}, AlertId: {AlertId}", action, alertId);

            return action?.ToLower() switch
            {
                "create" => CreateAlert(content, triggerTime),
                "get" or "query" => GetAlert(alertId),
                "list" => ListAlerts(),
                "delete" => DeleteAlert(alertId),
                "update" => UpdateAlert(alertId, content, triggerTime),
                _ => Failure($"Unknown action: {action}. Supported actions: create, get, list, delete, update")
            };
        }
        catch (Exception ex)
        {
            Logger?.LogError(ex, "Alert operation failed");
            return Failure($"Alert operation failed: {ex.Message}");
        }
    }

    private PluginResult CreateAlert(string? content, string? triggerTime)
    {
        if (string.IsNullOrEmpty(content))
        {
            return Failure("Alert content is required for create action");
        }

        var id = Interlocked.Increment(ref _alertIdCounter).ToString();
        var alert = new AlertRecord
        {
            Id = id,
            Content = content,
            TriggerTime = DateTime.TryParse(triggerTime, out var dt) ? dt : DateTime.UtcNow.AddHours(1),
            CreatedAt = DateTime.UtcNow,
            IsActive = true
        };

        _alerts[id] = alert;
        Logger?.LogInformation("Created alert {AlertId}: {Content}", id, content);

        return Success(new { alert.Id, alert.Content, alert.TriggerTime, alert.CreatedAt, alert.IsActive },
            $"Alert created successfully with ID: {id}");
    }

    private PluginResult GetAlert(string? alertId)
    {
        if (string.IsNullOrEmpty(alertId))
        {
            return Failure("AlertId is required for get action");
        }

        if (!_alerts.TryGetValue(alertId, out var alert))
        {
            return Failure($"Alert with ID {alertId} not found");
        }

        return Success(new { alert.Id, alert.Content, alert.TriggerTime, alert.CreatedAt, alert.IsActive },
            $"Alert {alertId}: {alert.Content} (trigger: {alert.TriggerTime:yyyy-MM-dd HH:mm})");
    }

    private PluginResult ListAlerts()
    {
        var activeAlerts = _alerts.Values.Where(a => a.IsActive).OrderBy(a => a.TriggerTime).ToList();

        if (!activeAlerts.Any())
        {
            return Success(new { count = 0, alerts = Array.Empty<object>() }, "No active alerts");
        }

        var result = activeAlerts.Select(a => new
        {
            a.Id,
            a.Content,
            a.TriggerTime,
            a.CreatedAt,
            a.IsActive
        }).ToList();

        var summary = string.Join("; ", activeAlerts.Select(a => $"[{a.Id}] {a.Content} ({a.TriggerTime:HH:mm})"));

        return Success(new { count = activeAlerts.Count, alerts = result }, $"Found {activeAlerts.Count} active alerts: {summary}");
    }

    private PluginResult DeleteAlert(string? alertId)
    {
        if (string.IsNullOrEmpty(alertId))
        {
            return Failure("AlertId is required for delete action");
        }

        if (!_alerts.ContainsKey(alertId))
        {
            return Failure($"Alert with ID {alertId} not found");
        }

        _alerts.Remove(alertId);
        Logger?.LogInformation("Deleted alert {AlertId}", alertId);

        return Success(new { alertId }, $"Alert {alertId} deleted successfully");
    }

    private PluginResult UpdateAlert(string? alertId, string? content, string? triggerTime)
    {
        if (string.IsNullOrEmpty(alertId))
        {
            return Failure("AlertId is required for update action");
        }

        if (!_alerts.TryGetValue(alertId, out var alert))
        {
            return Failure($"Alert with ID {alertId} not found");
        }

        if (!string.IsNullOrEmpty(content))
        {
            alert.Content = content;
        }

        if (!string.IsNullOrEmpty(triggerTime) && DateTime.TryParse(triggerTime, out var dt))
        {
            alert.TriggerTime = dt;
        }

        Logger?.LogInformation("Updated alert {AlertId}", alertId);

        return Success(new { alert.Id, alert.Content, alert.TriggerTime, alert.CreatedAt, alert.IsActive },
            $"Alert {alertId} updated successfully");
    }

    private class AlertRecord
    {
        public string Id { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public DateTime TriggerTime { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool IsActive { get; set; }
    }
}
