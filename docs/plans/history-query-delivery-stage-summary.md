# WeatherPlanner 历史查询与交付决策体系阶段总结

## Summary

## 2026-04-19 Stage 2 Continuation Notes

### Default Unit Matrix

The unit system now follows one canonical/default policy across query summaries, metric cards, chart metadata, export files, and follow-up delivery actions.

| Element | Default unit | Supported display units | Suggested switching guidance |
| --- | --- | --- | --- |
| `temperature` | `C` | `C`, `F` | Switch when the user explicitly asks for Fahrenheit or wants US-style display. |
| `apparent_temperature` | `C` | `C`, `F` | Keep aligned with `temperature`; switch together by default. |
| `dew_point` | `C` | `C`, `F` | Keep aligned with `temperature`; useful in aviation / comfort analysis follow-ups. |
| `heat_index` | `C` | `C`, `F` | Keep aligned with `temperature`; useful in heat-risk summaries. |
| `wind_chill` | `C` | `C`, `F` | Keep aligned with `temperature`; useful in cold-weather summaries. |
| `wind_speed` | `m/s` | `m/s`, `km/h`, `mph`, `kt` | Default stays metric/SI-like; suggest `km/h` for public-facing weather reading, `mph` for US requests, `kt` for aviation/marine contexts. |
| `wind_gust` | `m/s` | `m/s`, `km/h`, `mph`, `kt` | Follow the same unit as `wind_speed`. |
| `pressure` | `hPa` | `hPa`, `kPa`, `mmHg` | Default stays `hPa`; suggest `mmHg` only when the user explicitly asks for medical / household familiar units. |
| `precipitation` | `mm` | `mm`, `cm`, `in` | Default stays `mm`; suggest `in` only for explicit imperial requests. |
| `evapotranspiration` | `mm` | `mm`, `cm`, `in` | Follow the same unit family as `precipitation`. |
| `visibility` | `m` | `m`, `km`, `mi` | Default stays `m` for system consistency; suggest `km` for user-friendly summary display on long-range visibility queries. |
| `humidity` | `%` | `%` | No unit conversion; only formatting/localization applies. |
| `cloud_cover` | `%` | `%` | No unit conversion; only formatting/localization applies. |
| `precipitation_probability` | `%` | `%` | No unit conversion; only formatting/localization applies. |
| `chance_of_snow` | `%` | `%` | No unit conversion; only formatting/localization applies. |
| `uv_index` | `index` | `index` | No unit conversion; only formatting/localization applies. |

### Unit Handling Notes

- Canonical internal storage and default display are no longer allowed to drift with source-specific defaults.
- Summary text, metric-card labels, chart metadata, and exported `*_unit` columns should all reflect the same resolved display unit.
- Follow-up requests such as `改成m`, `单位用 km`, `用米每秒表示`, `改成 mmHg`, and `改成 in` should be resolved into structured `UnitPreferences` instead of text-only prompt behavior.
- CSV headers stay stable English `snake_case`; localized Chinese wording belongs in UI labels, delivery cards, previews, and summaries rather than the default file contract.

### Product Acceptance Unit Matrix

This matrix is intended for product walkthroughs and manual acceptance, not only for implementation reference.

| User expression example | Expected resolved unit preference | Delivery surfaces that must follow the preference | Suggested product behavior |
| --- | --- | --- | --- |
| `明天中午北京风速多少，用米每秒表示` | `wind_speed -> m/s` | summary, metric card, chart tooltip, export file, follow-up chart/export/report | no clarification; treat as a single-point weather query |
| `查询上海明日10时风速，单位改成 km/h` | `wind_speed -> km/h` | summary, metric card, chart tooltip, export file, follow-up chart/export/report | no clarification; preserve the requested unit through the whole delivery chain |
| `把刚才这份风速结果换成 mph` | `wind_speed -> mph` | rebuilt current-result view, metric card/chart, export file, later follow-ups | no clarification when latest weather context exists |
| `查询后天18时广州能见度，改成 km` | `visibility -> km` | summary, metric card, export file, follow-up chart/export/report | no clarification; use the explicit short-form unit request |
| `改成m` when the latest result is visibility in `km` | `visibility -> m` | rebuilt current-result view, summary, metric card, export file | no clarification when the latest weather context is reusable |
| `查询明天气压，单位用 mmHg` | `pressure -> mmHg` | summary, metric card, export file, follow-up chart/export/report | no clarification; short unit phrases should still resolve cleanly |
| `把刚才这份降水结果改成 in` | `precipitation -> in` | rebuilt current-result view, chart/export/report, exported `*_unit` columns | no clarification when latest weather context exists |
| `把刚才这份温度结果改成华氏度` | `temperature family -> F` | summary, chart, export file, follow-up report/export | temperature-family metrics should stay aligned by default |

