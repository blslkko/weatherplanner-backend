# WeatherPlanner 历史查询与交付决策体系验收清单

## Goal

## Stage 2 Structured Acceptance Addendum

This addendum extends the original checklist with the structured delivery-decision contract that is now part of the mainline.

## F. Structured Action Contract

### F1. Suggested actions are returned as structured descriptors

Pass criteria:

- `DeliveryDecision` includes `suggestedActions`
- each action includes stable fields for `key`, `mode`, `priority`, `section`, `labelKind`, and `promptKind`
- frontend renders suggested actions from descriptor data instead of inferring them only from response text

### F2. Suggested action modes stay consistent with descriptors

Pass criteria:

- `suggestedActionModes[action.key]` matches `suggestedActions[action].mode`
- frontend prefers descriptor `mode` when deciding whether an action should run immediately or draft a follow-up

## G. Element-Aware Semantics

### G1. UV historical slice semantics

Pass criteria:

- the primary refinement action is `slice_by_time`
- `preferredSliceTime` is `12:00`
- label and prompt both resolve to the UV-specific slice semantics
- when `mode = run`, the action executes as a one-click follow-up

### G2. Precipitation totals semantics

Pass criteria:

- precipitation historical aggregation actions use totals semantics rather than averages
- daily totals and weekly totals are distinguishable in descriptor metadata
- frontend action labels and follow-up prompts preserve totals wording

## H. Already-Processed Result Behavior

### H1. Existing slice is not re-suggested

Pass criteria:

- if `fixed_time_slice` is already present in applied transformations, `slice_by_time` is not re-suggested as the next refinement action

### H2. Existing daily aggregation is not re-suggested

Pass criteria:

- if `aggregate_daily` is already present in applied transformations, `aggregate_daily` is not re-suggested
- a further refinement such as `aggregate_weekly` may still be suggested when appropriate

## I. Frontend Structured Consumption

### I1. Labels and prompts come from descriptors first

Pass criteria:

- frontend prefers `labelKind`, `promptKind`, `preferredSliceTime`, `aggregationSemantic`, and `exportGranularity`
- legacy text heuristics are only used when structured descriptors are absent

### I2. Run versus draft comes from backend first

Pass criteria:

- frontend prefers structured `mode`
- legacy autorun heuristics only apply to legacy responses without structured action metadata

## J. Presentation And Explanation Contract

### J1. Delivery card presentation is backend-led

Pass criteria:

- frontend prefers backend `presentation`
- frontend prefers backend `reasonDetail`
- frontend prefers backend `transformationDetails`
- frontend prefers backend `hintText` for the primary suggested action

## K. Unit Preference Acceptance

### K1. Explicit unit expressions resolve into structured preferences

Pass criteria:

- prompts such as `用米每秒表示`, `单位改成 km/h`, `改成m`, `单位用 km`, `改成 mmHg`, and `改成 in` resolve into `UnitPreferences`
- resolution works for both fresh weather queries and reusable follow-up weather contexts
- short-form unit prompts do not require the user to restate the full weather request

### K2. Unit preference persists across delivery surfaces

Pass criteria:

- summary text uses the resolved display unit
- metric-card labels and chart metadata use the same resolved display unit
- exported files include the converted values plus matching `*_unit` columns
- follow-up `继续作图 / 导出数据 / 继续报告` keeps the current unit instead of falling back to the default

### K3. Unsupported conversions fail safely

Pass criteria:

- `%`-based elements and `uv_index` are not falsely treated as unit-convertible
- if the user asks for an unsupported conversion, the system explains that only formatting/localization applies instead of silently switching to another unit

### K4. Temperature-family metrics stay aligned

Pass criteria:

- when the user switches `temperature` to `F`, related fields such as `apparent_temperature`, `dew_point`, `heat_index`, and `wind_chill` follow the same unit by default
- export, chart, and summary stay consistent with the same temperature-family unit

这份清单用于人工验收当前“历史查询与交付决策体系”第一阶段。

当前验收目标不是：

- 所有历史问法都一次到位
- 所有动作都一键执行

而是确认下面这条主线已经成立：

`历史查询 -> 交付决策 -> 摘要优先/自动图表 -> 下一步建议动作 -> follow-up 处理`

## Preconditions

开始验收前，默认满足：

1. 后端服务已重启并运行最新代码
2. 前端持续对话页已运行最新代码
3. 后端自动化回归通过
4. 前端 `ConversationPage` / `App` 回归通过
5. 前端 `npm run lint` 通过

