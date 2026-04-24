# WeatherPlanner 回归基线与自动化测试方案

## 当前基线判断

基于 2026-04-17 当前本地代码状态，项目应继续沿用现有实现往下推进，不适合重做前端第一版，也不适合重新规划整套可视化架构。
当前更合适的推进方式是：

- 先固定回归样例
- 再锁自动化测试
- 再做真实 API 回归
- 在此基础上进入前端第二阶段增强

## 已锁住的当前基线

### 后端能力基线

- 自然语言天气查询、历史天气查询
- 多城市对比分析
- 可视化输出 `visualizations`
- 结果交付结构 `delivery / execution / artifacts / artifactBundle / scheduledTaskSummary`
- 调度任务创建、`run-now`、执行记录、最近执行摘要
- 已支持图型：`line_chart / pie_chart / gauge_card / histogram_chart`
- 不支持图型时明确失败提示：`scatter / heatmap / boxplot / radar / bubble / map`
- 未来预报最多按 14 天处理，超限在规划阶段前置失败
- 地点解析已接入 `LocationCatalog`
- 找不到地点时失败或追问，不能默认北京
- 入口错码兜底已接入 `QueryTextSanitizer`
- 降水类查询的推荐图表已经不再默认退回温度趋势

### 后端真实 API 基线

- 固定脚本：`H:\WeatherPlanner\scripts\api-regression-baseline.ps1`
- 当前固定真实 API 样例数：`16`
- 当前真实 API 回归结果：`16/16` 通过
- 当前已覆盖：
  - 时间表达
  - 地点表达
  - 支持图型
  - 不支持图型
  - `needs_clarification`
  - scheduler 创建到 `run-now / detail / latest-execution` 链路
  - 唐山降水量、唐山温度、错码输入兜底

### 前端联调基线

- 前端已接入最小 `Vitest + React Testing Library + jsdom`
- 当前前端页面级回归：`30/30` 通过
- 当前已锁页面：
  - `ChatWorkbenchPage`
  - `SchedulerListPage`
  - `SchedulerTaskDetailPage`
  - `ArtifactBundleDetailPage`
  - `ExecutionDetailPage`

## 第一批固定回归样例

### A. 时间表达

| 编号 | 样例 | 目标 | 当前层级 |
| --- | --- | --- | --- |
| T1 | 查询北京昨天的天气情况 | `昨天 -> historical`，不误走 forecast | 后端单元 + 真实 API |
| T2 | 查询北京 4 月 17 日的天气，并生成报告 | 指定未来日期走 forecast | 后端单元 + 真实 API |
| T3 | 分析北京和上海温度相关性 | 缺失时间范围时进入 `needs_clarification` | 真实 API + 前端联调 |
| T4 | 分析北京 2025 年 1 月 3 日和 2026 年 9 月 8 日的天气情况，并生成报告 | 超 14 天口径前置失败 | 后端单元 + 真实 API |

### B. 地点表达

| 编号 | 样例 | 目标 | 当前层级 |
| --- | --- | --- | --- |
| L0 | 查询唐山未来一周降水量 | 锁住 `precipitation` 意图、唐山识别、推荐图不退回温度 | 后端单元 + 真实 API |
| L0b | 错码输入回放样例 | 锁住入口错码修复兜底 | 后端单元 + 真实 API |
| L0c | 查询唐山未来一周温度 | 锁住同城同时间范围下的 `temperature` 意图 | 真实 API |
| L0d | 查询唐山未来一周降水量，并生成图表 | 显式图表诉求下仍保持 `precipitation` 主指标 | 真实 API |
| L1 | 提供秦皇岛下周降水量的预测，并生成报告 | `秦皇岛 -> LocationCatalog` 命中 | 后端单元 + 真实 API |
| L2 | 提供秦皇岛机场下周降水量的预测，并生成报告 | `秦皇岛机场 -> 秦皇岛` 别名命中 | 后端单元 + 真实 API |
| L3 | 查询东经 119.07、北纬 39.67 这个位置明天的天气 | 中文经纬度识别成功 | 后端单元 + 真实 API |
| L4 | 找不到地点时失败或追问 | 禁止默认北京 | 后端单元 |

### C. 图表表达

| 编号 | 样例 | 目标 | 当前层级 |
| --- | --- | --- | --- |
| V1 | 提供秦皇岛的下周温度，并生成直方图 | `histogram_chart` 成功输出 | 真实 API + 前端联调 |
| V2 | 提供秦皇岛下周温度，并生成散点图 | 明确失败，不偷偷降级 | 真实 API + 前端联调 |
| V3 | 统计深圳上周累计降水并生成饼图 | `pie_chart` 成功输出 | 真实 API |
| V4 | 用仪表盘展示北京当前温度和风速 | `gauge_card` 成功输出 | 真实 API |

### D. 前后端交付链

| 编号 | 样例 | 目标 | 当前层级 |
| --- | --- | --- | --- |
| D1 | 聊天成功态 | `delivery / execution / visualizations / artifactBundle` 正常显示 | 后端测试 + 前端联调 |
| D2 | 聊天追问态 | `needs_clarification` 正常显示 | 后端测试 + 前端联调 |
| D3 | 调度创建 | `scheduledTaskSummary` 正常显示 | 后端测试 |
| D4 | `run-now` | 当前焦点切到本次执行结果 | 后端测试 + 前端联调 |
| D5 | 任务详情 | `latestExecution / recentExecutions` 可读 | 后端测试 + 前端联调 |
| D6 | 结果包详情 | 前端只消费后端 spec，不猜图表含义 | 前端联调 |

