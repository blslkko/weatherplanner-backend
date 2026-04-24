# 统计分析能力演示

## 1. 目标
这份文档记录 `WeatherPlanner` 当前已经接入聊天主链的统计分析能力，以及推荐的验证入口。

当前这批能力已经满足：
- 能从自然语言识别分析意图
- 能被 `Planner` 稳定拆成分析 workflow
- 能返回结构化分析结果
- 能生成报告或导出 `analysis_metrics` CSV

## 2. 当前支持的分析类型

### 2.1 多结果比较型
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

说明：
- 这类分析通常依赖两组或以上天气结果
- 由 [ComparePlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/ComparePlugin.cs) 承接

### 2.2 单结果统计型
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

说明：
- 这类分析只依赖单个城市或单个天气结果集
- 由 [AnalysisPlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/AnalysisPlugin.cs) 承接

## 3. 已接入主链的代表性请求

### 3.1 滑动平均
用户请求：
> 查询北京温度滑动平均并导出

目标 workflow：
1. 查询北京天气数据
2. 执行 `moving_average`
3. 导出 `analysis_metrics` CSV

### 3.2 标准差
用户请求：
> 分析上海温度标准差并生成报告

目标 workflow：
1. 查询上海天气数据
2. 执行 `standard_deviation`
3. 生成结构化报告

### 3.3 阈值次数
用户请求：
> 统计深圳温度超过30度的次数并导出

目标 workflow：
1. 查询深圳天气数据
2. 执行 `threshold_count`
3. 导出 `analysis_metrics` CSV

### 3.4 趋势
用户请求：
> 分析北京温度趋势并生成报告

目标 workflow：
1. 查询北京天气数据
2. 执行 `trend`
3. 生成结构化报告

输出重点：
- `trend_slope`
- `change_rate`

### 3.5 持续时长
用户请求：
> 统计深圳温度超过30度的持续时长并导出

目标 workflow：
1. 查询深圳天气数据
2. 执行 `threshold_duration`
3. 导出 `analysis_metrics` CSV

输出重点：
- `threshold_duration_hours`
- `longest_threshold_duration_hours`

### 3.6 相关性
用户请求：
> 分析北京和上海温度相关性并生成报告

目标 workflow：
1. 查询北京天气数据
2. 查询上海天气数据
3. 执行 `correlation`
4. 生成结构化报告

输出重点：
- `correlation_coefficient`
- `compared_with`

## 4. 导出行为
统计分析类请求不再导出内部 JSON 扁平对象，而是统一导出 `analysis_metrics` 表。

典型列包括：
- `analysis_type`
- `metric_type`
- `city`
- `compared_with`
- `element`
- `average_value`
- `standard_deviation`
- `variance`
- `threshold_value`
- `threshold_count`
- `threshold_duration_hours`
- `longest_threshold_duration_hours`
- `trend_slope`
- `change_rate`
- `correlation_coefficient`
- `percentile_25`
- `percentile_50`
- `percentile_75`
- `percentile_90`
- `anomaly_value`
- `accumulated_value`
- `summary`

相关实现：
- [ExportPlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/ExportPlugin.cs)

## 5. 代码位置
核心相关文件：
- [AnalysisPlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/AnalysisPlugin.cs)
- [ComparePlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/ComparePlugin.cs)
- [ExportPlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/ExportPlugin.cs)
- [ReportPlugin.cs](H:/WeatherPlanner/src/WeatherPlanner.Plugins/ReportPlugin.cs)
- [PlannerService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/PlannerService.cs)
- [IntentGateService.cs](H:/WeatherPlanner/src/WeatherPlanner.Infrastructure/Services/IntentGateService.cs)

## 6. 推荐验证入口
这批统计分析能力当前最可靠的回归入口是聊天主链测试，而不是旧的 live API 演示 JSON。

主链测试文件：
- [ChatStatisticsWorkflowTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/ChatStatisticsWorkflowTests.cs)

插件级测试：
- [ComparePluginTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/ComparePluginTests.cs)
- [ExportPluginTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/ExportPluginTests.cs)
- [PlannerServiceTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/PlannerServiceTests.cs)
- [IntentGateServiceTests.cs](H:/WeatherPlanner/tests/WeatherPlanner.Tests/IntentGateServiceTests.cs)

验证命令：
```powershell
dotnet build H:\WeatherPlanner\tests\WeatherPlanner.Tests\WeatherPlanner.Tests.csproj -p:OutDir=H:\WeatherPlanner\build_verify_more_advanced_stats\
dotnet test H:\WeatherPlanner\tests\WeatherPlanner.Tests\WeatherPlanner.Tests.csproj --no-build -p:BaseIntermediateOutputPath=H:\WeatherPlanner\obj_test_verify_more_advanced_stats\
```

## 7. 真实 API 演示
这批能力现在也有真实 API 演示文件，位置在 [docs/demos/artifacts](H:/WeatherPlanner/docs/demos/artifacts)。

可直接查看：
- [chat_stats_advanced_live_demo.json](H:/WeatherPlanner/docs/demos/artifacts/chat_stats_advanced_live_demo.json)
- [chat_stats_trend_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_stats_trend_live.json)
- [chat_stats_threshold_duration_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_stats_threshold_duration_live.json)
- [chat_stats_correlation_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_stats_correlation_live.json)
- [weather_threshold_duration_live.csv](H:/WeatherPlanner/docs/demos/artifacts/weather_threshold_duration_live.csv)

说明：
- 趋势和持续时长这两条 live 演示已经能直接体现结构化分析和导出结果
- 相关性这条 live 演示链路执行成功，但如果用户没有显式指定历史时间范围，可能只会拿到实时点位
- 在单点数据下，`correlationCoefficient` 可能为空，这属于请求语义不足，不是插件执行失败

如果要稳定演示相关性，推荐使用更明确的话术：
> 分析北京和上海上周逐小时温度相关性并生成报告

## 8. 演进建议
如果继续扩展统计分析能力，优先保持同一条接入模式：
1. `Intent Gate` 给出分析 hint
2. `Planner` 生成稳定 workflow
3. `AnalysisPlugin / ComparePlugin` 执行
4. `ReportPlugin / ExportPlugin` 落交付物
5. 主链测试覆盖自然语言入口