### Unit Acceptance Rules

- If the user explicitly requests a display unit, the system should not silently fall back to the default unit on chart, export, or later follow-ups.
- Short-form prompts such as `改成m`, `单位用 km`, `改成 mmHg`, and `改成 in` are valid first-class unit expressions and should not require full natural-language restatement.
- When the latest successful weather result is reusable, a unit-only follow-up should rebuild the current result in the new unit rather than triggering a fresh weather plan.
- Elements with no supported conversion, such as `%`-based or `uv_index` readings, should keep their default unit and explain that only formatting/localization applies.
- CSV headers remain stable English field names, but every converted numeric column that requires unit context should have a matching `*_unit` column in the exported file.

### Stable Structured Delivery Contract

The historical-query and delivery-decision mainline now has a stable structured contract that both backend and frontend can consume.

`DeliveryDecision` now includes these structured fields in addition to the legacy summary strings:

- `suggestedActionModes`
- `suggestedActions`
- `presentation`
- `transformationDetails`
- `reasonDetail`

### Suggested Action Descriptor Model

Each entry in `suggestedActions` is now treated as the canonical next-step descriptor. The stable fields are:

- `key`
- `mode`
- `isPrimary`
- `priority`
- `section`
- `sectionTitle`
- `sectionTitleZh`
- `labelKind`
- `promptKind`
- `hintText`
- `hintTextZh`
- `elementCategory`
- `preferredSliceTime`
- `aggregationSemantic`
- `exportGranularity`

Backend strategy now follows one source of truth:

1. Select candidate next actions from historical-range, granularity, point-count, and processing-state facts.
2. Build structured action descriptors.
3. Derive `suggestedActionModes` from those descriptors instead of maintaining a second mode-specific rule path.

### Historical Semantics Now Locked In

The current structured action contract explicitly preserves these element-aware decisions:

- precipitation historical series prefer totals semantics for daily and weekly aggregation
- UV historical series prefer a fixed-time slice at `12:00`
- visibility, cloud cover, and humidity historical series prefer a fixed-time slice at `14:00`
- stable historical `daily`, `weekly`, and `fixed_time_slice` views can expose one-click export as `run`

The delivery strategy also now avoids re-suggesting the same processing step:

- a result that already applied `fixed_time_slice` should not re-suggest `slice_by_time`
- a result that already applied `aggregate_daily` should not re-suggest `aggregate_daily`

### Frontend Consumption Direction

`ConversationPage` now treats backend structured delivery metadata as the primary rendering source.

Preferred consumption order:

1. `suggestedActions`
2. `suggestedActionModes`
3. legacy frontend heuristics as compatibility fallback only

This means labels, prompts, hints, execution mode, grouping, reason text, presentation text, and applied transformation display now primarily come from backend delivery descriptors rather than response-text inference.

### Validation Snapshot

Latest validation snapshot for this stage continuation:

- backend targeted regression: `DeliveryResponseTests|ChatServiceTests` passed `60/60`
- frontend targeted regression: `ConversationPage.regression.test.tsx` passed `18/18`
- frontend lint: passed

Known non-blocking warnings remain unchanged:

- `OpenTelemetry.Api 1.10.0` vulnerability warning
- existing `CA1416` platform warnings

截至 2026-04-19，WeatherPlanner 在“历史查询与交付决策”这条主线上的第一阶段已经基本成型。

这一阶段的目标不是继续扩更多页面，而是先把下面几件基础能力接成一套统一体系：

1. 数据源能力有统一事实来源
2. 历史时间序列有通用处理层
3. 查询结果是否自动作图有统一交付决策
4. 前端能消费这套交付决策，而不是始终按固定方式展示
5. 历史长范围查询能给出合理的下一步动作，而不是一味塞满图表