## 自动化测试分层

### 1. 后端单元回归

优先用 `dotnet test` 固化近期修好的关键点：

- `LocationCatalog`
  - 秦皇岛、秦皇岛机场别名命中
  - 未知地点失败，不默认北京
- `QueryTextSanitizer`
  - 错码文本可还原回正常天气查询
  - 只在修复后语义更强时替换，避免误伤正常输入
- `WeatherTaskRequestFactory`
  - `昨天`
  - 指定未来日期
  - 中文经纬度
- `WeatherApiDataSource.SupportsTimeRange`
  - 未来 14 天内可支持
  - 超过 14 天拒绝
  - 过去时间拒绝 forecast
- scheduler / delivery / chat 结构化交付

目标是先把解析、路由、结构化输出锁死，不依赖真实外部天气 API。

### 2. 后端真实 API 回归

固定通过本地 API 重放：

- `POST /api/chat`
- `GET /api/scheduler/list`
- `GET /api/scheduler/{id}`
- `GET /api/scheduler/{id}/latest-execution`
- `POST /api/scheduler/{id}/run-now`

固定产物输出到：

- `H:\WeatherPlanner\docs\demos\artifacts\api_regression_baseline`

重点断言稳定字段：

- `status`
- `error` 片段
- clarification 是否存在
- `visualizations[*].type`
- `requestedTask.target.city`
- `requestedTask.elements`
- `visualizations[*].spec.encoding.y`
- `delivery / execution / artifactBundle / scheduledTaskSummary`
- scheduler `recentExecutions / latestExecution`

避免断言易变字段：

- 全量自然语言长文本
- 随机 ID
- 时间戳
- 绝对导出文件名

### 3. 前端固定 payload 联调回归

前端测试直接消费后端固定 JSON，不重新拼接假数据。
当前测试文件：

- `src/App.regression.test.tsx`
- `src/components/FocusedExecutionWorkspace.regression.test.tsx`
- `src/components/UnsupportedChartNoticeCard.regression.test.tsx`
- `src/components/charts/HistogramChartRenderer.regression.test.tsx`
- `src/pages/ArtifactBundleDetailPage.regression.test.tsx`
- `src/pages/ChatWorkbenchPage.regression.test.tsx`
- `src/pages/ExecutionDetailPage.regression.test.tsx`
- `src/pages/SchedulerListPage.regression.test.tsx`
- `src/pages/SchedulerTaskDetailPage.regression.test.tsx`

当前目标不是上大而全的 E2E，而是先把主页面对固定 payload 的消费锁住。

## 当前前端固定样例映射

- 聊天成功态：`chat_chart_histogram_qhd.json`
- 聊天失败态：`chat_chart_scatter_qhd_unsupported.json`
- 聊天追问态：`chat_clarification_missing_time_range.json`
- scheduler 列表：`scheduler_list.json`
- scheduler 详情：`scheduler_task_detail.json`
- scheduler latest execution：`scheduler_latest_execution.json`
- scheduler run-now：`scheduler_run_now.json`

## 2026-04-17 Frontend Page Map

当前前端页面信息架构按下面这张图执行，不再把所有能力都强行拆成独立页：

- 正式主页面
  - `ChatWorkbenchPage`
  - `SchedulerListPage`
  - `SchedulerTaskDetailPage`
- 已拆出的独立详情页
  - `ArtifactBundleDetailPage`
  - `ExecutionDetailPage`
- 暂不独立建页
  - `会话/任务历史页`
  - `模板页(skills)`

### Current Entry Rules

- 聊天页可以打开结果包详情页。
- 调度任务列表页只负责进入任务详情页，不直接承载单次执行深阅读。
- 调度任务详情页仍然是任务上下文中心：
  - 可以打开结果包 explorer
  - 可以提升到结果包独立详情页
  - 可以把当前焦点执行提升到执行详情页
  - 可以从历史记录直接打开某次执行详情页
- 执行详情页继续复用任务详情页里的执行内容工作区，并且可以继续打开结果包详情页。
- 结果包详情页当前作为稳定独立对象保留，承载 bundle metadata / artifacts / visualization handoff。

### Current Frontend Regression Baseline

- 前端页面级回归当前为 `30/30` 通过。
- 已锁住的关键跨页链路包括：
  - `任务详情 -> 结果包详情`
  - `任务详情 -> 执行详情`
  - `任务详情 -> 执行详情 -> 结果包详情 -> 返回执行详情`
- `npm run lint` 当前通过。

### Current Implementation Boundary

- 不新增 dashboard / settings / global chart 页。
- 不改后端 `delivery / execution / artifacts / artifactBundle / visualizations / scheduledTaskSummary` 结构。
- 图表仍只消费后端 `visualizations` spec，不新增前端语义推断层。

### Recommended Next Step

- 下一步优先继续做文档与验收收口，而不是继续扩页面数。
- 如果继续新增页面能力，优先顺序仍然是：
  1. 先增强现有 5 页体验
  2. 再看是否需要把历史浏览提炼成独立页
  3. `skills` 继续后置
