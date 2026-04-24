# WeatherPlanner 前端对接说明：任务详情与结果交付

## 目标
这份说明用于前端对接以下 3 类页面或组件：

- 聊天结果展示
- 调度任务列表
- 调度任务详情 / 最近执行详情

当前后端已经提供一套相对稳定的结果交付结构，前端不需要直接解析 `context.stepResults` 作为主展示来源。默认优先读取：

- `delivery`
- `execution`
- `artifacts`
- `artifactBundle`
- `scheduledTaskSummary`

## 推荐接口

### 1. 聊天结果
接口：
- `POST /api/chat`

前端主读字段：
- `status`
- `message`
- `delivery`
- `execution`
- `artifacts`
- `artifactBundle`
- `scheduledTaskSummary`

仍保留但建议作为调试信息读取：
- `context`

### 2. 调度任务列表
接口：
- `GET /api/scheduler/list`

返回结构：
- `tasks`
- `summaries`

前端展示建议优先使用：
- `summaries`

原因：
- `summaries` 已经带了本地化后的调度描述
- `summaries[].latestExecution` 已经是可直接展示的最近执行摘要

### 3. 调度任务详情
接口：
- `GET /api/scheduler/{id}`

返回结构：
- `message`
- `task`
- `summary`
- `latestExecution`
- `recentExecutions`

用途建议：
- `task`：基础配置区
- `summary`：页面顶部摘要区
- `latestExecution`：最近执行卡片
- `recentExecutions`：执行历史列表

### 4. 最近执行详情
接口：
- `GET /api/scheduler/{id}/latest-execution`

返回结构：
- `message`
- `taskId`
- `taskName`
- `latestExecution`

用途建议：
- 调度列表侧边弹层
- 详情页右侧状态卡片
- 轻量轮询更新

### 5. 执行记录列表
接口：
- `GET /api/scheduler/{id}/executions`

用途建议：
- 历史执行列表
- 执行时间线

### 6. 单次执行记录详情
接口：
- `GET /api/scheduler/executions/{executionId}`

用途建议：
- 某次执行详情页
- 查看该次执行的 `deliverySummary / artifactBundle / error`

### 7. 立即执行
接口：
- `POST /api/scheduler/{id}/run-now`

前端主读字段：
- `message`
- `execution`
- `delivery`
- `artifacts`
- `artifactBundle`
- `scheduledTaskSummary`

## 关键模型说明

### ChatResponse
聊天结果页建议优先展示：

- `message`
  - 一句自然语言摘要
- `delivery`
  - 用户可读交付摘要
- `execution`
  - 执行元数据
- `artifactBundle`
  - 多产物结果包
- `artifacts`
  - 文件清单
- `scheduledTaskSummary`
  - 如果这轮是“创建周期任务”，直接展示它

### DeliverySummary
常用字段：
- `type`
- `title`
- `summary`
- `highlights`
- `timeRange`
- `locations`
- `analysisType`
- `sourceNames`

前端用途：
- 结果卡片标题
- 副标题
- 高亮标签
- 时间范围和地点信息

### ExecutionOutcome
常用字段：
- `executionId`
- `status`
- `stepCount`
- `successfulStepCount`
- `failedStepCount`
- `completedAt`

前端用途：
- 执行状态条
- 步骤统计
- 完成时间

### ChatArtifact
常用字段：
- `type`
- `label`
- `filePath`
- `role`
- `description`
- `mediaType`
- `sizeBytes`
- `createdAt`
- `preview`

前端规则建议：
- `role = primary`
  - 默认主按钮 / 主下载入口
- `role = secondary`
  - 次要结果
- `role = supporting`
  - 收进“更多文件”

### ArtifactBundle
常用字段：
- `bundleId`
- `bundleName`
- `createdAt`
- `primaryArtifact`
- `secondaryArtifacts`
- `summary`

前端用途：
- 多产物结果包卡片
- 主文件 + 次文件布局

### ScheduledTaskSummary
常用字段：
- `taskId`
- `name`
- `scheduleDescription`
- `workflowTitle`
- `workflowQuery`
- `nextRunLocalTime`
- `isActive`
- `latestExecution`

前端用途：
- 调度任务卡片
- 调度列表项
- 任务详情页顶部摘要

### ScheduledExecutionSummary
常用字段：
- `executionId`
- `status`
- `completedAt`
- `deliveryType`
- `deliveryTitle`
- `summary`
- `primaryArtifactLabel`
- `primaryArtifactPath`
- `failedStepDescription`
- `suggestedAction`
- `error`

前端用途：
- 最近执行卡片
- 失败提示卡片
- 主产物快捷入口

## 页面实现建议

### A. 聊天结果页
建议分 4 块：

1. 结果摘要
- `message`
- `delivery.title`
- `delivery.summary`

2. 高亮信息
- `delivery.highlights`
- `delivery.locations`
- `delivery.timeRange`

3. 主产物
- `artifactBundle.primaryArtifact` 或 `artifacts` 里 `role = primary`

4. 更多产物
- `artifactBundle.secondaryArtifacts`

### B. 调度任务列表
每个列表项建议展示：

- `summary.name`
- `summary.scheduleDescription`
- `summary.nextRunLocalTime`
- `summary.latestExecution.status`
- `summary.latestExecution.summary`
- `summary.latestExecution.primaryArtifactLabel`

失败时额外展示：
- `summary.latestExecution.failedStepDescription`
- `summary.latestExecution.suggestedAction`

### C. 调度任务详情页
建议布局：

1. 顶部摘要
- `summary.name`
- `summary.scheduleDescription`
- `summary.workflowTitle`
- `summary.nextRunLocalTime`

2. 最近执行
- `latestExecution.status`
- `latestExecution.completedAt`
- `latestExecution.summary`
- `latestExecution.primaryArtifactLabel`
- `latestExecution.failedStepDescription`
- `latestExecution.suggestedAction`

3. 历史执行列表
- `recentExecutions`

4. 原始配置
- `task.workflowQuery`
- `task.cronExpression`
- `task.isActive`

## 字段优先级建议
如果同一信息在多个地方都能拿到，前端优先级建议如下：

1. 主展示优先读 `summary / delivery / latestExecution`
2. 文件展示优先读 `artifactBundle`
3. 只有调试或深度查看时再读 `task / execution / context`

## 已有真实演示文件
可直接作为联调样例：

- [delivery_chat_analysis_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_chat_analysis_live.json)
- [delivery_run_now_with_export_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_run_now_with_export_live.json)
- [delivery_scheduler_list_with_latest_execution_live.json](H:/WeatherPlanner/docs/demos/artifacts/delivery_scheduler_list_with_latest_execution_live.json)
- [scheduler_task_detail_live.json](H:/WeatherPlanner/docs/demos/artifacts/scheduler_task_detail_live.json)
- [scheduler_latest_execution_live.json](H:/WeatherPlanner/docs/demos/artifacts/scheduler_latest_execution_live.json)

## 当前约定
- 文件路径当前直接返回本地绝对路径
- `Context` 保留，但不是前端主展示模型
- 若存在 `artifactBundle`，优先展示它
- 若不存在 `artifactBundle`，从 `artifacts` 中选择 `role = primary` 的文件作为主结果
