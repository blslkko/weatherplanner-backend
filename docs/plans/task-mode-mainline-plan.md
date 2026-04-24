# WeatherPlanner 任务模式主线梳理

## 1. 目的

这份文档用于把 `WeatherPlanner` 当前任务模式的真实实现、能力边界、缺口和后续实施顺序收口成一个统一入口。

目标不是重新描述“任务模式理想上应该是什么”，而是明确：

- 当前代码已经做到哪一步
- 现有文档分别覆盖了什么
- 还缺哪些主线内容没有成文
- 下一阶段应该按什么顺序推进

## 2. 当前真实状态

### 2.1 能力判断

任务模式不是空样子，已经是“可用第一版”。

当前已经真实打通：

- 聊天创建任务
- 调度任务列表与任务详情读取
- `run-now` 立即执行
- 最近执行记录与历史执行记录读取
- 任务执行后的 `delivery / artifactBundle / visualizations` 联动展示

但当前还不能把它视为“长期可靠的生产级任务中心”，主要原因是：

- 任务和执行记录仍是进程内内存存储
- 自然语言调度表达只覆盖了基础场景
- 单轮混合表达还没有完全收口
- 生命周期还缺编辑链路

### 2.2 代码层已完成内容

#### 调度与任务存储

- [SchedulerService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/SchedulerService.cs)
  - 已接入 Quartz
  - 支持创建、暂停、恢复、删除任务
  - 支持读取任务列表、任务详情、执行记录
  - 当前 `_tasks` 与 `_executionRecords` 仍为内存集合

#### 任务执行

- [ScheduledWorkflowRunner.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/ScheduledWorkflowRunner.cs)
  - 会把 `ScheduledTask` 转成真实 `Planner -> Execute` 执行链
  - 执行后生成 `DeliveryDecision`、`DeliverySummary`、`ArtifactBundle`
  - 会把本次执行结果写回调度服务

#### API

- [SchedulerController.cs](H:/WeatherPlanner/src/WeatherPlanner.Api/Controllers/SchedulerController.cs)
  - 已提供任务列表、详情、最近执行、执行历史、创建、暂停、恢复、删除、立即执行等接口

#### 聊天到任务的转换

- [ChatService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/ChatService.cs)
  - 已支持从聊天请求里创建调度任务
  - 已支持 follow-up 场景下把“刚才那条 workflow”转成任务
  - 已有基础的 schedule spec 解析和澄清链

#### 前端承接

- [SchedulerListPage.tsx](H:/weatherplanner.frontend/src/pages/SchedulerListPage.tsx)
- [SchedulerTaskDetailPage.tsx](H:/weatherplanner.frontend/src/pages/SchedulerTaskDetailPage.tsx)
- [ExecutionDetailPage.tsx](H:/weatherplanner.frontend/src/pages/ExecutionDetailPage.tsx)

当前前端已经不是占位页，而是真正在消费：

- `scheduledTaskSummary`
- `latestExecution`
- `recentExecutions`
- `artifactBundle`
- `delivery`

#### 测试覆盖

- [ChatServiceTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/ChatServiceTests.cs)
- [SchedulerApiTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/SchedulerApiTests.cs)

当前已经覆盖：

- 单轮建任务
- 澄清后建任务
- `run-now`
- 调度 API 基础链路
- “固定时刻天气查询不应误入 schedule” 等边界

## 3. 当前边界与主要缺口

### 3.1 自然语言任务适配还不够完整

现在系统已经能处理一部分：

- `把刚才这条查询设成任务`
- `每天/每周几几点执行`

但还没有达到产品上“用户随便自然说，系统都能稳定拆成 workflow + schedule”的程度。

仍需继续覆盖的主线表达包括：

- `查询北京明日早上8点天气，并设置成任务每天晚上20时执行`
- `以后每天帮我跑一次`
- `设成定时任务`
- `每天晚上8点自动查`
- `每周一到周五早上执行`

### 3.2 任务持久化缺失

这是当前最硬的缺口。

[SchedulerService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/SchedulerService.cs) 现在把任务和执行记录放在：

- `_tasks`
- `_executionRecords`

这意味着：

- 后端服务重启后，任务和执行记录不能视为可靠保留
- 当前适合演示和短期联调，不适合长期运行依赖

### 3.3 执行语义还需要进一步定稿

任务模式真正要长期可用，必须明确：

- 保存的是原始句子，还是规范化 workflow
- `明日 8 点` 这类相对时间在每次执行时如何解释
- `10 小时后` 这类相对时间是否按执行时重新计算
- 单位偏好、交付偏好、时间序列处理是否随 workflow 一起保存

