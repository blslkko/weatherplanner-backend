# Intent Gate 与分析能力架构

## 1. 背景
`WeatherKernelPlugin` 的经验说明，完全依赖意图识别很容易走到两个问题：
- 规则膨胀
- 错误识别后整条链路跑偏

因此 `WeatherPlanner` 不应该回到“全靠意图识别”的模式，而应该把意图识别降级为一个辅助层，只给 `Planner` 提供稳定提示。

## 2. Intent Gate 的合理边界
`Intent Gate` 只负责四类事情：

### 2.1 请求粗分类
只做高层判断，例如：
- `weather_query`
- `export`
- `chart`
- `report`
- `schedule`

### 2.2 高风险歧义探测
优先覆盖：
- “上周”是自然周还是最近 7 天
- “表格文件”到底导出什么
- “刚才那个结果”指哪一组结果
- “图表”默认生成什么形式

### 2.3 标准 workflow 模式识别
例如：
- 多城市对比
- 查询 + 图表 + 导出
- 查询 + 报告 + 调度

### 2.4 导出目标提示
例如默认落到：
- `raw_hourly_weather`
- `hourly_comparison`
- `analysis_metrics`

## 3. Intent Gate 不应该做什么
Intent Gate 不承担：
- 完整语义理解
- 复杂参数抽取
- 直接生成完整 workflow
- 替代 `Planner`
- 替代追问机制
- 替代多轮工作记忆

它的职责是“缩小问题空间”，不是“包办全部执行逻辑”。

## 4. 推荐分层

### 4.1 Intent Gate
输出：
- `requestCategory`
- `followUpHint`
- `exportTargetHint`
- `clarificationHint`
- `workflowPatternHint`
- `analysisTypeHint`
- `analysisElementHint`

### 4.2 Clarification Layer
负责判断：
- `ready`
- `needs_clarification`
- `can_assume`

### 4.3 Task Parsing Layer
把自然语言转成结构化任务对象。

天气查询主对象：
- `WeatherTaskRequest`

分析类参数：
- `analysisType`
- `comparisonElements`
- `thresholdValue`
- `artifacts`

### 4.4 Planner / Workflow Layer
负责决定：
- 规则化 workflow
- LLM 规划
- 混合规划

### 4.5 Execution Layer
由插件执行：
- `WeatherPlugin`
- `ComparePlugin`
- `AnalysisPlugin`
- `ChartPlugin`
- `ReportPlugin`
- `ExportPlugin`

## 5. 分析能力的职责划分

### 5.1 多结果比较型
由 [ComparePlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/ComparePlugin.cs) 承接。

适合的分析：
- `comparison`
- `period_over_period`
- `extremes`
- `interpolation`
- `trend`
- `correlation`
- `percentile`
- `anomaly`
- `accumulated_precipitation`
- `threshold_count`
- `threshold_duration`

特点：
- 依赖两组或以上天气结果
- 重点是对齐、比较、相对变化和跨城市关系

### 5.2 单结果统计型
由 [AnalysisPlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/AnalysisPlugin.cs) 承接。

适合的分析：
- `moving_average`
- `standard_deviation`
- `threshold_count`
- `threshold_duration`
- `extremes`
- `interpolation`
- `trend`
- `percentile`
- `anomaly`
- `accumulated_precipitation`

特点：
- 只依赖一个天气结果集
- 重点是平滑、统计、阈值分析和单城市趋势

### 5.3 特殊边界
`correlation` 只属于多结果比较型，不应该下发给单结果分析链。

这样可以避免把“单城市标准差”之类请求误送到必须依赖多结果的插件里。

## 6. 当前已经接入的自然语言能力
[IntentGateService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/IntentGateService.cs) 当前已经能识别：
- `moving_average`
- `standard_deviation`
- `threshold_count`
- `threshold_duration`
- `trend`
- `correlation`
- `period_over_period`
- `extremes`
- `interpolation`
- `percentile`
- `anomaly`
- `accumulated_precipitation`

[PlannerService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/PlannerService.cs) 当前已经能：
- 把单结果统计请求拆成 `WeatherPlugin -> AnalysisPlugin -> Report/Export/Chart`
- 把多结果比较请求拆成 `WeatherPlugin -> ComparePlugin -> Report/Export/Chart`

## 7. 当前推荐的协作顺序
推荐的协作顺序是：
1. `Intent Gate` 给出辅助判断
2. `Clarification` 决定是否追问
3. `Task Parsing` 转成结构化参数
4. `Planner` 决定步骤
5. 插件执行并返回结构化结果

也就是说：
- Intent Gate 负责“辅助”
- Planner 负责“编排”
- 分析插件负责“专业计算”

## 8. 结论
`WeatherPlanner` 不应该重新变成“更多规则的意图识别器”，而应该继续沿着“自然语言驱动的专业气象工作流系统”演进。

Intent Gate 的价值在于：
- 提高高频场景稳定性
- 提前发现歧义
- 改善多轮续接
- 给 Planner 提供明确方向

分析能力的价值在于：
- 系统不只会查天气
- 还能做对比、统计、趋势、阈值、异常和导出交付
