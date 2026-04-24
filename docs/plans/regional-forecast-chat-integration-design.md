# WeatherPlanner 区域预报模块接入 Chat 主链设计

## Goal

在不推翻现有 `ChatController -> ChatService -> PlannerService -> Plugin -> DeliveryDecision` 主链的前提下，引入一套可替换 GRIB2 数据源的区域预报能力。

本设计聚焦：

- 区域预报，不先做历史观测区域能力
- 支持后续替换或新增不同 GRIB2 数据源
- 继续复用现有 chat 接口、持续对话、follow-up 和 deliveryDecision 体系
- 为未来历史区域能力预留统一接口

## Why A Local Design Doc

建议新建本地实体文档，而不是只留在聊天记录里，原因如下：

1. 这是新主线，不是历史查询主线里的一个小补丁。
2. 后续会跨越多个项目：
   - `WeatherPlanner.Core`
   - `WeatherPlanner.DataSources`
   - `WeatherPlanner.Infrastructure`
   - `WeatherPlanner.Plugins`
   - `weatherplanner.frontend`
3. 需要沉淀稳定术语：
   - region selector
   - grid forecast source
   - regional processing
   - regional delivery mode
4. 后续分阶段实现、验收、回归都需要统一参照物。

## Current Integration Baseline

当前聊天主链已经具备很好的接入基础：

- `ChatController` 只负责接收请求并转交 `ChatService`
- `ChatService` 负责：
  - intent gate
  - clarification
  - follow-up reuse
  - session memory
  - workflow execution
- `PlannerService` 负责把自然语言映射为执行步骤
- `Plugin` 负责执行具体查询/导出/作图能力
- `ResultDeliveryService` 负责统一交付决策和推荐动作

这意味着区域预报模块不需要新增一套对外 API，应该直接挂进现有 chat 主链。

## High-Level Architecture

建议新增一条并行于单点天气查询的区域主线：

`chat request -> regional intent/planning -> regional weather plugin -> grid data source -> regional processing -> delivery decision -> frontend consumption`

对应模块建议如下：

1. `RegionalWeatherTaskRequest`
2. `RegionSelector`
3. `IRegionalWeatherDataSource`
4. `IGridForecastDataSource`
5. `GridForecastRouter`
6. `RegionalProcessingService`
7. `RegionalWeatherPlugin`
8. `RegionalDeliveryDecision` 扩展到现有 `DeliveryDecision`
9. `LatestRegionalWeatherContextMemory`

## Data Source Strategy

### Design Principle

不要做成 ECMWF 专用实现，而是做成“GRIB2 区域预报数据源体系”。

也就是说：

- 第一实现可以是 `ECMWFGrib2DataSource`
- 但上层只依赖统一接口
- 后续可接：
  - ECMWF IFS
  - GFS
  - CMA
  - 其他本地离线 GRIB2 数据包

### New Interfaces

建议新增两层接口：

#### 1. Regional weather source abstraction

- `IRegionalWeatherDataSource`

职责：

- 声明支持的区域类型
- 声明支持的时间类型
- 声明支持的要素
- 对外返回统一的区域结果模型

#### 2. Grid forecast specialization

- `IGridForecastDataSource : IRegionalWeatherDataSource`

职责：

- 查询网格预报切片
- 返回格点集合或区域切片
- 屏蔽底层文件格式差异

### Request/Result Models

建议新增：

- `RegionalWeatherTaskRequest`
- `RegionalWeatherQueryRequest`
- `RegionalWeatherQueryResult`
- `RegionalGridSlice`
- `RegionalGridCell`
- `RegionalSeriesPoint`

核心思想：

- 单点天气结果是 `HourlyData / DailyData`
- 区域天气结果应包含：
  - 区域定义
  - 时间范围
  - 要素
  - 网格切片
  - 区域聚合统计
  - 可选的子区域聚合

## Region Model

区域对象建议统一抽象，不要把“行政区”写死在第一版实现里。

### RegionSelector

建议字段：