当前代码已经能跑，但这些规则还没有集中成文。

### 3.4 生命周期还不完整

当前已经有：

- 创建
- 查看
- 暂停
- 恢复
- 删除
- 立即执行

当前明显还缺：

- 编辑任务
- 复制任务
- 从历史执行反向生成新任务
- 修改调度规则而不重建任务

### 3.5 失败处理与观测还偏基础

当前已经能看到最近执行、失败摘要和主产物，但还没有形成完整的任务观测层：

- 失败是否自动重试
- 可重试与不可重试错误如何区分
- 最近失败原因如何统一归纳
- 任务的创建/修改轨迹如何展示
- 任务详情页如何稳定承接“最近一次成功结果”和“最近一次失败结果”

## 4. 现有文档覆盖情况

当前项目里并不是没有任务模式文档，而是分散在多个层级里。

### 4.1 已有且有价值的文档

#### 架构层

- [natural-language-weather-workflow-architecture.md](H:/WeatherPlanner/docs/architecture/natural-language-weather-workflow-architecture.md)
  - 已把 `Scheduler` 放进自然语言 workflow 体系
  - 已明确“调度闭环”和“工作流模板”方向

- [intent-gate-and-analysis-architecture.md](H:/WeatherPlanner/docs/architecture/intent-gate-and-analysis-architecture.md)
  - 已把 `schedule` 当成 request category
  - 有助于理解“任务语义不是外挂能力”

#### 前端/接口对接层

- [task-detail-and-delivery-integration.md](H:/WeatherPlanner/docs/frontend/task-detail-and-delivery-integration.md)
  - 这是当前最直接的任务模式前后端对接文档
  - 已覆盖 `/api/scheduler/list`、`/api/scheduler/{id}`、`run-now`、`latestExecution` 等读取方式

- [frontend-phase2-stage-summary.md](H:/WeatherPlanner/docs/plans/frontend-phase2-stage-summary.md)
- [frontend-phase2-acceptance-checklist.md](H:/WeatherPlanner/docs/plans/frontend-phase2-acceptance-checklist.md)
  - 已说明任务列表页、详情页、执行详情页进入阶段性收口

#### 证据/联调产物层

- `docs/demos/artifacts/` 下多份 `scheduler_*`、`delivery_*`、`chat_to_scheduler_*` 文件
  - 可作为真实 payload 和联调快照

### 4.2 当前最缺的文档

项目现在最缺的，不是“有没有任务模式文档”，而是缺一份单独的主线文档，把下列内容统一收口：

- 当前状态
- 自然语言任务适配边界
- workflow 与 schedule 的拆分规则
- 持久化路线
- 执行语义
- 生命周期
- 失败处理与观测
- 专项验收范围

本文就是为了解决这个缺口。

## 5. 目标状态

任务模式的目标状态不是“能创建任务”，而是成为 `WeatherPlanner` 的稳定 workflow 沉淀层。

目标状态应满足：

- 用户能用自然语言一句话表达“查询 + 调度”
- 系统能自动拆分 workflow 与 schedule
- 任务被可靠持久化
- 后端重启后任务仍能恢复
- `run-now` 与定时执行共用同一套 workflow 语义
- 相对时间按执行时重新解释
- 单位偏好、导出偏好、交付偏好随 workflow 一起保存
- 任务详情页能稳定展示最近执行、历史执行和产物包

## 6. 建议实施顺序

配套实现级设计文档：

- [task-mode-persistence-design.md](H:/WeatherPlanner/docs/plans/task-mode-persistence-design.md)
  - 任务持久化第一版设计，优先复用 `JsonFileSessionStore` 风格的文件持久化模式

### 阶段 A：任务持久化

优先级最高。

目标：

- 把 `ScheduledTask` 与 `ScheduledExecutionRecord` 落到持久化存储
- 服务重启后自动恢复任务和 trigger
- 历史执行可回放

建议最小落地范围：

- `ScheduledTask`
- `ScheduledExecutionRecord`
- `ArtifactBundle` 关联索引
- `LatestExecution` 快照字段

### 阶段 B：自然语言任务拆分

目标：

- 稳定吃住“查询 + 设成任务 + 调度规则”混合表达
- 强化 workflow 与 schedule 的自动拆分

重点样例：

- `查询北京明日早上8点天气，并设置成任务每天晚上20时执行`
- `以后每天帮我跑一次`
- `把刚才这条查询设成每周一早上跑`

