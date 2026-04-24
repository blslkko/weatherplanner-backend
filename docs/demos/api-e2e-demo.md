# WeatherPlanner API 端到端演示

## 1. 目标
这份文档固定三类真实可复现的 API 演示链路：
1. workflow 模板与调度执行
2. 统计分析类聊天请求
3. 通用追问与澄清响应

## 2. Workflow 演示产物
- 汇总结果：[e2e_run_now_api_demo.json](H:/WeatherPlanner/docs/demos/artifacts/e2e_run_now_api_demo.json)
- 完整执行结果：[e2e_run_now_execution_result.json](H:/WeatherPlanner/docs/demos/artifacts/e2e_run_now_execution_result.json)
- 服务日志：[e2e_demo_api_stdout.log](H:/WeatherPlanner/docs/demos/artifacts/e2e_demo_api_stdout.log)
- 导出文件示例：[weather_export_20260408102356.csv](H:/WeatherPlanner/docs/demos/artifacts/weather_export_20260408102356.csv)

## 3. 统计分析 live 演示产物
- 汇总索引：[chat_stats_advanced_live_demo.json](H:/WeatherPlanner/docs/demos/artifacts/chat_stats_advanced_live_demo.json)
- 请求汇总：[chat_stats_advanced_live_summary.json](H:/WeatherPlanner/docs/demos/artifacts/chat_stats_advanced_live_summary.json)
- 趋势响应：[chat_stats_trend_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_stats_trend_live.json)
- 持续时长响应：[chat_stats_threshold_duration_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_stats_threshold_duration_live.json)
- 相关性响应：[chat_stats_correlation_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_stats_correlation_live.json)
- 持续时长 CSV：[weather_threshold_duration_live.csv](H:/WeatherPlanner/docs/demos/artifacts/weather_threshold_duration_live.csv)
- 统计分析服务日志：
[advanced_stats_api_stdout.log](H:/WeatherPlanner/docs/demos/artifacts/advanced_stats_api_stdout.log)
[advanced_stats_api_stderr.log](H:/WeatherPlanner/docs/demos/artifacts/advanced_stats_api_stderr.log)

## 4. 通用追问 live 演示产物
- 汇总索引：[chat_clarification_style_live_summary.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_style_live_summary.json)
- 缺少时间范围：[chat_clarification_time_range_style_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_time_range_style_live.json)
- 缺少查询对象：[chat_clarification_target_style_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_target_style_live.json)
- 缺少阈值：[chat_clarification_threshold_style_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_threshold_style_live.json)
- 追问演示服务日志：
[clarification_style_api_stdout.log](H:/WeatherPlanner/docs/demos/artifacts/clarification_style_api_stdout.log)
[clarification_style_api_stderr.log](H:/WeatherPlanner/docs/demos/artifacts/clarification_style_api_stderr.log)

## 5. 追问后恢复执行 live 演示产物
- 汇总索引：[chat_clarification_resume_live_summary.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_resume_live_summary.json)
- 时间范围恢复：
[chat_clarification_resume_time_step1.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_resume_time_step1.json)
[chat_clarification_resume_time_step2.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_resume_time_step2.json)
- 阈值恢复：
[chat_clarification_resume_threshold_step1.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_resume_threshold_step1.json)
[chat_clarification_resume_threshold_step2.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_resume_threshold_step2.json)
- 恢复执行服务日志：
[clarification_resume_api_stdout.log](H:/WeatherPlanner/docs/demos/artifacts/clarification_resume_api_stdout.log)
[clarification_resume_api_stderr.log](H:/WeatherPlanner/docs/demos/artifacts/clarification_resume_api_stderr.log)

## 6. Workflow 演示场景
使用内置模板“多城市周报模板”，填入：
- `city1 = 北京`
- `day1 = 明天`
- `city2 = 上海`
- `day2 = 后天`
- `city3 = 深圳`
- `day3 = 大后天`
- `focus = 温度`

最终工作流执行：
1. 查询北京天气
2. 查询上海天气
3. 查询深圳天气
4. 生成温度对比报告
5. 导出结果文件

## 7. 统计分析演示场景
### 6.1 趋势
请求：
> 分析北京温度趋势并生成报告

结果：
- `analysisType = trend`
- `reportType = weather.analysis.trend`

### 6.2 持续时长
请求：
> 统计深圳温度超过30度的持续时长并导出

结果：
- `analysisType = threshold_duration`
- 生成 CSV 文件：[weather_threshold_duration_live.csv](H:/WeatherPlanner/docs/demos/artifacts/weather_threshold_duration_live.csv)

### 6.3 相关性
请求：
> 分析北京和上海温度相关性并生成报告

结果：
- `analysisType = correlation`
- `reportType = weather.analysis.correlation`

