# 查询完整性与追问机制设计

## 1. 目标
`WeatherPlanner` 的追问机制不应该只服务某几个分析类型，也不应该继续靠零散关键词补丁驱动。它应该成为所有查询型需求进入执行前的统一关口。

这份文档定义：
- 什么叫“需求完整”
- 哪些缺失可以默认
- 哪些缺失必须追问
- 追问机制如何与 `Intent Gate + Planner + Session` 协作
- 对话中应该先分析还是先追问

核心原则：
- 所有查询型需求都先做完整性检查
- 缺少高影响信息时先追问，再规划和执行
- 只有在默认值不会明显改变业务含义时，才允许自动补全

## 2. 适用范围
统一适用于以下请求类型：
- 天气查询
- 历史天气查询
- 对比分析
- 统计分析
- 图表生成
- 报告生成
- 数据导出
- 调度与自动化

不适用于：
- 闲聊
- 非查询型说明请求
- 已经是明确澄清回答的短回复

## 3. 对话策略
### 3.1 内部策略
系统应该先在内部分析用户需求，尽可能识别：
- 查询对象
- 时间范围
- 粒度
- 分析方式
- 输出方式
- 是否是多轮补充动作

内部分析的目的，是判断“现在能不能可靠执行”，而不是提前替用户做未经确认的业务决策。

### 3.2 对外策略
对外响应遵循以下原则：
- 已经足够执行：直接执行
- 可以安全默认：执行，并明确说明默认了什么
- 缺少高影响信息：先追问，不先给正式结论

这意味着系统不应采用这种方式：
- 先给出一个像是已经确定好的业务结论
- 再补一句追问

更合适的方式是：
- 简短说明已经理解到哪一步
- 只对未确定但高影响的部分发起追问

示例：
> 我理解你是想做北京和上海温度相关性分析。为了让结果有意义，还需要确认时间范围：你想看上周、最近 24 小时，还是自定义区间？

## 4. 查询型需求的核心槽位
所有查询型需求都用同一组核心槽位做完整性检查。

### 4.1 查询对象
至少满足一项：
- `city`
- `latitude + longitude`
- `locationName`
- `locationId`

### 4.2 时间信息
至少满足一项：
- `startTime + endTime`
- `relativePreset`
  - 例如 `tomorrow`, `last_week`
- 明确的单点时间
  - 例如“明天中午 12 点”

### 4.3 查询粒度
可来自：
- 用户明确表达
  - 实时、逐小时、逐日
- 系统根据请求类型推断

### 4.4 分析方式
仅分析类请求需要：
- `analysisType`
- 必要时还需要：
  - `thresholdValue`
  - `comparisonDimension`
  - `comparisonElements`

### 4.5 输出方式
由请求决定：
- 直接回答
- 报告
- 图表
- CSV / JSON / 文件
- 定时任务

## 5. 完整性检查的三种结论
完整性检查不直接执行任务，只输出状态。

### 5.1 Ready
信息足够，直接进入 `Planner`。

### 5.2 CanAssume
信息不完整，但缺失项可以安全默认。

例子：
- “帮我查北京明天天气”
  - 默认粒度可设为 `hourly`
- “把刚才的结果导出成表格”
  - 如果上一轮只有唯一结果集，可以自动续接

### 5.3 NeedsClarification
存在高影响缺失项，必须先追问。

例子：
- “分析北京和上海温度相关性并生成报告”
  - 缺时间范围
- “导出成表格”
  - 缺导出对象
- “每周一这样做”
  - 缺执行时间

## 6. 哪些信息缺失必须追问
这是通用规则，不按单一插件零散写。

### 6.1 查询对象缺失
如果请求是查询、分析、图表、报告、导出，但没有可解析的查询对象，也没有可续接的上轮结果，则必须追问。

追问示例：
> 你想查询哪个城市或坐标？

### 6.2 时间范围缺失
如果请求类型对时间范围高度敏感，则必须追问。