当前这条主线已经从“后端能查到一些历史数据”推进到了“后端能判断怎么交付，前端也能把这种判断表达给用户”。

## What Is Now Stable

### 1. 数据源能力矩阵

系统现在已经有统一的数据源能力事实来源，而不是让：

- 能力回答维护一套支持列表
- 推荐图维护另一套支持列表
- 路由逻辑再维护第三套支持列表

当前能力矩阵已经能区分：

- `Forecast`
- `Historical`
- `RealTime`

并且支持按时间类型声明要素支持范围。

关键实现位置：

- `src/WeatherPlanner.Infrastructure/Services/WeatherCapabilityProvider.cs`
- `src/WeatherPlanner.Core/Interfaces/IWeatherCapabilityProvider.cs`
- `src/WeatherPlanner.Core/Models/SystemCapabilityModels.cs`
- `src/WeatherPlanner.Core/Models/WeatherDataSourceConfig.cs`

### 2. 通用时间序列处理层

系统已经不再把“固定时刻抽取 / 按日平均 / 按周平均”当成零散特例，而是有了统一的时间序列处理服务。

当前已稳定支持：

- `fixed_time_slice`
- `resample_daily`
- `resample_weekly`
- `aggregate_mean`
- `aggregate_max`
- `aggregate_min`
- `aggregate_sum`

这些处理能力已经可以被：

- 历史查询
- 长范围预报查询
- 后续作图/导出请求

复用。

关键实现位置：

- `src/WeatherPlanner.Infrastructure/Services/WeatherSeriesProcessingService.cs`

### 3. 统一交付决策层

系统现在已经能对查询结果做统一判断，而不是“查出来就默认作图”。

当前 `DeliveryDecision` 至少会给出：

- `resultSize`
- `effectiveGranularity`
- `autoVisualizationIncluded`
- `appliedTransformations`
- `suggestedNextActions`
- `pointCount`
- `reason`

当前已经锁住的规则包括：

- 小数据量允许默认附图
- 大数据量默认摘要优先
- 历史范围超过 90 天时，默认切到日级
- 历史范围超过 1 年时，默认摘要优先并切到周级
- 单点或不适合作趋势的结果，不强行给折线图

关键实现位置：

- `src/WeatherPlanner.Core/Models/DeliveryModels.cs`
- `src/WeatherPlanner.Infrastructure/Services/ResultDeliveryService.cs`

### 4. 显式处理需求已接入查询主链

用户明确提出的处理需求已经不只是“后端理论上能做”，而是可以直接进入查询链。

当前已接通的典型表达包括：

- `只取每天14时`
- `按日平均`
- `按周平均`

以及前端建议动作生成的英文 follow-up 表达，例如：

- `Please keep only the data at 14:00 each day...`
- `Please reorganize ... using daily averages.`
- `Please reorganize ... using weekly averages.`

这意味着后端不只是在处理中文直接问法，也已经能接住前端引导出的连续对话 follow-up。

关键实现位置：

- `src/WeatherPlanner.Core/Models/WeatherTaskRequest.cs`
- `src/WeatherPlanner.Infrastructure/Services/PlannerService.cs`

### 5. 历史范围交付策略已有主链回归

当前至少这几档历史范围已经有主链级别的交付决策回归锁住：

- `过去1个月`
- `过去3个月`
- `过去6个月`
- `过去1年`

它们不只是单测某个 helper，而是走了：

- `ChatService`
- `ResultDeliveryService`
- `DeliveryDecision`

这条完整主链。

关键测试位置：

- `tests/WeatherPlanner.Tests/ChatServiceTests.cs`
- `tests/WeatherPlanner.Tests/DeliveryResponseTests.cs`
- `tests/WeatherPlanner.Tests/WeatherSeriesProcessingServiceTests.cs`
- `tests/WeatherPlanner.Tests/PlannerServiceTests.cs`

### 6. 前端已经开始消费交付决策

持续对话页现在已经不再只是“把消息显示出来”，而是开始正式消费 `deliveryDecision`。

当前前端已具备：

- 交付决策卡片
- `summary-first` 与 `inline chart` 的展示区分
- 当前结果规模 / 粒度 / 点数展示
- 已应用处理展示
- 下一步建议动作展示

并且建议动作已经分层：

