# WeatherPlanner API Regression Baseline

## 目标

这份文档定义当前 WeatherPlanner 的可重复真实 API 回归入口。它主要用于锁住以下能力：

- 时间表达
- 地点表达
- 支持 / 不支持图型
- `needs_clarification`
- scheduler 交付链
- 降水查询与错码输入兜底

## 脚本入口

运行：

```powershell
powershell -ExecutionPolicy Bypass -File H:\WeatherPlanner\scripts\api-regression-baseline.ps1 -StartApiIfNeeded
```

默认行为：

- 先检查 `GET /health`
- 本地 API 未启动时可自动拉起
- 把每一个样例的 request / response JSON 输出到 `H:\WeatherPlanner\docs\demos\artifacts\api_regression_baseline`
- 额外生成一份总览 `api_regression_summary.json`

## 当前覆盖样例

### 时间

- 查询北京昨天的天气情况
- 查询北京 4 月 17 日的天气，并生成报告
- 分析北京和上海温度相关性
- 分析北京 2025 年 1 月 3 日和 2026 年 9 月 8 日的天气情况，并生成报告

### 地点

- 查询唐山未来一周降水量
- 错码输入回放样例
- 查询唐山未来一周温度
- 查询唐山未来一周降水量，并生成图表
- 提供秦皇岛下周降水量的预测，并生成报告
- 提供秦皇岛机场下周降水量的预测，并生成报告
- 查询东经 119.07、北纬 39.67 这个位置明天的天气

### 图表

- 提供秦皇岛的下周温度，并生成直方图
- 提供秦皇岛下周温度，并生成散点图
- 统计深圳上周累计降水并生成饼图
- 用仪表盘展示北京当前温度和风速

### 调度交付链

- chat-based scheduler creation
- `GET /api/scheduler/list`
- `run-now`
- task detail
- latest execution summary

## 当前断言策略

脚本只校验稳定字段，不追求把整段自然语言结果全文比对。当前重点断言：

- `status`
- `error` 片段
- clarification 是否存在
- clarification question 片段
- `visualizations[*].type`
- `requestedTask.target.city`
- `requestedTask.elements`
- `visualizations[*].spec.encoding.y`
- `delivery / execution / scheduledTaskSummary`
- scheduler `recentExecutions / latestExecution`

当前刻意不校验：

- 全量 `message` 长文本
- 随机 ID
- 时间戳
- 绝对导出文件名

## 当前状态

当前固定真实 API 基线结果：

- 总样例数：`16`
- 当前通过数：`16`
- 当前失败数：`0`

这套固定 payload 也是前端最小联调回归的直接数据源。

## 与前端回归的关系

前端当前直接消费这批 JSON：

- `chat_chart_histogram_qhd.json`
- `chat_chart_scatter_qhd_unsupported.json`
- `chat_clarification_missing_time_range.json`
- `scheduler_list.json`
- `scheduler_task_detail.json`
- `scheduler_latest_execution.json`
- `scheduler_run_now.json`

这样可以保证：

- 后端真实输出是什么，前端联调就消费什么
- 不额外造一套前端假数据
- `visualizations` 仍然保持后端语义层，不绑定前端图表库含义猜测

## 下一步建议

推荐继续按这个顺序推进：

1. 继续扩固定 API 样例，而不是重做脚手架。
2. 把更多真实问题提升为验收快照。
3. 在当前 payload 基线稳定后再进入更高阶段的前端增强。

## 2026-04-17 Frontend Consumption Update

当前这套固定 API baseline 不再只服务于单页联调，而是直接支撑下面这组页面关系：

- `ChatWorkbenchPage`
- `SchedulerListPage`
- `SchedulerTaskDetailPage`
- `ArtifactBundleDetailPage`
- `ExecutionDetailPage`

### How The Fixed Payloads Are Used

- `chat_chart_histogram_qhd.json`
  - 用于聊天成功态
  - 用于结果包详情入口
- `chat_chart_scatter_qhd_unsupported.json`
  - 用于 unsupported-chart 失败态
- `chat_clarification_missing_time_range.json`
  - 用于 `needs_clarification`
- `scheduler_list.json`
  - 用于调度任务列表
- `scheduler_task_detail.json`
  - 用于任务详情
  - 用于单次执行详情页的主记录来源
- `scheduler_latest_execution.json`
  - 用于任务详情右侧 latest summary
- `scheduler_run_now.json`
  - 用于 `run-now` 焦点切换

### Cross-Page Flows Now Locked By Frontend Regression

- `scheduler list -> task detail`
- `task detail -> artifact bundle detail`
- `task detail -> execution detail`
- `task detail -> execution detail -> artifact bundle detail -> back to execution detail`

### Current Verification State

- 前端回归当前为 `30/30` 通过。
- `npm run lint` 当前通过。
- 这意味着后端固定 payload 已经不仅能喂给页面局部组件，还能支撑当前整套主链和两个详情页的入口切换。
