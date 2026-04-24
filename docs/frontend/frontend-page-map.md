# WeatherPlanner 前端页面地图

## 目标
这份页面地图用于把前端展示层和当前后端真实接口稳定对齐，避免继续围绕静态设计稿做概念性扩展。

## 当前优先页面

### 1. 聊天工作台
用途：
- 发送自然语言请求
- 展示 `completed / needs_clarification / failed`
- 展示 `delivery / execution / artifacts / artifactBundle / scheduledTaskSummary`

主要接口：
- `POST /api/chat`

主展示字段：
- `message`
- `delivery`
- `execution`
- `artifacts`
- `artifactBundle`
- `clarification`
- `scheduledTaskSummary`

### 2. 调度任务列表
用途：
- 浏览任务状态
- 快速看到最近一次执行结果
- 进入任务详情

主要接口：
- `GET /api/scheduler/list`

主展示字段：
- `summaries[].name`
- `summaries[].scheduleDescription`
- `summaries[].nextRunLocalTime`
- `summaries[].latestExecution.status`
- `summaries[].latestExecution.summary`
- `summaries[].latestExecution.primaryArtifactLabel`

### 3. 调度任务详情
用途：
- 查看单个任务配置
- 查看最近执行摘要
- 查看近几次执行记录
- 触发 `run-now`

主要接口：
- `GET /api/scheduler/{id}`
- `GET /api/scheduler/{id}/latest-execution`
- `POST /api/scheduler/{id}/run-now`

主展示字段：
- `summary`
- `latestExecution`
- `recentExecutions`
- `runNow.delivery`
- `runNow.artifactBundle`

### 4. 单次执行详情
用途：
- 让用户看懂某次执行到底做了什么
- 突出主产物、附属产物、失败原因和建议操作

当前承载方式：
- 先放在任务详情页右侧的执行记录列表 + 主区域详情卡片
- 后续可以独立成抽屉或详情页

主要接口来源：
- `GET /api/scheduler/{id}` 的 `recentExecutions`

主展示字段：
- `executionId`
- `status`
- `startedAt`
- `completedAt`
- `deliverySummary`
- `artifactBundle`
- `error`

## 建议组件
- `DeliverySummaryCard`
- `ExecutionStatusCard`
- `PrimaryArtifactCard`
- `ArtifactList`
- `ArtifactBundleCard`
- `ScheduledTaskCard`
- `LatestExecutionCard`
- `ExecutionRecordDetailCard`
- `ClarificationCard`
- `FailureSuggestionCard`

## 后续可扩展页面

### 结果包详情页
适合后续承接多产物 workflow：
- 主报告
- 图表 PNG
- 数据表 CSV
- 原始 JSON

### 会话历史页
适合后续承接：
- 最近聊天会话
- 最近交付结果
- 最近创建的调度任务

### 模板页
适合后续承接：
- 内置模板
- 用户模板
- 参数化执行
- 一键转调度
