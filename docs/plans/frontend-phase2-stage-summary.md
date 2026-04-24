# WeatherPlanner Frontend Phase 2 Stage Summary

## Summary

截至 2026-04-17，WeatherPlanner 前端第二阶段已经从“联调骨架”进入“阶段性可验收”状态。
当前重点不再是继续扩页面数量，而是：

1. 保持现有主链稳定。
2. 让跨页对象边界更清楚。
3. 在不改后端接口的前提下，把体验、验收和文档都收口。

## Current Page Map

### Formal Primary Pages

- `ChatWorkbenchPage`
- `SchedulerListPage`
- `SchedulerTaskDetailPage`

### Standalone Detail Pages

- `ArtifactBundleDetailPage`
- `ExecutionDetailPage`

### Deferred Pages

- `会话/任务历史页`
- `模板页(skills)`

## What Is Now Stable

### 1. App Shell

- 顶层 shell 已经统一成产品化工作台。
- 当前焦点区、导航、切换节奏和双语切换已经稳定。

### 2. Chat Workbench

- 成功态、`needs_clarification`、unsupported-chart 失败态都已经稳定。
- `delivery / execution / visualizations / artifactBundle / scheduledTaskSummary` 的阅读路径已经拆开。
- 结果包入口已经是稳定 handoff，不再只是临时动作。

### 3. Scheduler List

- 列表概览、筛选、搜索、结果卡层级已经稳定。
- 列表页只负责任务浏览和进入详情，不再承担过多深阅读职责。

### 4. Scheduler Task Detail

- `latest / run-now / main delivery / history` 四块主区已经成型。
- 当前焦点 execution、历史 execution 和 run-now 结果之间的关系已经更清楚。
- 任务详情页继续作为调度上下文中心。

### 5. Artifact Bundle Detail

- 结果包已经成为独立对象。
- 当前 bundle detail 能稳定承载：
  - bundle metadata
  - artifact list
  - preview area
  - visualization handoff

### 6. Execution Detail

- 单次执行已经可以独立阅读。
- 当前 execution detail 继续复用任务详情页里的执行内容工作区，不重复定义后端语义。

## Locked Cross-Page Flows

当前已经稳定并纳入自动化回归的关键跨页链路：

1. `scheduler list -> task detail`
2. `task detail -> artifact bundle detail`
3. `task detail -> execution detail`
4. `task detail -> execution detail -> artifact bundle detail -> back to execution detail`

## API / Data Boundary

当前前端继续严格遵守下面边界：

- 不改后端 `delivery / execution / artifacts / artifactBundle / visualizations / scheduledTaskSummary` 结构。
- 图表继续只消费后端 `visualizations` spec。
- 前端不自行猜图表含义，不新增图表语义推断层。
- 详情页增强主要发生在“承载层和阅读结构”，不是重写后端数据模型。

## Regression Status

### Backend

- 真实 API baseline 当前为 `16/16` 通过。

### Frontend

- 页面级回归当前为 `30/30` 通过。
- `npm run lint` 当前通过。

## Manual Acceptance Scope

当前建议人工验收聚焦这 5 页：

- `ChatWorkbenchPage`
- `SchedulerListPage`
- `SchedulerTaskDetailPage`
- `ArtifactBundleDetailPage`
- `ExecutionDetailPage`

重点不是再发散看更多页面，而是确认下面几类感受：

1. 页面切换是否顺。
2. 主次关系是否清楚。
3. 成功态、追问态、失败态是否都可读。
4. 详情页是否真的像独立对象。
5. 返回链路是否保持上下文。

## Deferred Scope

当前明确后置，不进入本阶段继续实现：

- 独立 `会话/任务历史页`
- 独立 `模板页(skills)`
- dashboard / settings / global chart 页
- 新的前端图表语义系统

## Recommended Next Step

当前最推荐的下一步不是继续扩页，而是从下面两条里选一条：

1. 先按验收清单做一轮人工验收，把真实反馈收回来。
2. 如果人工验收已经基本稳定，就开始做最后一轮轻量 polish，只修高价值观感问题，不再大动结构。

## Sign-off Suggestion

如果下面几项都成立，就可以把“前端第二阶段基础收口”视为完成：

1. 双语切换稳定。
2. 聊天三态稳定。
3. 调度主链稳定。
4. 结果包详情稳定。
5. 执行详情稳定。
6. 跨页返回链不丢上下文。
7. 视觉统一性达到当前阶段预期。
