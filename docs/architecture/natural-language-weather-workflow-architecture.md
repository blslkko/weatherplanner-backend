# 自然语言驱动的专业气象工作流架构

## 1. 定位
`WeatherPlanner` 的核心目标不是做一个传统天气查询 API，而是做一个“自然语言驱动的专业气象服务插件与工作流系统”。

系统的主入口应该是自然语言，核心机制应该是：
- `Skills`
- `Planner`
- `Plugins`
- `Scheduler`

结构化任务模型仍然是必须的，但它是系统内部执行契约，不是要求用户手工填写的主交互方式。

## 2. 典型任务
### 案例 A：复杂多步骤工作流
用户请求：

> 先帮我查询北京明天天气，再查一下后天上海天气，再查一下大后天深圳天气，把这些数据导出到一个文件，再对比一下这三个城市近一周温度的变化，形成一份报告给我，以后每周一都这样做一次

推荐拆解步骤：
1. 查询北京明天天气
2. 查询上海后天天气
3. 查询深圳大后天天气
4. 查询三个城市近一周温度数据
5. 聚合并对比温度变化
6. 导出结果文件
7. 生成分析报告
8. 创建周期任务

每一步都应输出结构化结果，供后续步骤继续消费。

### 案例 B：精确时间范围查询
用户请求：

> 查询北京明天中午12点到11日早上8点的天气

系统应解析出精确时间范围，并按小时返回结果。

### 案例 C：经纬度点位查询
用户请求：

> 查询经度119.60°E,纬度39.93°N地点明日的天气

系统应直接抽取经纬度，跳过城市坐标库，用点位查询天气。

## 3. 推荐分层
### 3.1 用户意图层
接收自然语言任务，负责表达“用户想做什么”。

### 3.2 Skill / Planning 层
负责决定：
- 哪些 skill 参与
- 如何拆步骤
- 步骤顺序和依赖关系

### 3.3 气象任务规范层
负责把天气相关步骤统一成内部任务模型，明确：
- 查询目标
- 时间范围
- 查询粒度
- 气象要素
- 输出偏好

### 3.4 数据源执行层
负责具体执行：
- `WeatherAPI`
- `Open-Meteo`
- `GRIB2` 预留扩展
- `ExportPlugin`
- `ReportPlugin`
- `ChartPlugin`
- `Scheduler`

## 4. 内部统一模型
推荐统一采用 `WeatherTaskRequest` 作为 `Planner -> Plugin` 的内部契约。

核心字段：
- `target.city`
- `target.latitude`
- `target.longitude`
- `target.locationName`
- `timeRange.startTime`
- `timeRange.endTime`
- `timeRange.timeZone`
- `queryMode`
- `granularity`
- `elements`
- `output.includeSummary`
- `output.includeHourly`
- `output.includeDaily`
- `output.includeMetadata`
- `executionPolicy.allowFallback`
- `executionPolicy.requireCompleteCoverage`

对于分析类任务，还应补充分析语义，例如：
- `comparison.enabled`
- `comparison.dimension`
- `comparison.granularity`
- `comparison.elements`
- `output.artifacts`

## 5. Skill 分类
建议将能力分为五类：
- `weather.query`
- `weather.compare`
- `weather.export`
- `weather.report`
- `weather.schedule`

现有能力可逐步映射为：
- `weather-query` -> `weather.query`
- `export` -> `weather.export`
- `multi-step` -> `weather.compare / weather.report`
- `alert-management` -> `weather.schedule`

## 6. Planner 目标行为
`Planner` 应稳定支持：
- 单步天气查询
- 多城市并行或串行查询
- 查询后导出
- 查询后分析和报告
- 查询后转定时任务

每个步骤统一输出：
- `stepId`
- `pluginName`
- `description`
- `data`
- `summary`
- `rawDataRef`

后续步骤只能消费结构化结果，不依赖自由文本拼接。

## 7. 当前实现现状
已经具备：
- `skills` 目录和 `SkillLoader`
- `Planner` 和 `WeatherPlugin`
- `WeatherAPI / Open-Meteo` 接入
- 小时级结果返回
- 城市和经纬度输入
- 部分复杂时间解析
- 导出、报告、图表、调度骨架
- 多轮续接与追问基础能力
- 统计分析主链测试

当前仍需持续完善：
- `WeatherTaskRequest` 全链进一步统一
- 更多复杂 workflow 的稳定规划
- 更完整的报告和自动化闭环
- 更多专业分析算子和图表类型

## 8. 路线图
### 阶段 1
统一 `WeatherTaskRequest`，替换散乱参数传递。

### 阶段 2
统一 `WeatherPlugin` 输入输出契约，增强结构化结果。

### 阶段 3
强化 `Planner` 对多目标、多时间、多步骤任务的拆解能力。

### 阶段 4
建立对比、分析、报告能力，并将其变成稳定 workflow。

### 阶段 5
建立工作流模板、持久化和调度闭环。

## 9. 结论
`WeatherPlanner` 的方向不是“更复杂的天气接口”，而是“自然语言驱动的专业气象工作流系统”。

对用户：
- 自然语言是主入口

对系统内部：
- 统一任务模型是执行契约
- 结构化步骤结果是工作流基础

这条路线既不会偏离“通过 skills 驱动不同任务”的初衷，也能支撑更复杂、更专业的气象服务能力。