### 阶段 C：执行语义定稿

目标：

- 统一定义任务保存内容
- 相对时间统一按执行时解释
- 单位偏好和交付偏好随任务一起保存

重点规则：

- `明日 8 点` 在任务里应按执行当天重新解释
- `10 小时后` 在任务里应按实际执行时间重新计算
- `deliveryDecision` 不应在任务执行时退回默认策略

### 阶段 D：生命周期补齐

目标：

- 增加编辑任务
- 增加复制任务
- 支持修改 cron / workflow / 默认参数

### 阶段 E：失败处理与观测

目标：

- 统一失败原因摘要
- 引入重试策略
- 任务详情页稳定承接最近成功/失败结果

## 7. 建议专项验收范围

### 7.1 自然语言建任务

- 单轮混合表达建任务
- follow-up 建任务
- 每天/每周调度表达
- 口语化时间表达

### 7.2 持久化与恢复

- 创建任务后重启服务
- 任务列表仍可读
- 最近执行记录仍可读
- Quartz trigger 恢复正常

### 7.3 执行一致性

- `run-now` 与定时执行输出一致
- 相对时间按执行时解释
- 单位偏好、导出偏好、交付偏好沿用当前 workflow

### 7.4 前端任务体验

- 列表页可读
- 详情页可读
- 最新执行与历史执行切换清晰
- 主产物和次产物承接稳定

## 8. 结论

`WeatherPlanner` 的任务模式已经不是空壳，而是一个真实可用的第一版：

- 它已经能建任务、跑任务、看结果
- 也已经有前端承接和基础回归

但它还没有完成“主线化”：

- 任务持久化仍缺
- 自然语言单轮混合表达仍需继续吃稳
- 执行语义、生命周期、观测和验收还没有统一收口

因此，接下来这条线最正确的推进方式，不是零散修一句话，而是围绕本文的 5 条主线继续收口：

1. 持久化
2. 自然语言任务拆分
3. 执行语义定稿
4. 生命周期补齐
5. 失败处理与观测

## Progress Snapshot - 2026-04-22

### Current Stage

任务模式已经从“可演示第一版”推进到“可管理、可恢复、自然语言适配持续增强”的阶段。

当前整体判断：

- 完成度大约在 `70%` 左右
- 已经明显不是空壳
- 但还没有达到“长期稳定生产级任务中心”

### Completed In This Stage

#### 1. Persistence V1

- 已新增任务存储抽象与文件持久化实现
- 任务与执行记录已开始落到 `App_Data/scheduler`
- 服务重启后可恢复任务并重建 Quartz trigger
- 暂停任务在重启后也能继续恢复

关键文件：

- [ITaskStore.cs](H:/WeatherPlanner/src/WeatherPlanner.Core/Interfaces/ITaskStore.cs)
- [JsonFileTaskStore.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/JsonFileTaskStore.cs)
- [SchedulerService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/SchedulerService.cs)

#### 2. Natural-Language Scheduling Adaptation

- 已补强单轮混合表达的 workflow / schedule 拆分
- 已支持更多口语化调度表达：
  - `以后每天帮我跑一次`
  - `以后晚8点自动查`
  - `工作日早上8点执行`
  - `每周一到周五晚上8点自动发我`
- 对缺少具体时间的表达会进入澄清，而不是误建任务

关键文件：

- [ChatService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/ChatService.cs)
- [IntentGateService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/IntentGateService.cs)
- [QueryCompletenessChecker.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/QueryCompletenessChecker.cs)

#### 3. Lifecycle Management

- 后端已支持更新任务
- API 已新增 `PUT /api/scheduler/{id}`
- 前端详情页已支持编辑：
  - `name`
  - `workflow query`
  - `cron / human-friendly schedule form`
- 前端列表页与详情页都已支持：
  - pause
  - resume
  - delete
  - run now

关键文件：

- [ISchedulerService.cs](H:/WeatherPlanner/src/WeatherPlanner.Core/Interfaces/ISchedulerService.cs)
- [SchedulerController.cs](H:/WeatherPlanner/src/WeatherPlanner.Api/Controllers/SchedulerController.cs)
- [SchedulerListPage.tsx](H:/weatherplanner.frontend/src/pages/SchedulerListPage.tsx)
- [SchedulerTaskDetailPage.tsx](H:/weatherplanner.frontend/src/pages/SchedulerTaskDetailPage.tsx)

#### 4. Frontend Productization