- `Create chart` 等保留为“填草稿”
- `Slice by time`
- `Aggregate daily`
- `Aggregate weekly`

这几种高频动作已升级为一键执行 follow-up。

关键实现位置：

- `H:/weatherplanner.frontend/src/pages/ConversationPage.tsx`
- `H:/weatherplanner.frontend/src/pages/ConversationPage.regression.test.tsx`

## Current Product Behavior

当前主线的默认产品策略可以概括为：

### 小数据量

- 默认允许附图
- 如果用户没提额外要求，也可以直接给结果 + 图

### 中大数据量

- 默认摘要优先
- 不强制自动作图
- 后端会给出：
  - 结果规模
  - 最终粒度
  - 已应用处理
  - 推荐下一步动作

### 显式要求作图/导出/聚合/切片

用户一旦明确提出：

- 作图
- 导出
- 按日平均
- 按周平均
- 只取每天固定时刻

系统就进入对应处理链，而不是继续停在默认摘要层。

## What Is Not Finished Yet

当前阶段还没有完全做完的部分主要有：

### 1. 更多历史语义入口

虽然核心处理层已经有了，但更多自然语言表达还可以继续补充，例如：

- 更复杂的固定时刻表达
- 更细的聚合问法
- 更长范围的历史查询口径

### 2. 前端动作还不是全部一键执行

当前只把高频动作升级成了直接 follow-up：

- `Slice by time`
- `Aggregate daily`
- `Aggregate weekly`

其余动作仍然是：

- 先填草稿
- 再由用户发送

这是一种刻意保守的阶段性策略，不是能力缺失。

### 3. 更多要素的专项交付还在持续收口

当前专项展示支持已经开始接：

- `pressure`
- `apparent_temperature`
- `visibility`
- `uv_index`
- `cloud_cover`

但仍需要继续沿着能力矩阵与交付决策统一收口，而不是再回到零散特例方式。

### 4. 文档体系还没形成完整索引

这一轮补的是阶段总结和验收清单，后续如果继续推进，适合再补一份：

- 面向实现者的“历史查询与交付决策设计说明”

## Recommended Next Step

当前最适合的下一步，不是继续零散修单个问句，而是继续沿这条主线推进：

1. 补更多历史查询与处理表达的自然语言入口
2. 决定是否把更多建议动作升级成一键执行
3. 继续把专项要素交付统一到能力矩阵与交付决策层里

如果需要做阶段性验收，建议按验收清单逐项过一遍，而不是只凭某个单独查询场景做判断。

## Progress Snapshot - 2026-04-22

### Current Stage

历史查询与交付决策体系已经从“主链搭起来”推进到“接近阶段可验收、持续补边界”的阶段。

当前整体判断：

- 完成度大约在 `85%~90%`
- 主链已经基本成型
- 剩下主要是单位体系、导出契约、单点交付策略和少量 legacy fallback 收口

### Completed In This Stage

#### 1. Unified Facts And Capability Layer

- 已形成统一数据源能力矩阵
- Forecast / Historical / RealTime 能力边界已经集中化
- 前后端已经不再各自猜测数据源能力

关键文件：

- [WeatherCapabilityProvider.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/WeatherCapabilityProvider.cs)
- [IWeatherCapabilityProvider.cs](H:/WeatherPlanner/src/WeatherPlanner.Core/Interfaces/IWeatherCapabilityProvider.cs)
- [SystemCapabilityModels.cs](H:/WeatherPlanner/src/WeatherPlanner.Core/Models/SystemCapabilityModels.cs)

#### 2. Time-Series Processing Layer

- 固定时刻切片、按日聚合、按周聚合已经接通统一处理层
- `mean / max / min / sum` 已支持
- 处理后的当前视图已经能继续作图、导出、报告
- 单时间点、固定时刻、相对小时 `N小时后` 已经接入执行链

关键文件：

- [WeatherSeriesProcessingService.cs](H:/WeatherPlanner/src/WeatherPlanner.DataSources/WeatherSeriesProcessingService.cs)
- [WeatherPlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/WeatherPlugin.cs)
- [PlannerService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/PlannerService.cs)
- [WeatherTaskRequest.cs](H:/WeatherPlanner/src/WeatherPlanner.Core/Models/WeatherTaskRequest.cs)