注意：
- 这条 live 请求链路执行成功了
- 但因为原始话术没有显式给出历史或逐小时窗口，系统实际拿到的可能只是实时点位
- 在这种单点数据下，`correlationCoefficient` 可能为空
- 如果要稳定演示相关性，建议使用更明确的话术：
  - “分析北京和上海上周逐小时温度相关性并生成报告”

## 8. 通用追问演示场景
### 7.1 缺少分析时间范围
请求：
> 分析北京和上海温度相关性并生成报告

结果：
- 返回 `needs_clarification`
- `slot = time_range`
- 主消息会先说明已理解为“温度相关性分析”，再追问时间范围

### 7.2 缺少查询对象
请求：
> 帮我查天气

结果：
- 返回 `needs_clarification`
- `slot = target`
- 主消息会先说明已理解为“查询或后续处理”，再追问查询对象

### 7.3 缺少阈值
请求：
> 统计深圳上周高温持续时长并导出

结果：
- 返回 `needs_clarification`
- `slot = threshold_value`
- 主消息会先说明已理解为“阈值持续时长统计”，再追问阈值

## 9. 追问后恢复执行演示场景
### 9.1 时间范围补齐后恢复
第一轮：
> 分析北京和上海温度相关性并生成报告

第二轮：
> 上周，逐小时

结果：
- 第 1 轮返回 `needs_clarification`
- 第 2 轮只补时间范围与粒度
- 系统恢复原任务并完成 `correlation` 分析链

### 9.2 阈值补齐后恢复
第一轮：
> 统计深圳上周高温持续时长并导出

第二轮：
> 35度

结果：
- 第 1 轮返回 `needs_clarification`
- 第 2 轮只补阈值
- 系统恢复原任务并完成 `threshold_duration` 分析与导出

## 10. API 流程示例
### 8.1 健康检查
```http
GET /health
```

### 8.2 聊天请求
```http
POST /api/chat
Content-Type: application/json
```

趋势示例：
```json
{
  "message": "分析北京温度趋势并生成报告"
}
```

持续时长示例：
```json
{
  "message": "统计深圳温度超过30度的持续时长并导出"
}
```

追问示例：
```json
{
  "message": "分析北京和上海温度相关性并生成报告"
}
```

### 8.3 调度 workflow
```http
POST /api/scheduler/create-workflow
Content-Type: application/json
```

```json
{
  "name": "E2E 立即执行天气周报演示",
  "workflowTemplateId": "<template-id>",
  "templateParameters": {
    "city1": "北京",
    "day1": "明天",
    "city2": "上海",
    "day2": "后天",
    "city3": "深圳",
    "day3": "大后天",
    "focus": "温度"
  },
  "cronExpression": "0 0 9 ? * MON"
}
```

### 8.4 立即执行任务
```http
POST /api/scheduler/{id}/run-now
Content-Type: application/json
```

```json
{
  "outputFilePath": "H:\\WeatherPlanner\\docs\\demos\\artifacts\\e2e_run_now_execution_result.json"
}
```

## 11. PowerShell 示例
```powershell
$baseUrl = "http://127.0.0.1:5003"

$body = @{
    message = "分析北京和上海温度相关性并生成报告"
} | ConvertTo-Json

Invoke-RestMethod -Uri "$baseUrl/api/chat" `
    -Method Post `
    -ContentType "application/json; charset=utf-8" `
    -Body $body