- `RegionType`
  - `administrative`
  - `region_pack`
  - `bbox`
  - `polygon`
- `Name`
- `AdminCode`
- `Geometry`
- `Members`
- `BoundingBox`
- `Center`
- `RadiusKm`

### First-Phase Supported Region Types

第一阶段只真正实现：

- `administrative`
- `region_pack`
- `bbox`

但模型里预留：

- `polygon`

这样以后接历史观测区域能力时，不需要推翻模型。

## GRIB2 Abstraction Layer

### Design Principle

不要把 ECMWF 的变量名、层次、步长规则直接泄露到业务层。

建议新增：

- `IGrib2InventoryReader`
- `IGrib2ValueExtractor`
- `IGrib2VariableMapper`

### Responsibilities

#### Inventory reader

负责：

- 扫描可用起报时间
- 扫描可用 lead hour
- 扫描可用文件
- 检查缺失/损坏文件

#### Value extractor

负责：

- 给定区域、时效、要素，从文件里提取格点值
- 输出统一的格点数据结构

#### Variable mapper

负责：

- 把不同 GRIB2 源的变量定义映射到内部标准要素

例如统一映射到：

- `temperature`
- `wind_speed`
- `wind_direction`
- `pressure`
- `precipitation`
- `cloud_cover`
- `humidity`

### ECMWF Open Data Implementation Notes

`ECMWFGrib2DataSource` 的第一实现需要以 ECMWF 官方 Open Data 文档为准：

- Dataset page:
  - https://www.ecmwf.int/en/forecasts/datasets/open-data
- Technical documentation:
  - https://confluence.ecmwf.int/display/DAC/ECMWF+open+data%3A+real-time+forecasts+from+IFS+and+AIFS

Phase 1 先固化以下约束：

- ECMWF Open Data 主要采用 `0.25°` 的 `GRIB2`
- 自 `2023-07` 起，Open Data 的 GRIB2 使用 `CCSDS compression`
- 每个 `.grib2` 文件通常存在对应的 `.index` sidecar
- `.index` 为 JSON Lines，可提供 `param`、`levtype`、`step`、`_offset`、`_length`
- inventory 层后续不能只依赖文件名，必须预留 `.index` 解析位

Phase 1 参数映射以 ECMWF 官方 shortName 为准，不使用非官方风字段假设。当前最关键的 shortName：

- `2t`
- `2d`
- `msl`
- `sp`
- `tp`
- `tprate`
- `tcc`
- `10u`
- `10v`

其中：

- `temperature -> 2t`
- `pressure -> msl`，并为 `sp` 保留扩展位
- `precipitation -> tp`，并为 `tprate` 保留扩展位
- `cloud_cover -> tcc`
- `wind_speed` / `wind_direction` 优先由 `10u + 10v` 推导

注意：在 ECMWF Open Data 场景中，不应把风速/风向设计成直接依赖虚构的 `10si` / `10wdir` 现成字段。

## Capability Configuration

延续现有能力矩阵和配置驱动思路，建议为区域 GRIB2 源引入配置对象：

- `Name`
- `Enabled`
- `PlanTier`
- `SupportedTimeTypes`
- `SupportedRegionTypes`
- `SupportedElements`
- `SupportedLeadHours`
- `RunCycles`
- `GridResolution`
- `VariableMapping`
- `FilePattern`
- `InventoryPattern`

例如：

- `ECMWF_GRIB2`
- `GFS_GRIB2`
- `CMA_GRIB2`

这样做的目标是：

- 更换 GRIB2 数据源时，优先改 config 和 mapper
- 不改 planner、chat 和 delivery 主链

Capability matrix should also expose regional forecast semantics, not only point-weather semantics:

- enabled regional sources
- supported region types
- supported regional elements by time type
- supported regional delivery modes
- current regional limitations for Phase 1

This allows system capability answers and future planner gating to stay configuration-driven.

Planner-side regional routing should consume the same capability snapshot:

- if regional forecast capability is disabled, `PlannerService` should return an explicit regional-capability failure instead of silently falling through
- if region type or requested regional elements are unsupported, `PlannerService` should stop before `RegionalWeatherPlugin`
- this keeps regional planning behavior aligned with the capability matrix and system capability answers

## Regional Processing Layer

区域处理层不要放在数据源内部，建议独立成服务：

- `IRegionalProcessingService`
- `RegionalProcessingService`

第一阶段建议支持的标准处理能力：

- `clip_region`
- `aggregate_region_mean`
- `aggregate_region_max`
- `aggregate_region_min`
- `rank_subregions`
- `extract_grid_snapshot`
- `build_regional_timeseries`

后续预留：

- `threshold_area_ratio`
- `polygon_clip`
- `subregion_compare`

### Phase 1 Geometry Catalog Note

Phase 1 can introduce a file-backed `IRegionGeometrySource` before polygon clipping is implemented:

- Prefer a `GeoJsonRegionGeometrySource` that reads region boundary files from a configured root path.
- In this phase, the source only resolves region identity, feature bbox, member list, and geometry metadata.
- The downstream GRIB2 pipeline still consumes a bbox window, so polygon-derived windows should be marked as approximate until `polygon_clip` is implemented.
- Existing catalog-based administrative and region-pack sources remain valid fallbacks when no geometry file is available.
- This keeps `Planner -> Plugin -> DeliveryDecision` unchanged while preparing a future precise geometry path.

## Chat Integration Design

### 1. ChatController

不建议新增区域专用 controller。

继续使用现有：

- `POST /api/chat`

区域预报仍然作为自然语言请求进入同一个聊天入口。

### 2. ChatService

`ChatService` 需要扩展，但不需要改整体结构。

建议新增：

- `TryBuildRegionalWeatherFollowUpPlan(...)`
- `LatestRegionalWeatherContextMemory`

区域 follow-up 需要支持：

- 继续作图
- 导出当前区域结果
- 改查别的要素
- 改成排行/摘要/区域趋势

### 3. PlannerService

建议新增一条规则分支：

- `TryBuildRegionalForecastPlan(...)`

识别的典型请求类型：

- 区域概况
- 行政区对比
- 区域时间序列
- 区域分布图

输出步骤应调用：

- `RegionalWeatherPlugin`

### 4. Plugin Layer

建议新增：

- `RegionalWeatherPlugin`

不建议把区域逻辑继续塞进现有 `WeatherPlugin`，因为：

- 单点时间序列与区域网格语义差别很大
- 处理链不同
- 后续可替换 GRIB2 数据源时会更难维护

## Delivery Decision Extension

区域预报必须继续走统一交付决策，而不是独立写死前端显示。

建议扩展 `DeliveryDecision` 的模式语义：

- `regional_summary_first`
- `regional_map_first`
- `regional_ranking_first`
- `regional_timeseries_first`

### First-Phase Delivery Defaults

- 区域概况查询：`summary_first`
- 行政区对比查询：`ranking_first`
- 区域趋势查询：`timeseries_first`
- 明确要求分布图时：`map_first`

### Suggested Actions

第一阶段建议动作可以包括：

- `view_ranking`
- `view_map`
- `export_grid`
- `export_summary`
- `switch_element`

## Frontend Integration Direction

前端应继续消费结构化交付决策，不建议单独写一套区域 heuristics。

建议：

- 在现有 `ConversationPage` 中复用 `deliveryDecision` 卡
- 扩展新的区域模式展示
- 新增区域结果组件：
  - 区域摘要卡
  - 排行表
  - 区域趋势图
  - 网格快照图

第一阶段不建议直接上复杂 GIS 交互。

## First-Phase MVP Scope

### In Scope

1. 区域预报概况
2. 行政区/区域包的子区域排行
3. 区域平均/最大/最小时间序列
4. 单时刻区域网格快照
5. 继续导出当前区域结果
6. 继续切换区域要素

### Out Of Scope

1. 历史观测区域能力
2. 任意 polygon 精确裁剪
3. 面积占比专题统计
4. 多模型融合
5. 复杂 GIS 动画与交互

