# WeatherPlanner Frontend Phase 3 Stage Summary

## Summary

截至 2026-04-17，WeatherPlanner 前端第三阶段的第一步已经落地：`HistoryHubPage` 作为新的顶层正式页面接入，承载“会话历史 + 任务历史”的双轨浏览体验。

这一轮的重点不是继续扩更多页面，而是先把历史事实源、历史页入口、跨页返回链和自动化基线接稳：

1. 会话历史改为服务器端持久化
2. 历史页成为新的顶层导航入口
3. 历史页可以继续打开任务详情、执行详情、结果包详情
4. 返回历史页时保留原有焦点，不回到空态

## Current Page Map

### Formal Primary Pages

- `ChatWorkbenchPage`
- `SchedulerListPage`
- `SchedulerTaskDetailPage`
- `HistoryHubPage`

### Standalone Detail Pages

- `ArtifactBundleDetailPage`
- `ExecutionDetailPage`

### Deferred Pages

- 独立会话详情页
- 模板页（skills）

## What Is Now Stable

### 1. Session History Persistence

- 会话历史现在保存在后端服务器端本地磁盘
- 默认目录为 `App_Data/sessions`
- 一会话一 JSON 文件
- 服务重启后仍可回看已保存会话

### 2. History APIs

- `GET /api/history/sessions`
- `GET /api/history/sessions/{sessionId}`

前端不直接消费 `ChatSession` 运行时模型，而是消费专门的 history DTO。

### 3. History Hub Page

- `HistoryHubPage` 已经接入顶层导航
- 页面固定为双轨分区：
  - `Conversation lane`
  - `Task lane`
- 不采用统一时间线，不混排聊天 turn、任务卡和执行记录

### 4. Conversation Lane

- 展示 session list
- 展示 selected session transcript workspace
- 支持查看 selected turn 的：
  - user / assistant message
  - delivery summary
  - clarification state
  - artifact bundle handoff

### 5. Task Lane

- 复用现有 scheduler list / detail 数据链
- 展示 selected task summary
- 展示 recent executions
- 支持继续打开：
  - `SchedulerTaskDetailPage`
  - `ExecutionDetailPage`
  - `ArtifactBundleDetailPage`

## Locked Cross-Page Flows

当前已锁住的历史页关键链路：

1. `history -> task detail -> back to history`
2. `history -> execution detail -> back to history`
3. `history -> bundle detail -> back to history`
4. `history -> execution detail -> bundle detail -> back to execution detail`

## Data Boundary

当前历史页继续遵守这些边界：

- 会话历史事实源在后端，不放浏览器本地
- 任务历史继续复用现有 scheduler 接口
- 会话轨第一版只支持回看 transcript、状态、交付摘要和 bundle 入口
- 不从会话历史直接打开 `ExecutionDetailPage`
- 图表仍只消费后端 `visualizations` spec

## Regression Status

### Backend

- `dotnet test`：`151/151` 通过
- 新增覆盖：
  - `JsonFileSessionStore`
  - `HistoryController`
  - `ChatService` turn 三态持久化

### Frontend

- `npm test`：`32/32` 通过
- `npm run lint`：通过
- 新增覆盖：
  - `HistoryHubPage.regression.test.tsx`
  - `App.regression.test.tsx` 历史页跨页闭环

## Recommended Next Step

当前最适合的下一步不是继续扩新页面，而是：

1. 先按历史页验收清单做一轮人工验收
2. 再根据真实反馈决定是否继续增强：
   - 历史筛选 / 搜索
   - 历史页视觉 polish
   - 独立会话详情页

## Not In Scope Yet

这一轮明确没有进入实现范围：

- 历史删除 / 归档 / 重命名
- 历史全文搜索
- 会话历史分页 UI
- 独立会话详情页
- skills 模板中心