```

## 12. 注意事项
- 从仓库根目录运行 API 时，程序会自动回退读取 [appsettings.json](H:/WeatherPlanner/src/WeatherPlanner.Api/appsettings.json)
- 统计分析 live 演示、通用追问演示和 workflow 调度演示是三条独立链路
- 如果要验证相关性这类依赖时间序列的分析，最好在自然语言里显式给出历史或逐小时窗口
- 当前追问策略遵循“先内部分析，再对外只追问缺失的高影响信息”，所以 live 响应会先给一段简短理解，再给结构化问题

## Multi-Slot Clarification Live Demo (2026-04-12)
This round verifies a real three-turn clarification flow:
1. `分析相关性并生成报告`
2. `北京和上海`
3. `上周，逐小时`

Artifacts:
- [chat_multi_slot_live_fixed_step1.json](H:/WeatherPlanner/docs/demos/artifacts/chat_multi_slot_live_fixed_step1.json)
- [chat_multi_slot_live_fixed_step2.json](H:/WeatherPlanner/docs/demos/artifacts/chat_multi_slot_live_fixed_step2.json)
- [chat_multi_slot_live_fixed_step3.json](H:/WeatherPlanner/docs/demos/artifacts/chat_multi_slot_live_fixed_step3.json)
- [chat_multi_slot_live_fixed_summary.json](H:/WeatherPlanner/docs/demos/artifacts/chat_multi_slot_live_fixed_summary.json)

Key result:
- Turn 1 asks for target.
- Turn 2 asks for time range.
- Turn 3 resumes the original task and completes a 4-step workflow.
- Both Beijing and Shanghai now return `168/168` historical hourly records.
- The final report type is `weather.analysis.correlation`.

## Chat-to-Scheduler Live Demo (2026-04-12)
This round verifies the scheduler closure directly from chat in two paths.

### Same-turn scheduling
Request:
> 查询北京和上海上周天气，做相关性分析，以后每周一早上8点都这样做

Artifacts:
- [chat_to_scheduler_same_turn_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_to_scheduler_same_turn_live.json)

Key result:
- `status = completed`
- `scheduledTask.cronExpression = 0 0 8 ? * MON`
- normalized `workflowQuery = 查询北京和上海上周天气，做相关性分析`

### Follow-up scheduling
Turn 1:
> 分析北京和上海上周逐小时温度相关性并生成报告

Turn 2:
> 以后每周一早上8点这样做

Artifacts:
- [chat_to_scheduler_followup_step1_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_to_scheduler_followup_step1_live.json)
- [chat_to_scheduler_followup_step2_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_to_scheduler_followup_step2_live.json)

Key result:
- Turn 1 completes the correlation workflow.
- Turn 2 reuses the latest workflow and creates a scheduled task.
- `scheduledTask.cronExpression = 0 0 8 ? * MON`
- `workflowQuery = 分析北京和上海上周逐小时温度相关性并生成报告`

### Summary and scheduler list
- [chat_to_scheduler_live_summary.json](H:/WeatherPlanner/docs/demos/artifacts/chat_to_scheduler_live_summary.json)
- [chat_to_scheduler_scheduler_list_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_to_scheduler_scheduler_list_live.json)
- [chat_to_scheduler_api_stdout.log](H:/WeatherPlanner/docs/demos/artifacts/chat_to_scheduler_api_stdout.log)
- [chat_to_scheduler_api_stderr.log](H:/WeatherPlanner/docs/demos/artifacts/chat_to_scheduler_api_stderr.log)

## Result Delivery Live Demo (2026-04-13)
This round verifies the new delivery-oriented response layer across chat, scheduler creation, and `run-now` execution.

Artifacts:
- [delivery_chat_analysis_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_chat_analysis_live.json)
- [delivery_chat_schedule_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_chat_schedule_live.json)
- [delivery_chat_schedule_with_export_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_chat_schedule_with_export_live.json)
- [delivery_run_now_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_run_now_live.json)
- [delivery_run_now_with_export_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_run_now_with_export_live.json)
- [delivery_scheduler_executions_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_scheduler_executions_live.json)
- [delivery_scheduler_executions_with_export_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_scheduler_executions_with_export_live.json)
- [delivery_live_summary.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_live_summary.json)
- [delivery_run_now_output_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_run_now_output_live.json)
- [delivery_run_now_with_export_output_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_run_now_with_export_output_live.json)
- [delivery_api_stdout.log](H:/WeatherPlanner/docs/demos/artifacts/delivery_api_stdout.log)
- [delivery_api_stderr.log](H:/WeatherPlanner/docs/demos/artifacts/delivery_api_stderr.log)

Key result:
- Chat analysis responses now return `delivery`, `execution`, enriched `artifacts`, and `artifactBundle`.
- Chat-based scheduler creation now returns `scheduledTaskSummary` with local next-run time.
- `run-now` responses now return `delivery`, `execution`, `artifacts`, `artifactBundle`, and `scheduledTaskSummary` in one payload.
- Scheduler execution records are queryable and retain both `deliverySummary` and `artifactBundle`.

## Unsupported Chart Live Demo (2026-04-15)
This round verifies that unsupported chart requests no longer silently downgrade to another chart type.

### Chat request: scatter chart
Request:
> 提供秦皇岛下周温度，并生成散点图。

Artifacts:
- [unsupported_chart_round3_chat_scatter.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round3_chat_scatter.json)

Key result:
- `status = failed`
- `error = 当前暂不支持“散点图”。建议改用折线图查看趋势，或改用直方图查看分布。`

### Chat request: heatmap
Request:
> 提供秦皇岛下周温度，并生成热力图。

Artifacts:
- [unsupported_chart_round3_chat_heatmap.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round3_chat_heatmap.json)

Key result:
- `status = failed`
- `error = 当前暂不支持“热力图”。建议先改用折线图、直方图或表格查看同一组数据。`

### Scheduler failure chain
This round also verifies the same unsupported-chart message through scheduler creation, `run-now`, and latest-execution summary.

Artifacts:
- [unsupported_chart_round3_create_task.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round3_create_task.json)
- [unsupported_chart_round3_run_now.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round3_run_now.json)
- [unsupported_chart_round3_scheduler_detail.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round3_scheduler_detail.json)
- [unsupported_chart_round3_latest_execution.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round3_latest_execution.json)
- [unsupported_chart_round3_summary.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round3_summary.json)

Key result:
- `run-now` fails with the same unsupported-chart message
- scheduler detail keeps the same failure summary
- latest execution summary keeps the same failure summary
- the frontend can now show a dedicated “图型暂不支持” notice across:
  - chat page
  - task detail page
  - artifact bundle detail
- When the scheduled workflow includes export, the execution record exposes a primary CSV artifact with preview metadata.
- [delivery_scheduler_summary_chat_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_scheduler_summary_chat_live.json)
- [delivery_scheduler_summary_run_now_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_scheduler_summary_run_now_live.json)
- [delivery_scheduler_list_with_latest_execution_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_scheduler_list_with_latest_execution_live.json)

Additional summary result:
- Scheduler list responses now include `summaries[].latestExecution`, so the latest execution status, delivery type, summary text, and primary artifact can be rendered without a second lookup.

## Scheduler Detail Live Demo (2026-04-13)
This round verifies the new task detail and latest execution detail endpoints for frontend-friendly task pages.

Artifacts:
- [scheduler_detail_create_live.json](H:/WeatherPlanner/docs/demos/artifacts/scheduler_detail_create_live.json)
- [scheduler_detail_run_now_live.json](H:/WeatherPlanner/docs/demos/artifacts/scheduler_detail_run_now_live.json)
- [scheduler_task_detail_live.json](H:/WeatherPlanner/docs/demos/artifacts/scheduler_task_detail_live.json)
- [scheduler_latest_execution_live.json](H:/WeatherPlanner/docs/demos/artifacts/scheduler_latest_execution_live.json)
- [scheduler_detail_list_live.json](H:/WeatherPlanner/docs/demos/artifacts/scheduler_detail_list_live.json)
- [scheduler_detail_live_summary.json](H:/WeatherPlanner/docs/demos/artifacts/scheduler_detail_live_summary.json)
- [scheduler_detail_run_now_output_live.json](H:/WeatherPlanner/docs/demos/artifacts/scheduler_detail_run_now_output_live.json)
- [scheduler_detail_api_stdout.log](H:/WeatherPlanner/docs/demos/artifacts/scheduler_detail_api_stdout.log)
- [scheduler_detail_api_stderr.log](H:/WeatherPlanner/docs/demos/artifacts/scheduler_detail_api_stderr.log)

Key result:
- `GET /api/scheduler/{id}` now returns `message`, `task`, `summary`, `latestExecution`, and `recentExecutions`.
- `GET /api/scheduler/{id}/latest-execution` now returns a compact latest execution payload that is easy to render in a task detail sidebar or status card.
- The task detail response exposes the latest primary artifact, recent execution history, and a readable summary without requiring the frontend to parse `context.stepResults`.

## Unsupported Chart Live Demo Round 4 (2026-04-15)
This round re-validates the unsupported-chart path after the frontend error cards were unified across chat, task detail, and artifact bundle detail.

### Chat request: scatter chart
Request:
> 提供秦皇岛下周温度，并生成散点图。

Artifacts:
- [unsupported_chart_round4_chat_scatter.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round4_chat_scatter.json)

Key result:
- `status = failed`
- `error = 当前暂不支持“散点图”。建议改用折线图查看趋势，或改用直方图查看分布。`

### Chat request: heatmap
Request:
> 提供秦皇岛下周温度，并生成热力图。

Artifacts:
- [unsupported_chart_round4_chat_heatmap.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round4_chat_heatmap.json)

Key result:
- `status = failed`
- `error = 当前暂不支持“热力图”。建议先改用折线图、直方图或表格查看同一组数据。`

### Scheduler failure chain: heatmap
This round also verifies the same unsupported-chart message through scheduler creation, `run-now`, task detail, and latest-execution summary.

Artifacts:
- [unsupported_chart_round4_chat_schedule_heatmap.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round4_chat_schedule_heatmap.json)
- [unsupported_chart_round4_run_now_heatmap.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round4_run_now_heatmap.json)
- [unsupported_chart_round4_scheduler_detail_heatmap.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round4_scheduler_detail_heatmap.json)
- [unsupported_chart_round4_scheduler_latest_execution_heatmap.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round4_scheduler_latest_execution_heatmap.json)
- [unsupported_chart_round4_summary.json](H:/WeatherPlanner/docs/demos/artifacts/unsupported_chart_round4_summary.json)

Key result:
- chat, `run-now`, task detail, and latest-execution all keep the same unsupported-heatmap summary
- the frontend can now show the same dedicated unsupported-chart notice across:
  - chat page
  - task detail page
  - artifact bundle detail