## Project-Level Placement

建议新增或扩展位置：

### WeatherPlanner.Core

- `Models/RegionalWeatherTaskRequest.cs`
- `Models/RegionSelectorModels.cs`
- `Models/RegionalDeliveryModels.cs`
- `Interfaces/IRegionalWeatherDataSource.cs`
- `Interfaces/IGridForecastDataSource.cs`
- `Interfaces/IRegionalProcessingService.cs`

### WeatherPlanner.DataSources

- `GridForecastRouter.cs`
- `Grib2/`
  - `ECMWFGrib2DataSource.cs`
  - `IGrib2InventoryReader.cs`
  - `IGrib2ValueExtractor.cs`
  - `IGrib2VariableMapper.cs`

### WeatherPlanner.Infrastructure

- `Services/RegionalCapabilityProvider.cs`
- `Services/RegionalProcessingService.cs`
- `Services/PlannerService.cs` 扩展区域规则
- `Services/ChatService.cs` 扩展区域 follow-up memory/reuse
- `Services/ResultDeliveryService.cs` 扩展区域交付模式

### WeatherPlanner.Plugins

- `RegionalWeatherPlugin.cs`

### weatherplanner.frontend

- 新增区域结果渲染组件
- `ConversationPage.tsx` 扩展区域交付模式消费

## Testing Strategy

第一阶段建议至少补四类回归：

1. `PlannerServiceTests`
   - 区域请求能规划到 `RegionalWeatherPlugin`
2. `RegionalWeatherPluginTests`
   - 指定区域和要素能返回统一区域结果
3. `DeliveryResponseTests`
   - 区域结果能生成正确 `deliveryDecision`
4. `ConversationPage.regression.test.tsx`
   - 前端能正确消费区域交付模式

## Implementation Sequence

建议实现顺序：

1. 定义区域请求模型与接口
2. 做 ECMWF 第一个 GRIB2 数据源实现
3. 做区域处理层
4. 接入 `RegionalWeatherPlugin`
5. 扩展 `PlannerService`
6. 扩展 `ChatService` follow-up
7. 扩展 `ResultDeliveryService`
8. 前端消费区域交付模式

## Phase 1 Executable Breakdown

下面这部分用于把设计直接落成第一期可执行任务，不再停留在抽象层。

### Task Group A. Core model skeleton

目标：

- 建立区域预报的核心模型，但不立即绑定具体 ECMWF 实现

建议新增文件：

- `src/WeatherPlanner.Core/Models/RegionalWeatherTaskRequest.cs`
- `src/WeatherPlanner.Core/Models/RegionSelectorModels.cs`
- `src/WeatherPlanner.Core/Models/RegionalWeatherModels.cs`
- `src/WeatherPlanner.Core/Interfaces/IRegionalWeatherDataSource.cs`
- `src/WeatherPlanner.Core/Interfaces/IGridForecastDataSource.cs`
- `src/WeatherPlanner.Core/Interfaces/IRegionalProcessingService.cs`

第一批最小字段建议：

#### `RegionalWeatherTaskRequest`

- `Region`
- `TimeRange`
- `QueryMode`
- `Elements`
- `Processing`
- `Output`
- `UnitPreferences`

#### `RegionSelector`

- `RegionType`
- `Name`
- `AdminCode`
- `BoundingBox`
- `Members`

#### `RegionalWeatherQueryResult`

- `Success`
- `SourceName`
- `Region`
- `TimeType`
- `StartTime`
- `EndTime`
- `RequestedElements`
- `ReturnedElements`
- `GridSlices`
- `RegionalSeries`
- `RegionalSummary`

### Task Group B. GRIB2 source abstraction

目标：

- 让第一版 ECMWF 能跑，但不把系统锁死在 ECMWF 专属命名上

建议新增目录：

- `src/WeatherPlanner.DataSources/Grib2/`

建议新增文件：