强制追问场景：
- `correlation`
- `trend`
- `period_over_period`
- `moving_average`
- `standard_deviation`
- `threshold_count`
- `threshold_duration`
- `percentile`
- `anomaly`
- `accumulated_precipitation`
- 历史天气查询

原因：
- 这些请求的计算含义会被时间窗口直接改变

追问示例：
> 你希望基于哪个时间范围做这次分析？例如今天、最近 24 小时、上周或自定义区间。

### 6.3 导出对象缺失
当用户请求导出，但系统无法明确知道导出哪份结果时，必须追问。

追问示例：
> 你想导出哪一组结果？天气明细、对比结果，还是分析报告？

### 6.4 调度信息缺失
如果用户要求周期任务，但没有给出足够的执行时间信息，则必须追问。

追问示例：
> 你希望每周一几点执行这项任务？

### 6.5 阈值缺失
如果请求需要阈值才能计算，例如“超过 30 度的次数”或“高温持续时长”，但用户没有提供阈值，则必须追问。

追问示例：
> 你想统计超过多少度的次数或持续时长？

### 6.6 图表语义缺失
如果用户要求生成图，且图表类型会明显影响结果表达，而系统无法可靠默认，则必须追问。

第一阶段允许默认的情况：
- 普通趋势图默认 `png` 折线图

必须追问的情况：
- 用户明确要求多图或多变量混合图
- 用户要求与默认图类型冲突

## 7. 哪些信息缺失可以默认
默认值只用于低风险槽位。

### 7.1 粒度默认
- 普通天气查询默认 `hourly`
- 历史分析默认 `hourly`

### 7.2 输出格式默认
- “表格文件”默认 `csv`
- “图”默认 `png`

### 7.3 导出目标默认
仅当引用对象明确时：
- 单天气结果默认 `raw_hourly_weather`
- 多结果比较默认 `hourly_comparison`
- 分析结果默认 `analysis_metrics`

### 7.4 时区默认
- 默认 `Asia/Shanghai`

## 8. 推荐的数据模型
### 8.1 QueryCompletenessResult
建议使用统一模型：

```json
{
  "status": "ready | can_assume | needs_clarification",
  "requestCategory": "weather_query | export | chart | report | schedule",
  "missingSlots": ["time_range", "target"],
  "assumedSlots": {
    "granularity": "hourly",
    "format": "csv"
  },
  "clarificationRequests": [
    {
      "slot": "time_range",
      "questionId": "analysis_time_range",
      "question": "你希望基于哪个时间范围做这次分析？",
      "options": ["今天", "最近24小时", "上周"]
    }
  ]
}
```

### 8.2 ClarificationRequest
结构化追问对象：
- `questionId`
- `slot`
- `reason`
- `question`
- `options`
- `resumeToken`

### 8.3 PendingActionContext
挂在 `ChatSession` 上，至少保存：
- 原始用户请求
- 已解析槽位
- 缺失槽位
- 待恢复的计划草稿
- 可复用的上轮结果引用

## 9. 与当前架构的协作方式
### 9.1 Intent Gate
继续只负责：
- `requestCategory`
- `analysisTypeHint`
- `analysisElementHint`
- `followUpHint`
- `exportTargetHint`

它不负责决定“是否已经能执行”。

### 9.2 Completeness Checker
放在 `ChatService` 中、`Planner` 之前。

执行顺序：
1. `Intent Gate`
2. `Completeness Checker`
3. 若 `NeedsClarification`
   - 返回追问响应
4. 若 `Ready / CanAssume`
   - 进入 `Planner`

### 9.3 Planner
只处理已经足够执行的请求，不再承担大量“边执行边猜”的职责。

### 9.4 Session / Work Memory
用于：
- 保存待澄清任务
- 保存上轮结构化结果
- 在下一轮澄清回答后恢复执行