#### 3. Delivery Decision Mainline

- `DeliveryDecision` 已经不只返回 `resultSize / granularity / pointCount`
- 还会结构化返回：
  - `suggestedActions`
  - `mode`
  - `priority / section`
  - `labelKind / promptKind`
  - `hintText`
  - `presentation`
  - `transformationDetails`
  - `reasonDetail`
- `suggestedActionModes` 已与结构化动作同源

关键文件：

- [DeliveryModels.cs](H:/WeatherPlanner/src/WeatherPlanner.Core/Models/DeliveryModels.cs)
- [ResultDeliveryService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/ResultDeliveryService.cs)
- [ChatService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/ChatService.cs)

#### 4. Frontend Real Consumption

- 前端已经真实消费 `deliveryDecision`
- 高频建议动作已升级为按语义一键执行：
  - precipitation -> `Daily totals / Weekly totals`
  - uv -> `Slice at 12:00`
  - visibility / cloud_cover / humidity -> `Slice at 14:00`
- `Export data` 已进入“部分场景一键执行”
- 当前视图继续作图 / 导出 / 报告已基本接通

关键文件：

- [ConversationPage.tsx](H:/weatherplanner.frontend/src/pages/ConversationPage.tsx)
- [ConversationPage.regression.test.tsx](H:/weatherplanner.frontend/src/pages/ConversationPage.regression.test.tsx)

#### 5. Units And Single-Point Delivery V1

- 默认单位体系第一版已接通
- 单位偏好开始贯穿 summary / chart / export / follow-up
- `metric_card` 已成为单点结果的主交付样式之一
- 单点结果开始统一到更明确的时刻表达和交付语义

关键文件：

- [WeatherUnitConversionService.cs](H:/WeatherPlanner/src/WeatherPlanner.DataSources/WeatherUnitConversionService.cs)
- [ChartPlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/ChartPlugin.cs)
- [ExportPlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/ExportPlugin.cs)
- [MetricCardRenderer.tsx](H:/weatherplanner.frontend/src/components/charts/MetricCardRenderer.tsx)

### Regression Coverage Added

当前已经有专项回归护栏覆盖：

- 历史查询范围默认策略
- `DeliveryDecision` 结构化字段
- suggested actions 一键执行路径
- 当前视图继续作图 / 导出
- 单位偏好识别与贯穿
- 单时间点 / 固定时刻 / 相对小时
- 单点结果与 metric card

代表性测试：

- [DeliveryResponseTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/DeliveryResponseTests.cs)
- [ChatServiceTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/ChatServiceTests.cs)
- [PlannerServiceTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/PlannerServiceTests.cs)
- [WeatherTaskRequestFactoryTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/WeatherTaskRequestFactoryTests.cs)
- [WeatherSeriesProcessingServiceTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/WeatherSeriesProcessingServiceTests.cs)
- [ChartPluginTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/ChartPluginTests.cs)
- [ExportPluginTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/ExportPluginTests.cs)
- [ConversationPage.regression.test.tsx](H:/weatherplanner.frontend/src/pages/ConversationPage.regression.test.tsx)

### Remaining Mainline Work

还没有收口完成的主线内容主要有：

#### A. Unit System Hardening

- 把单位体系继续从第一版推进成完整闭环
- 覆盖更多要素和更多 follow-up 换算路径
- 把单位建议动作进一步纳入交付决策层

#### B. Export Productization

- 当前视图导出 schema 继续稳定化
- 连续型 / 累计型导出列继续统一
- 导出预览与最终文件契约继续收口

#### C. Single-Point Delivery Refinement

- 单点结果默认是否展开图表还可继续收紧
- `metric_card` 与其他单点交付策略边界继续明确
- 单点摘要和图表文案继续去模糊化

#### D. Legacy Fallback Cleanup

- 前端剩余兼容分支继续压薄
- 少量旧 heuristics 继续收成真正 legacy fallback

#### E. Documentation And Acceptance

- 两条主线的进度快照已开始补齐
- 后续还适合补更偏实现层的设计说明与手测脚本

### Recommended Next Priority

下一优先级建议保持不变：

1. 继续做单位体系加固
2. 继续做导出契约产品化
3. 再收紧单点交付策略
4. 最后继续压缩少量 legacy fallback