- `ECMWFGrib2DataSource.cs`
- `Grib2InventoryModels.cs`
- `IGrib2InventoryReader.cs`
- `IGrib2ValueExtractor.cs`
- `IGrib2VariableMapper.cs`

第一期最小支持要素建议：

- `temperature`
- `wind_speed`
- `wind_direction`
- `pressure`
- `precipitation`
- `cloud_cover`

原因：

- 这些要素最适合支撑区域预报 MVP
- 也最容易跟现有 deliveryDecision 和前端语义对齐

第一期不建议一开始就接：

- `humidity`
- `visibility`
- `uv_index`
- 更高空层或多层变量

不是不能做，而是第一版更需要先打通主链。

Task Group B implementation constraints:

- `ECMWFGrib2VariableMapper` 以 ECMWF 官方 Open Data shortName 为主映射来源
- `wind_speed` / `wind_direction` 的第一实现优先从 `10u`、`10v` 派生
- `FileSystemGrib2InventoryReader` 先支持本地目录扫描，但接口层要预留 `.index` sidecar 解析
- `IGrib2ValueExtractor` 后续优先支持按 `param + levtype + step` 精确提取
- 对 `oper` / `scda` 等 ECMWF Open Data 文件命名与时效规则保持兼容
- 具体可用步长以 inventory 实扫结果为准，不在 planner / plugin 层硬编码“文件必然存在”

### Task Group C. Regional processing service

目标：

- 先把“区域结果如何统计”从数据源读取中剥离出来

建议新增文件：

- `src/WeatherPlanner.Infrastructure/Services/RegionalProcessingService.cs`

第一期应支持的方法：

- `BuildRegionalOverview(...)`
- `BuildRegionalTimeSeries(...)`
- `BuildSubregionRanking(...)`
- `BuildGridSnapshot(...)`

第一期暂不要求：

- polygon 精确裁剪
- 区域面积占比
- 动态插值

### Task Group D. Planner integration

目标：

- 让自然语言能够规划到区域预报插件

建议扩展：

- `src/WeatherPlanner.Infrastructure/Services/PlannerService.cs`

建议新增方法：

- `TryBuildRegionalForecastPlan(...)`
- `ExtractRegionalForecastParameters(...)`

第一期先识别的语义类型：

1. 区域概况
   - 例：`查询明天华北地区降水情况`
2. 行政区对比
   - 例：`比较上海各区明天中午温度`
3. 区域时间序列
   - 例：`未来7天长三角平均温度变化`
4. 单时刻区域分布
   - 例：`画出后天18时广东风速分布`

### Task Group E. Plugin integration

目标：

- 在执行层引入区域预报插件，但不污染现有单点 WeatherPlugin

建议新增文件：

- `src/WeatherPlanner.Plugins/RegionalWeatherPlugin.cs`

插件职责：

- 接收 `RegionalWeatherTaskRequest`
- 调用 grid source/router
- 调用 regional processing
- 返回统一区域结果

建议不要让这个插件承担：

- 前端文案拼接
- 复杂 delivery 决策
- 多轮 follow-up 判断

这些仍然应该留在现有主链相应层。

### Task Group F. Chat follow-up memory

目标：

- 让区域结果也能像当前单点天气结果一样连续追问

建议扩展：

- `src/WeatherPlanner.Core/Models/ChatSession.cs`
- `src/WeatherPlanner.Infrastructure/Services/ChatService.cs`

建议新增：

- `LatestRegionalWeatherContextMemory`
- `TryBuildRegionalWeatherFollowUpPlan(...)`
- `CreateRegionalContextTask(...)`

第一期 follow-up 先支持：

- `继续作图`
- `导出数据`
- `改查另一个要素`
- `切换成排行`
- `切换成趋势`

### Task Group G. DeliveryDecision extension

目标：

- 区域结果继续走统一交付决策，不另起前端 heuristics

建议扩展：

- `src/WeatherPlanner.Core/Models/DeliveryModels.cs`
- `src/WeatherPlanner.Infrastructure/Services/ResultDeliveryService.cs`

第一期新增 modeKind：