## 10. 多轮对话中的追问恢复
### 10.1 基本流程
1. 用户提出查询型需求
2. 系统检查完整性
3. 若缺关键信息，返回 `needs_clarification`
4. 系统把未完成任务写入 `PendingActionContext`
5. 用户补充信息
6. 系统读取 `PendingActionContext`
7. 合并答案后继续规划和执行

### 10.2 典型例子
第一轮：
> 分析北京和上海温度相关性并生成报告

系统追问：
> 你希望基于哪个时间范围做这次分析？例如今天、最近 24 小时、上周或自定义区间。

第二轮：
> 上周，逐小时

系统行为：
- 恢复上一轮待处理请求
- 合并时间范围与粒度
- 进入 `Planner`

## 11. 推荐优先级
### 第一阶段
先覆盖最常见、最容易跑偏的缺失项：
- 查询对象缺失
- 分析时间范围缺失
- 导出对象缺失
- 调度执行时间缺失
- 阈值缺失

### 第二阶段
扩展到：
- 图表形式追问
- 多结果引用歧义追问
- 输出格式偏好追问

## 12. 真实演示文件
当前这套追问策略已经有真实 API 响应产物，可直接用于回归检查：
- 汇总索引：[chat_clarification_style_live_summary.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_style_live_summary.json)
- 缺少时间范围：[chat_clarification_time_range_style_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_time_range_style_live.json)
- 缺少查询对象：[chat_clarification_target_style_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_target_style_live.json)
- 缺少阈值：[chat_clarification_threshold_style_live.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_threshold_style_live.json)
- 恢复执行汇总：[chat_clarification_resume_live_summary.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_resume_live_summary.json)
- 时间范围恢复：
[chat_clarification_resume_time_step1.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_resume_time_step1.json)
[chat_clarification_resume_time_step2.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_resume_time_step2.json)
- 阈值恢复：
[chat_clarification_resume_threshold_step1.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_resume_threshold_step1.json)
[chat_clarification_resume_threshold_step2.json](H:/WeatherPlanner/docs/demos/artifacts/chat_clarification_resume_threshold_step2.json)

这些 live 结果验证了当前对外响应策略：
- 先简短说明已理解到哪一步
- 再只追问缺失的高影响信息
- 返回结构化 `clarification` 与 `pendingActionRef`
- 用户在下一轮只补缺失槽位时，系统可以恢复原任务继续执行

## 13. 结论
追问机制应该是所有查询型需求的统一前置能力，而不是某几个分析类型的零散补丁。

更准确的执行顺序应当是：
1. 识别这是查询型请求
2. 做需求完整性检查
3. 信息不足则追问
4. 信息足够再进入规划和执行

这样 `WeatherPlanner` 才会更像一个可靠的自然语言专业气象系统，而不是一个“尽量猜用户意思”的查询机器人。

## Multi-Slot Clarification Resume Demo
A real API run on 2026-04-12 verified sequential slot completion:
- first clarification: missing `target`
- second clarification: missing `time_range`
- final execution: resumed multi-city historical correlation workflow

Artifacts:
- [chat_multi_slot_live_fixed_step1.json](H:/WeatherPlanner/docs/demos/artifacts/chat_multi_slot_live_fixed_step1.json)
- [chat_multi_slot_live_fixed_step2.json](H:/WeatherPlanner/docs/demos/artifacts/chat_multi_slot_live_fixed_step2.json)
- [chat_multi_slot_live_fixed_step3.json](H:/WeatherPlanner/docs/demos/artifacts/chat_multi_slot_live_fixed_step3.json)
- [chat_multi_slot_live_fixed_summary.json](H:/WeatherPlanner/docs/demos/artifacts/chat_multi_slot_live_fixed_summary.json)

Validated behavior:
- the assistant does not ask for all missing slots at once
- each turn only asks for the next high-impact missing slot
- the third turn resumes the saved task instead of replanning from scratch
- shared time-range intent is applied to both city weather steps