- 详情页调度编辑已从 raw cron 推进到人类友好表单
- 调度摘要已支持中英文本地化
- 列表页、详情页、任务卡片、artifact bundle 阅读层已经开始收敛共享 copy
- 任务模式前端已经不只是“能管理”，也开始从工程态走向产品态

关键文件：

- [schedulerDisplay.ts](H:/weatherplanner.frontend/src/utils/schedulerDisplay.ts)
- [schedulerTaskCopy.ts](H:/weatherplanner.frontend/src/utils/schedulerTaskCopy.ts)
- [schedulerCardCopy.ts](H:/weatherplanner.frontend/src/utils/schedulerCardCopy.ts)
- [artifactBundleCopy.ts](H:/weatherplanner.frontend/src/utils/artifactBundleCopy.ts)

### Regression Coverage Added

当前已经有专项回归护栏覆盖：

- 持久化与恢复
- 自然语言建任务
- 更新任务 API
- 任务详情页编辑
- 列表页/详情页 pause-resume-delete
- 调度摘要本地化
- 任务卡片共享 copy
- artifact bundle 共享 copy

代表性测试：

- [SchedulerServiceTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/SchedulerServiceTests.cs)
- [SchedulerApiTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/SchedulerApiTests.cs)
- [ChatServiceTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/ChatServiceTests.cs)
- [SchedulerListPage.regression.test.tsx](H:/weatherplanner.frontend/src/pages/SchedulerListPage.regression.test.tsx)
- [SchedulerTaskDetailPage.regression.test.tsx](H:/weatherplanner.frontend/src/pages/SchedulerTaskDetailPage.regression.test.tsx)
- [cards.regression.test.tsx](H:/weatherplanner.frontend/src/components/cards.regression.test.tsx)
- [ArtifactBundleExplorer.regression.test.tsx](H:/weatherplanner.frontend/src/components/ArtifactBundleExplorer.regression.test.tsx)

### Remaining Mainline Work

还没有收口完成的主线内容主要有：

#### A. Persistence Hardening

- 执行记录与索引策略继续完善
- 持久化从 `V1` 走向更稳的正式方案
- 恢复后的状态校验与异常修复策略补强

#### B. Execution Semantics

- 相对时间任务语义还需要集中定稿
- workflow、单位偏好、交付偏好如何随任务保存，还需要成文化并继续固化到代码

#### C. Failure Handling And Observability

- 自动重试策略还没做
- 最近失败原因的统一归纳还不完整
- 任务详情页对成功/失败视角的承接还可继续增强

#### D. Lifecycle Completion

- 复制任务
- 从历史执行反向沉淀新任务
- 更完整的编辑体验

#### E. Frontend Final Cleanup

- 剩余共享阅读层继续收口
- 任务模式周边局部 copy 继续去工程味
- 任务模式阅读与管理体验继续双语统一

### Recommended Next Priority

下一优先级建议保持不变：

1. 继续做任务持久化加固
2. 继续做任务执行语义定稿
3. 再补失败处理与观测
4. 最后补复制任务与更完整的任务管理体验
### Frontend Read-Layer Cleanup Update

- Continued the task-mode frontend cleanup by extracting shared execution-workspace copy for visualization lanes and execution detail reading guidance.
- `VisualizationSection`, `ArtifactVisualizationPanel`, and `ExecutionDetailPage` now consume the same copy source instead of keeping inline reading-layer strings scattered across components.
- Added regression coverage so bundle visualization empty states and execution detail reading guidance stay locked during the remaining task-mode cleanup passes.

### Frontend Read-Layer Cleanup Update - Follow-up

- Extended the same shared execution-workspace copy layer into execution-focused cards and task-detail execution rails.
- `LatestExecutionCard`, `ExecutionRecordDetailCard`, `FailureSuggestionCard`, `UnsupportedChartNoticeCard`, `FocusedExecutionWorkspace`, and the task-detail latest/history execution side blocks now read from the same execution copy source.
- This keeps execution-detail reading labels, recovery messaging, unsupported-chart guidance, and latest/history execution rail copy aligned before the next cleanup pass moves on to remaining task-mode surfaces.

### Frontend Read-Layer Cleanup Update - History Hub

- Carried the shared execution-workspace copy layer into the task-history execution workspace inside `HistoryHubPage`.
- The history execution list title, open-execution action, and the execution-detail / bundle-detail context handoff copy now come from the same execution copy helper instead of staying local to the history page.
- This further reduces per-page wording drift across scheduler detail, execution detail, and history-driven execution review flows.

### Frontend Read-Layer Cleanup Update - Conversation History