- `regional_summary_first`
- `regional_map_first`
- `regional_ranking_first`
- `regional_timeseries_first`

第一期 suggested actions 建议支持：

- `view_map`
- `view_ranking`
- `view_timeseries`
- `export_grid`
- `export_summary`
- `switch_element`

### Task Group H. Frontend consumption

Phase 1 execution note:

- Regional `deliveryDecision` should emit structured `SuggestedActions`, not only localized raw strings.
- Stable action keys should be shared by backend and frontend, for example `regional_summary`, `regional_ranking`, `regional_timeseries`, and `regional_snapshot`.
- `ConversationPage` should map those keys via `labelKind` and `promptKind`, so regional follow-up prompts stay deterministic instead of falling back to a generic continuation prompt.
- Capability-answer parsing should recognize the regional capability section title, including both `区域预报` and `Regional forecast`.
- `ChatService` regional follow-up reuse should also understand English prompts such as `administrative ranking`, `regional time series`, `grid snapshot`, and `top 5`.

目标：

- 前端继续消费结构化交付决策，不做第二套区域判定系统

建议首批改动位置：

- `H:/weatherplanner.frontend/src/pages/ConversationPage.tsx`
- `H:/weatherplanner.frontend/src/types/api.ts`

第一期建议新增但保持克制的展示组件：

- 区域摘要卡
- 排行表
- 区域趋势图
- 网格快照图

第一期先不要做：

- 复杂 GIS 交互
- 多图层控制
- 动画时序播放

## Suggested Delivery Milestones

### Milestone 1. Skeleton and planning

交付目标：

- 核心模型建立完成
- planner 能识别并规划区域预报请求
- 暂可返回 mock 区域结果

回归重点：

- `PlannerServiceTests`
- `ChatServiceTests`

### Milestone 2. ECMWF GRIB2 data access

交付目标：

- ECMWF GRIB2 可被 inventory/extractor 读取
- 至少一个区域请求可返回真实区域原始网格结果

回归重点：

- 新增 `ECMWFGrib2DataSourceTests`
- 新增 `GridForecastRouterTests`

Milestone 2 acceptance additions:

- 能基于 ECMWF 官方 shortName 正确定位至少一组真实字段
- 能从本地 `.grib2` 或 `.grib2 + .index` sidecar 中提取字段元数据
- `wind_speed` / `wind_direction` 的实现路径应明确为 `10u`、`10v` 派生，或明确标注尚未完成
- 文档、配置、mapper 中不再保留 `10si` / `10wdir` 这类不符合 ECMWF Open Data 基线的假设

### Milestone 3. Regional processing and delivery

交付目标：

- 区域概况
- 排行
- 时间序列
- 网格快照

回归重点：

- 新增 `RegionalProcessingServiceTests`
- 扩展 `DeliveryResponseTests`

### Milestone 4. Chat follow-up and frontend

Milestone 4 acceptance additions:

- Regional suggested actions round-trip through structured frontend draft prompts.
- Frontend capability cards can render a dedicated regional forecast section.
- English regional follow-up prompts still reuse the latest regional context instead of starting a fresh planner round.

交付目标：

- 区域结果进入持续对话
- 前端开始消费区域 deliveryDecision

回归重点：

- `ChatServiceTests`
- `ConversationPage.regression.test.tsx`

## First Test Files To Add

建议第一批新增测试文件：

- `tests/WeatherPlanner.Tests/ECMWFGrib2DataSourceTests.cs`
- `tests/WeatherPlanner.Tests/GridForecastRouterTests.cs`
- `tests/WeatherPlanner.Tests/RegionalProcessingServiceTests.cs`
- `tests/WeatherPlanner.Tests/RegionalWeatherPluginTests.cs`

建议第一批扩展测试文件：

- `tests/WeatherPlanner.Tests/PlannerServiceTests.cs`
- `tests/WeatherPlanner.Tests/ChatServiceTests.cs`
- `tests/WeatherPlanner.Tests/DeliveryResponseTests.cs`

## Recommended First Coding Order

