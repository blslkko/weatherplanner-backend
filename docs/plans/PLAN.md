# WeatherPlanner

## 项目定位

`WeatherPlanner` 不是一个以表单参数为主入口的传统天气查询 API 产品。
它的核心定位是一个“自然语言驱动的专业气象服务插件与工作流系统”。

系统的主入口是自然语言请求，核心执行机制是：

- `Skills` 提供任务参考与能力组织
- `Planner` 负责理解请求并拆解步骤
- `Plugins` 负责执行天气查询、导出、提醒、报告等动作
- `Scheduler` 负责把成熟流程转成可复用、可定时执行的工作流

内部仍然需要结构化气象任务模型，但它属于 `Planner -> Plugin` 的执行契约，不是产品主入口。

## 核心目标

`WeatherPlanner` 的目标是支持用户通过自然语言完成复杂的气象服务任务，而不只是“查一次天气”。重点能力包括：

- 单步天气查询，包括实时、预报、历史和小时级结果
- 多城市、多时间范围、多要素的组合查询
- 查询结果导出为文件
- 对天气数据进行对比、分析和报告生成
- 将成熟任务保存为可重复执行的工作流
- 通过调度器按固定周期自动执行工作流
- 支持用户自定义 `Skills`，并与内置 `Skills` 协同工作

## 与 WeatherKernelPlugin 的关系

`WeatherPlanner` 基于 [H:\WeatherKernelPlugin](H:/WeatherKernelPlugin) 演进而来，但方向上有明确调整：

- 保留并迁移天气数据源、插件能力、配置体系、调度基础设施等可复用部分
- 去掉以 `Intent` 为核心的旧组织方式，改为 `Skills + Planning + Plugins + Scheduler`
- 强化自然语言驱动、多步骤工作流和结构化执行结果，而不是继续扩展旧式意图路由

当前已经落到本仓库中的复用方向主要包括：

- 天气数据源配置与路由
- `WeatherPlugin`、`ExportPlugin`、`AlertPlugin`、`ReportPlugin`
- `WeatherAPI` 中 `Open-Meteo` 接入
- LLM 配置与运行链路整合

## 当前已完成能力

基于当前代码状态，`WeatherPlanner` 已具备以下基础：

- `skills/` 目录、`SkillLoader` 和基础 Skill 组织
- `Planner` 驱动的天气步骤生成与执行
- `WeatherAPI / Open-Meteo` 的配置驱动接入与 failover
- 小时级天气结果
- 城市输入与经纬度输入
- 部分复杂时间范围解析
- 导出、提醒、调度器的基础框架
- 结构化天气结果中的范围、覆盖和元数据
- workflow 模板能力
  - 创建模板
  - 更新模板
  - 渲染模板
  - 从任务沉淀模板
  - 用模板创建调度任务
  - 内置示例模板
  - 模板参数默认值与缺失校验
- 调度任务能力
  - 创建 workflow 定时任务
  - 立即执行任务 `run-now`
  - 将执行结果写入 JSON 文件

## 下一阶段建设重点

下一阶段的核心不是继续堆更多零散查询参数，而是把系统朝“自然语言气象工作流平台”推进。优先顺序如下：

1. 继续统一内部气象任务模型 `WeatherTaskRequest`
2. 继续收紧 `WeatherPlugin` 输入输出契约
3. 提升 `Planner` 对多目标、多时间、多步骤任务的拆解稳定性
4. 强化对比、分析、报告类 Skill 和插件能力
5. 继续完善工作流模板体系与调度闭环
6. 补充更完整的产品级文档、示例和演示入口

复杂任务的目标形态包括：

“先帮我查询北京明天天气，再查一下后天上海天气，再查一下大后天深圳天气，把这些数据导出到一个文件，再对比一下这三个城市近一周温度的变化，形成一份报告给我，以后每周一都这样做一次。”

这类任务不应被视为“很多次普通天气 API 调用”，而应被视为“一个由多个 Skill 和多个结构化天气步骤组成的工作流”。

## 文档索引

- 总览文档：[H:\WeatherPlanner\docs\plans\PLAN.md](H:/WeatherPlanner/docs/plans/PLAN.md)
- 详细架构设计：[H:\WeatherPlanner\docs\architecture\natural-language-weather-workflow-architecture.md](H:/WeatherPlanner/docs/architecture/natural-language-weather-workflow-architecture.md)
- API 端到端演示：[H:\WeatherPlanner\docs\demos\api-e2e-demo.md](H:/WeatherPlanner/docs/demos/api-e2e-demo.md)

推荐阅读顺序：

1. 先读本文档，了解项目定位、目标和路线
2. 再读详细架构设计，理解复杂案例、Skill/Workflow 关系和 `WeatherTaskRequest`
3. 最后读 API 演示文档，按真实请求链路复现 workflow 创建与执行
## Task Mode Entry

- [task-mode-mainline-plan.md](H:/WeatherPlanner/docs/plans/task-mode-mainline-plan.md)
  - 统一收口任务模式当前状态、文档覆盖、缺口、实施顺序与专项验收范围
## Current Mainline Navigation

As of `2026-04-22`, the project is being pushed forward on two mainlines instead of scattered bug-by-bug cleanup:

1. History query and delivery decision system
   - Current progress is roughly `85%~90%`.
   - Primary entry: [history-query-delivery-stage-summary.md](H:/WeatherPlanner/docs/plans/history-query-delivery-stage-summary.md)
   - Use this document when the work is about capability matrix, time-series processing, `DeliveryDecision`, units, chart/export/report handoff, or legacy fallback compression.

2. Task mode system
   - Current progress is roughly `70%`.
   - Primary entry: [task-mode-mainline-plan.md](H:/WeatherPlanner/docs/plans/task-mode-mainline-plan.md)
   - Use this document when the work is about task creation, execution, recovery, editing, lifecycle management, natural-language scheduling, or task-mode frontend reading surfaces.

Recommended navigation order for the current stage:

1. Read this `PLAN.md` for high-level positioning.
2. Jump into the relevant mainline entry above instead of reopening old fragmented threads.
3. Prefer continuing the active mainline milestones already tracked in the stage-summary documents.

Current short-term priority:

1. Keep finishing task-mode frontend/read-layer cleanup and task-mode system closure.
2. Continue history-query mainline only through the agreed sequence: unit hardening, export productization, single-point delivery refinement, and legacy fallback cleanup.