- Extended the same shared history-reading copy approach into the conversation-history workspace inside `HistoryHubPage`.
- Selected-turn reading labels, clarification state copy, bundle handoff copy, and the bundle-detail context emitted from conversation history now come from shared helpers instead of staying local to the page.
- This keeps conversation-history review and task-history review moving toward the same reusable reading-layer model.

### Lifecycle Completion Update - Duplicate Task

- Added end-to-end duplicate-task support as the next lifecycle-completion step instead of continuing fragmented front-end polish only.
- Backend now exposes `POST /api/scheduler/{id}/duplicate`, and the duplicate is created from the same workflow / cron / default-params payload but starts paused so the user can review it before enabling a second live schedule.
- Frontend scheduler list and scheduler task detail now both surface duplicate actions, reusing the shared scheduler task copy layer and handing the user straight into the duplicated task detail flow.

### Lifecycle Completion Update - Create Task From History

- Extended the same lifecycle-completion mainline into `HistoryHubPage` so history review can now reverse-create a new task draft instead of stopping at read-only inspection.
- Conversation history can create a paused task draft from the selected user turn, while task history can create a paused task draft from the selected historical execution using the existing workflow query / workflow definition payload.
- The generated task opens directly in task detail for immediate editing, keeping the current bridge lightweight but real until a richer create-task form lands later in the mainline.

### Lifecycle Completion Update - History Draft Editor

- Tightened the same history-to-task bridge by adding a lightweight draft editor directly inside `HistoryHubPage` before the new paused task is created.
- Users can now adjust the draft name and schedule shape in place, with shared schedule-mode reading helpers driving the time / weekday / custom-cron edit flow instead of hard-coding one default create path.
- This keeps the lifecycle bridge lightweight while moving it closer to a real create-task experience, so history-driven task creation no longer forces the user to accept a fixed name and cron before landing in task detail.

### Frontend Form Convergence Update - Scheduler Draft Form

- Pulled the repeated task-name / schedule / cron editing shell into a shared `SchedulerDraftForm` component instead of keeping separate edit UIs in history-driven draft creation and scheduler task detail.
- `HistoryHubPage` and `SchedulerTaskDetailPage` now read through the same schedule form body, so future lifecycle entry points such as duplicate-task refinement or chat-to-task creation can reuse one consistent draft-editing layer.
- This keeps the task-mode mainline moving toward a single creation-and-editing surface instead of adding more parallel front-end forms as lifecycle coverage expands.

### Lifecycle Completion Update - Duplicate Refinement

- Moved task-detail duplication forward from an immediate copy action into a refinement-first flow backed by the shared `SchedulerDraftForm`.
- Users can now open duplicate mode from `SchedulerTaskDetailPage`, adjust the duplicate name / schedule / workflow query first, and then create a paused duplicate draft instead of accepting an unreviewed copy immediately.
- This brings duplicate-task behavior closer to the same lifecycle surface already used by history-to-task creation and inline task editing, reducing one more parallel workflow branch in task mode.

### Lifecycle Completion Update - List Duplicate Handoff

- Extended the same duplicate-refinement lifecycle from task detail into the scheduler list, so the list-page duplicate action now hands the user into task detail with duplicate mode pre-opened instead of creating a copy immediately.
- `App` now carries the initial task-detail editor intent, allowing list-driven duplication to land on the same shared draft form and lifecycle surface already used inside task detail.
- This removes another split duplication path and keeps list entry, detail entry, and history-driven task creation converging toward one consistent creation-and-editing workflow.

### Lifecycle Completion Update - Conversation Draft Handoff

- Extended the same shared task-draft lifecycle into `ConversationPage` instead of adding another conversation-only inline editor.
- Completed conversation turns that already carry delivery-oriented results can now open a shared task draft handoff, and `App` routes that handoff into `SchedulerTaskDetailPage` running in a new create-mode surface backed by the existing `SchedulerDraftForm`.
- This means conversation-derived task creation now lands on the same refinement-first surface already used by duplicate refinement, while keeping the created task paused by default after submission so the user can review it before activation.
Progress Snapshot - 2026-04-23
- Mainline safeguard: fixed the scheduler handoff path so current-result scheduling follow-ups no longer persist the scheduling prompt itself as `WorkflowQuery`.
- Frontend mainline alignment: the `schedule_current_result` delivery action in conversation now routes into the shared task draft flow instead of drafting a natural-language scheduling prompt first.
- Regression coverage: added backend coverage for current-result scheduling follow-ups and frontend coverage for deliveryDecision schedule handoff into the shared draft lifecycle.