如果下一步直接开工，我建议按这 6 步落地：

1. 建 `RegionalWeatherTaskRequest` / `RegionSelector` / 接口骨架
2. 建 `RegionalWeatherPlugin` 和 planner 占位接入
3. 建 `ECMWFGrib2DataSource` 的 inventory 层
4. 建 `RegionalProcessingService`
5. 扩展 `ResultDeliveryService`
6. 扩展 `ChatService` follow-up 和记忆

## Final Recommendation

### Regional Visualization Note

Phase 1 should keep regional visualization inside the existing shared chart pipeline instead of introducing a regional-only rendering branch:

- `regional_timeseries` should emit a shared `VisualizationResult` line chart when the series size stays within the current auto-visualization budget.
- `regional_ranking` should emit a shared `VisualizationResult` histogram/bar-style chart when the ranking list stays within the current auto-visualization budget.
- `regional_snapshot` can emit a shared `grid_snapshot_card` for bbox/grid preview while still staying inside the shared visualization lane instead of introducing a region-only chart API.
- `regional_summary` remains summary-first in Phase 1; the frontend can continue consuming `regionalResult` preview plus `deliveryDecision` without a region-only chart API.
- Backend and frontend should continue sharing the same `visualizations` payload and `ConversationPage` visualization lane.
- Grid-cell to subregion assignment should prefer resolved member windows first and only fall back to nearest-member matching when no window contains the cell; assignment metadata should stay visible in structured outputs for later auditing and UX refinement.
- `grid_snapshot_card` should expose both sampled grid cells and per-member coverage summaries so Phase 1 can explain which administrative members are actually represented before polygon-grade clipping is introduced.
- When `grid_snapshot_card` includes per-member coverage summaries, the backend should also expose sort/truncation metadata in shared visualization meta so the frontend can explain whether it is showing all members or only the top ranked subset.
- If the frontend offers local member-summary reordering, the available sort keys should still come from shared visualization meta instead of a frontend-only hardcoded contract.
- The same shared-meta pattern should be reused for `regional_ranking` so ranking cards and snapshot member summaries speak a consistent sorting vocabulary instead of diverging into separate frontend-only semantics.
- The structured `regionalResult` preview card should reuse the same ranking sort vocabulary via payload metadata, so `RegionalResultDetailCard` and the visualization lane stay aligned on `rank` / `value` semantics.
- `regionalResult.snapshotPreview` should carry a lightweight member-coverage preview plus shared sort metadata, so the chat-chain preview card and `grid_snapshot_card` both describe snapshot subregions from the same backend-derived grouping logic.
- Member-level preview cards can draft deterministic follow-up prompts back into the chat input, so narrowing from a regional snapshot preview to a named member still stays inside the existing `/api/chat` main chain instead of introducing a region-specific side workflow.
- The same draft-follow-up pattern should also apply to ranking member cards, so both ranking and snapshot previews can narrow to a named member without bypassing the existing conversation input flow.
- Chat follow-up reuse should preserve the focused member as structured regional task/context metadata, so prompts like `focus ... on Dongcheng` continue through `ChatService -> RegionalWeatherTaskRequest -> work memory` instead of remaining a frontend-only draft convention.
- Once a focused member is preserved in the regional task, Phase 1 processing should already let it narrow aggregation/time-series/snapshot cells while still retaining regional ranking context in metadata, so member follow-up is not just remembered but reflected in returned regional results.
- `ChatService` regional follow-up reuse should also recognize Chinese natural member narrowing such as `只看朝阳排行` and short known-member follow-ups such as `朝阳区呢`, treating them as focused-member reuse of the latest regional context instead of a fresh regional target.

建议直接建立本地实体设计文档，并作为后续实现与验收主参考。

原因不是“文档漂亮”，而是这个模块：

- 会跨多个项目层
- 需要新模型、新接口和新插件
- 会和现有 chat 主链深度耦合
- 还要为未来历史区域能力预留接口

所以保留一份本地设计文档是必要的，不是可选项。