## A. 历史范围查询

### A1. 过去 1 个月

操作：

- 查询 `北京过去1个月的能见度`

通过标准：

- 请求成功
- 系统默认以摘要优先，不强制附图
- `Delivery decision` 区块可见
- 当前粒度仍可为小时级
- 推荐动作中包含：
  - `Create chart`
  - `Export data`
  - `Slice by time`
  - `Aggregate daily`

### A2. 过去 3 个月

操作：

- 查询 `北京过去3个月的气温`

通过标准：

- 请求成功
- 系统默认以摘要优先
- `effectiveGranularity` 为日级
- 已应用处理中能体现日级重采样
- 推荐动作中包含：
  - `Create chart`
  - `Export data`
  - `Slice by time`
  - `Aggregate weekly`
- 不应再推荐 `Aggregate daily`

### A3. 过去 6 个月

操作：

- 查询 `北京过去6个月的气温`

通过标准：

- 请求成功
- 系统默认以摘要优先
- 粒度为日级
- 已应用处理里有日级重采样
- 推荐动作和 3 个月场景保持一致

### A4. 过去 1 年

操作：

- 查询 `北京过去1年的降水`

通过标准：

- 请求成功
- 默认摘要优先
- 粒度为周级
- 已应用处理包含周级聚合
- 推荐动作至少包含：
  - `Create chart`
  - `Export data`
- 不应再提示：
  - `Slice by time`
  - `Aggregate weekly`

## B. 显式处理需求

### B1. 固定时刻抽取

操作：

- 查询一个历史结果
- 再点击 `Slice by time`

通过标准：

- 不只是填草稿，而是直接发起 follow-up
- 返回新的 assistant 回合
- 输入框保持清空

### B2. 按日聚合

操作：

- 查询一个小时级长范围历史结果
- 点击 `Aggregate daily`

通过标准：

- 直接发起 follow-up
- 返回新的 assistant 回合
- 新结果的粒度应比原结果更粗

### B3. 按周聚合

操作：

- 查询一个日级长范围历史结果
- 点击 `Aggregate weekly`

通过标准：

- 直接发起 follow-up
- 返回新的 assistant 回合
- 新结果更适合阅读长期趋势

## C. 交付决策表现

### C1. 摘要优先 vs 可直接附图

操作：

- 各测一个小范围历史查询和一个大范围历史查询

通过标准：

- 小范围结果可以直接附图
- 大范围结果默认摘要优先
- 两种状态在 `Delivery decision` 卡中有明确区分

### C2. 当前交付方式说明

检查点：

- `Current delivery mode`
- `Result profile`
- `Applied transformations`

通过标准：

- 用户能看懂为什么现在只给摘要
- 用户能看懂当前结果规模、粒度和点数
- 如果做过处理，能看到处理方式

### C3. 最推荐的下一步

检查点：

- `Recommended next step`

通过标准：

- 会有一个被系统优先推荐的动作
- 同时会有一条解释说明“为什么推荐这一步”

## D. 建议动作行为

### D1. 填草稿类动作

操作：

- 点击 `Create chart`

通过标准：

- 输入框中会自动填入上下文相关的 follow-up 草稿
- 不会直接发请求

### D2. 一键执行类动作

操作：

- 点击：
  - `Slice by time`
  - `Aggregate daily`
  - `Aggregate weekly`

通过标准：

- 会直接发起 follow-up
- 返回新的 assistant 回合
- 不会只是把 prompt 填进输入框

## E. 前后端一致性

### E1. 前端是否真的消费后端交付决策

检查点：

- 当前展示行为是否与 `deliveryDecision` 一致

通过标准：

- 后端说不自动图时，前端不会强行把结果当作自动图表结果来呈现
- 后端给出的建议动作，前端能稳定表现出来

### E2. 历史查询后的下一步链路是否连得上

通过标准：

- 前端建议动作触发的 follow-up 表达，后端能接住
- 不会因为语言或表达形式变化就掉回通用 planner 超时

## Sign-off Suggestion

如果下面这些都成立，可以认为“历史查询与交付决策体系第一阶段”已经通过验收：

1. 月/季/半年/年级别历史查询都有合理默认交付策略
2. 大范围默认摘要优先已成立
3. 固定时刻 / 日级 / 周级这几类处理已经接进连续对话主链
4. 前端已经消费 `deliveryDecision`
5. 推荐下一步动作不只是展示，而是已能真正帮助用户继续处理结果
